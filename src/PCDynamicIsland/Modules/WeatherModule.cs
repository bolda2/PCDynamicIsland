using System;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;
using Windows.Devices.Geolocation;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Current weather from Open-Meteo (https://open-meteo.com, free, no API key). Opt-in: nothing is requested unless the widget is enabled.
/// Location: the city typed in Settings (resolved with Open-Meteo's geocoding API), or - when empty - the Windows location service
/// (needs Windows Settings > Privacy > Location). If neither works the widget shows a clear message; no fake data is ever shown.
/// Only the coordinates / city name leave the PC. Refresh interval is configurable (minimum 10 min).
/// </summary>
public sealed class WeatherModule : IIslandModule
{
    public string Name => "Weather (Open-Meteo)";
    private static readonly HttpClient Http = CreateClient();
    private IslandContext _ctx = null!;
    private Timer? _timer;
    private string _appliedKey = "";
    private int _busy;
    private bool _disposed;
    private string _geoKey = "";
    private (double Lat, double Lon, string Place)? _geo;
    private DateTime _geoAt;

    public WeatherSnapshot? Latest { get; private set; }
    public string LastError { get; private set; } = "";

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("PCDynamicIsland/0.2");
        return c;
    }

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        ctx.Settings.Changed += Apply;
        Apply();
    }

    private void Apply()
    {
        if (_disposed) return;
        var s = _ctx.Settings;
        if (!s.WeatherWidget)
        {
            if (_timer != null) { _timer.Dispose(); _timer = null; _appliedKey = ""; }
            return;
        }
        int minutes = Math.Clamp(s.WeatherIntervalMinutes, 10, 360);
        string key = $"{s.WeatherLocation.Trim()}|{minutes}";
        if (key == _appliedKey && _timer != null) return;
        _appliedKey = key;
        _timer?.Dispose();
        _timer = new Timer(state => { _ = FetchAsync(); }, null, 500, (long)minutes * 60_000);
    }

    private async Task<(double Lat, double Lon, string Place)?> ResolveAsync(string city)
    {
        string key = city.Length > 0 ? city : "@auto";
        if (_geo != null && key == _geoKey && (DateTime.UtcNow - _geoAt).TotalHours < 6) return _geo;

        if (city.Length > 0)
        {
            // the geocoder only knows one spelling of many places ("fayoum" fails, "El Fayoum" works): try the common variants
            (double, double, string)? hit = null;
            foreach (var name in GeoNames.Variants(city))
            {
                var url = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(name)}&count=1&language=en&format=json";
                using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
                if (!doc.RootElement.TryGetProperty("results", out var res) || res.GetArrayLength() == 0) continue;
                var r = res[0];
                hit = (r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble(), CultureInfo.CurrentCulture.TextInfo.ToTitleCase(city.Split(',')[0].Trim()));
                if (!string.Equals(name, city, StringComparison.OrdinalIgnoreCase)) Logger.Info($"Weather: \"{city}\" found as \"{name}\"");
                break;
            }
            if (hit == null) { Fail($"Location \"{city}\" not found - try the English spelling, e.g. \"El Fayoum\""); return null; }
            _geo = hit;
        }
        else
        {
            var access = await Geolocator.RequestAccessAsync();
            if (access != GeolocationAccessStatus.Allowed)
            { Fail("Windows location access is off - type a city in Settings, or allow location for desktop apps"); return null; }
            var pos = await new Geolocator { DesiredAccuracyInMeters = 5000 }
                .GetGeopositionAsync(TimeSpan.FromHours(1), TimeSpan.FromSeconds(10));
            var p = pos.Coordinate.Point.Position;
            _geo = (p.Latitude, p.Longitude, "Current location");
        }
        _geoKey = key; _geoAt = DateTime.UtcNow;
        return _geo;
    }

    private void Fail(string message)
    {
        LastError = message;
        Logger.Info("Weather: " + message);
        _ctx.Bus.Publish(new WeatherUpdated(Latest, message));
    }

    private async Task FetchAsync()
    {
        if (_disposed || Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var loc = await ResolveAsync(_ctx.Settings.WeatherLocation.Trim());
            if (loc == null) return;
            var url = FormattableString.Invariant(
                $"https://api.open-meteo.com/v1/forecast?latitude={loc.Value.Lat:F4}&longitude={loc.Value.Lon:F4}&current=temperature_2m,weather_code,is_day&timezone=auto");
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            var cur = doc.RootElement.GetProperty("current");
            double t = cur.GetProperty("temperature_2m").GetDouble();
            int code = cur.GetProperty("weather_code").GetInt32();
            bool day = !cur.TryGetProperty("is_day", out var d) || d.GetInt32() == 1;
            var (text, icon) = WeatherCodes.Describe(code, day);
            Latest = new WeatherSnapshot(t, text, icon, loc.Value.Place, DateTime.UtcNow, day, code);
            LastError = "";
            _ctx.Bus.Publish(new WeatherUpdated(Latest, ""));
        }
        catch (Exception ex)
        {
            Logger.Error("Weather fetch failed", ex);
            Fail(ex is HttpRequestException or TaskCanceledException ? "Can't reach the weather service" : "Weather unavailable");
        }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    public void Dispose()
    {
        _disposed = true;
        if (_ctx != null) _ctx.Settings.Changed -= Apply;
        _timer?.Dispose();
    }
}
