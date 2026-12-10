using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
        _sky ??= new Timer(_ => _ = WatchSkyAsync(), null, TimeSpan.FromSeconds(20), Timeout.InfiniteTimeSpan);
    }

    // ------------------------------------------------------------------ rain map
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, int), byte[]> _tiles = new();

    /// <summary>
    /// The rain map around your place for the next two hours: 63 forecast points in one Open-Meteo request, and the map under them
    /// (NASA's Earth at Night, free and keyless, kept on disk once fetched). Null when the place isn't known or the forecast can't be reached.
    /// </summary>
    public async Task<RainMap?> RainMapAsync(bool demo = false)
    {
        try
        {
            var loc = await ResolveAsync(_ctx.Settings.WeatherLocation.Trim());
            if (loc == null) return null;
            var tileTask = TilesAsync(loc.Value.Lat, loc.Value.Lon);
            if (demo) return RainMaps.Demo(loc.Value.Lat, loc.Value.Lon, loc.Value.Place, await tileTask);
            var (lats, lons) = RainMaps.Grid(loc.Value.Lat, loc.Value.Lon);
            string json = await Http.GetStringAsync($"https://api.open-meteo.com/v1/forecast?latitude={lats}&longitude={lons}&minutely_15=precipitation&forecast_minutely_15=8&timezone=auto");
            return RainMaps.Parse(json, loc.Value.Lat, loc.Value.Lon, loc.Value.Place, await tileTask);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { Logger.Info("Rain map: forecast unreachable"); return null; }
        catch (Exception ex) { Logger.Error("Rain map failed", ex); return null; }
    }

    private static readonly string TileDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCDynamicIsland", "maptiles");

    /// <summary>The map pictures under the rain, all at once: from memory, else from disk (the picture never changes), else from NASA.</summary>
    private async Task<List<(int X, int Y, byte[] Png)>> TilesAsync(double lat, double lon)
    {
        async Task<byte[]?> One(int x, int y)
        {
            if (_tiles.TryGetValue((x, y), out var img)) return img;
            string file = System.IO.Path.Combine(TileDir, $"lights_{RainMap.Zoom}_{x}_{y}.jpg");
            try
            {
                if (System.IO.File.Exists(file)) { img = await System.IO.File.ReadAllBytesAsync(file); _tiles[(x, y)] = img; return img; }
            }
            catch (System.IO.IOException) { }
            try
            {
                using var resp = await Http.GetAsync(RainMaps.TileUrl(x, y));
                if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentType?.MediaType != "image/jpeg") return null;
                img = await resp.Content.ReadAsByteArrayAsync();
                _tiles[(x, y)] = img;
                try { System.IO.Directory.CreateDirectory(TileDir); await System.IO.File.WriteAllBytesAsync(file, img); }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
                return img;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return null; }
        }
        var want = RainMaps.TilesFor(lat, lon);
        var got = await Task.WhenAll(want.Select(t => One(t.X, t.Y)));
        var res = new List<(int, int, byte[])>();
        for (int i = 0; i < want.Count; i++) if (got[i] is { } img) res.Add((want[i].X, want[i].Y, img));
        return res;
    }

    // ------------------------------------------------------------------ rain and dust
    private Timer? _sky;
    private int _skyBusy;
    /// <summary>The sky now (rain, storm, dust), or null before the first look.</summary>
    public SkyNow? SkyState { get; private set; }

    /// <summary>
    /// Every 10 minutes (every 5 while it rains, a storm or dust is up, or rain is coming): the next two hours of rain in quarter hours and
    /// the dust in the air, from Open-Meteo (free, no key). Publishes SkyChanged when the state or the coming rain changes.
    /// </summary>
    private int _skyFails;

    private async Task WatchSkyAsync()
    {
        if (_disposed || Interlocked.Exchange(ref _skyBusy, 1) == 1) return;
        TimeSpan next = TimeSpan.FromMinutes(10);
        try
        {
            if (!_ctx.Settings.WeatherWidget || !_ctx.Settings.SkyWatch) return;
            var loc = await ResolveAsync(_ctx.Settings.WeatherLocation.Trim());
            if (loc == null) return;
            var now = DateTime.Now;
            string fUrl = FormattableString.Invariant(
                $"https://api.open-meteo.com/v1/forecast?latitude={loc.Value.Lat:F4}&longitude={loc.Value.Lon:F4}&current=precipitation,weather_code,wind_gusts_10m&minutely_15=precipitation&forecast_minutely_15=8&daily=temperature_2m_max,temperature_2m_min&forecast_days=2&timezone=auto");
            string aUrl = FormattableString.Invariant(
                $"https://air-quality-api.open-meteo.com/v1/air-quality?latitude={loc.Value.Lat:F4}&longitude={loc.Value.Lon:F4}&current=dust&timezone=auto");
            var fTask = Http.GetStringAsync(fUrl); var aTask = Http.GetStringAsync(aUrl);
            (double RainNow, int Code, double? Gusts, int? RainIn) f;
            string fJson;
            try { fJson = await fTask; f = WeatherWatch.ParseForecast(fJson, now); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                // unreachable: 3, 6, 12, 24, 48 minutes, then every hour; only the first failure is written down
                _skyFails++;
                next = TimeSpan.FromMinutes(Math.Min(60, 3 * Math.Pow(2, Math.Min(_skyFails - 1, 5))));
                if (_skyFails == 1) Logger.Info("Sky watch: forecast unreachable (asking again less and less often)");
                return;
            }
            _skyFails = 0;
            double? dust = null;
            try { dust = WeatherWatch.ParseDust(await aTask); } catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { }
            var sky = new SkyNow(WeatherWatch.Classify(f.Code, f.RainNow, dust, f.Gusts), f.RainNow, f.RainIn, dust, f.Gusts, f.Code, loc.Value.Place, DateTime.UtcNow);
            // heat waves and cold nights, once a day each
            try
            {
                var dly = WeatherWatch.ParseDaily(fJson);
                if (WeatherWatch.TempAlert(now, dly.TodayMax, dly.TomorrowMax, dly.TomorrowMin, loc.Value.Place) is { } ta)
                {
                    string shown = ta.Key + ":" + now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    if (!_ctx.Settings.TempAlertShown.Contains(shown, StringComparison.Ordinal))
                    {
                        _ctx.Dispatcher.Invoke(() => { _ctx.Settings.TempAlertShown = shown; _ctx.Settings.Commit(); });
                        _ctx.Bus.Publish(new TempAlertDue(ta.Title, ta.Subtitle, ta.Hot));
                    }
                }
            }
            catch (JsonException) { }
            var before = SkyState;
            SkyState = sky;
            if (before == null || before.State != sky.State || (before.RainInMinutes == null) != (sky.RainInMinutes == null))
            {
                Logger.Info($"Sky: {sky.State}" + (sky.RainInMinutes is int m ? $", rain in {m} min" : "") + (dust is { } du ? $", dust {Math.Round(du)}" : ""));
                _ctx.Bus.Publish(new SkyChanged(before, sky));
            }
            if (sky.State != Sky.Clear || sky.RainInMinutes != null) next = TimeSpan.FromMinutes(5);
        }
        catch (Exception ex) { Logger.Error("Sky watch failed", ex); }
        finally
        {
            Interlocked.Exchange(ref _skyBusy, 0);
            if (!_disposed) _sky?.Change(next, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>The place the weather uses; null while the weather is off (nothing is looked up then) or when it can't be found.</summary>
    public async Task<(double Lat, double Lon, string Place)?> PlaceAsync()
    {
        if (!_ctx.Settings.WeatherWidget) return null;
        try { return await ResolveAsync(_ctx.Settings.WeatherLocation.Trim()); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return null; }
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

    private static double? Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static double? Nth(JsonElement e, string name, int i) =>
        e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array && a.GetArrayLength() > i && a[i].ValueKind == JsonValueKind.Number ? a[i].GetDouble() : null;

    private async Task FetchAsync()
    {
        if (_disposed || Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var loc = await ResolveAsync(_ctx.Settings.WeatherLocation.Trim());
            if (loc == null) return;
            var url = FormattableString.Invariant(
                $"https://api.open-meteo.com/v1/forecast?latitude={loc.Value.Lat:F4}&longitude={loc.Value.Lon:F4}&current=temperature_2m,apparent_temperature,relative_humidity_2m,wind_speed_10m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min&forecast_days=2&timezone=auto");
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            var cur = doc.RootElement.GetProperty("current");
            double t = cur.GetProperty("temperature_2m").GetDouble();
            int code = cur.GetProperty("weather_code").GetInt32();
            bool day = !cur.TryGetProperty("is_day", out var d) || d.GetInt32() == 1;
            var (text, icon) = WeatherCodes.Describe(code, day);
            double? feels = Num(cur, "apparent_temperature"), wind = Num(cur, "wind_speed_10m"), hum = Num(cur, "relative_humidity_2m");
            double? dayMax = null, tonight = null;
            if (doc.RootElement.TryGetProperty("daily", out var dly))
            {
                dayMax = Nth(dly, "temperature_2m_max", 0);
                tonight = Nth(dly, "temperature_2m_min", 1);                  // tomorrow's low: how cold the coming night gets
            }
            Latest = new WeatherSnapshot(t, text, icon, loc.Value.Place, DateTime.UtcNow, day, code, feels, hum is { } hh ? (int)Math.Round(hh) : null, wind, tonight, dayMax);
            LastError = "";
            _ctx.Bus.Publish(new WeatherUpdated(Latest, ""));
        }
        catch (Exception ex)
        {
            // a timeout or no route is a connection problem, not a bug: one line, no stack trace
            if (ex is HttpRequestException or TaskCanceledException) Logger.Info("Weather fetch failed: " + ex.GetType().Name);
            else Logger.Error("Weather fetch failed", ex);
            Fail(ex is HttpRequestException or TaskCanceledException ? "Can't reach the weather service" : "Weather unavailable");
        }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    public void Dispose()
    {
        _disposed = true;
        if (_ctx != null) _ctx.Settings.Changed -= Apply;
        _timer?.Dispose();
        _sky?.Dispose();
    }
}
