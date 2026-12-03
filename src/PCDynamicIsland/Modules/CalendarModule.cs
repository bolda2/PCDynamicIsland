using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>Raised when a meeting is about to start (once per occurrence).</summary>
public sealed record CalendarAlert(CalOccurrence Meeting);
/// <summary>Raised after every refresh of the calendar feed (success or error).</summary>
public sealed record CalendarUpdated(string Error);

/// <summary>
/// "Next meeting" from an iCal link (Google Calendar: Settings > your calendar > Secret address in iCal format; Outlook: Publish calendar > ICS).
/// Opt-in: nothing is downloaded until a link is entered. The link is stored encrypted (DPAPI). Refreshes every 10 minutes and checks every
/// 20 seconds whether a meeting starts within the alert window.
/// </summary>
public sealed class CalendarModule : IIslandModule
{
    public string Name => "Calendar (iCal link)";
    private static readonly HttpClient Http = CreateClient();
    private IslandContext _ctx = null!;
    private Timer? _fetch, _check;
    private string _url = "";
    private volatile List<CalEvent> _events = new();
    private readonly HashSet<string> _alerted = new();
    private int _busy;
    private bool _disposed;

    public string LastError { get; private set; } = "";
    public bool Configured => _url.Length > 0;
    public bool Loaded { get; private set; }

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("PCDynamicIsland/0.3");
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
        string url = NormalizeUrl(_ctx.Settings.CalendarUrl);
        if (url == _url) return;
        _url = url; Loaded = false; _events = new(); LastError = "";
        _fetch?.Dispose(); _check?.Dispose(); _fetch = _check = null;
        if (url.Length == 0) return;
        _fetch = new Timer(_ => _ = RefreshAsync(), null, TimeSpan.FromSeconds(3), TimeSpan.FromMinutes(10));
        _check = new Timer(_ => Check(), null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20));
    }

    /// <summary>webcal:// becomes https://; anything that is not http(s) is refused.</summary>
    public static string NormalizeUrl(string? raw)
    {
        var u = (raw ?? "").Trim();
        if (u.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) u = "https://" + u.Substring(9);
        return Uri.TryCreate(u, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? u : "";
    }

    public async Task RefreshAsync()
    {
        if (_url.Length == 0 || Interlocked.Exchange(ref _busy, 1) == 1) return;
        string url = _url;
        try
        {
            string text = await Http.GetStringAsync(url);
            if (url != _url) return;
            _events = IcsCalendar.Parse(text);
            Loaded = true; LastError = "";
            Logger.Info($"Calendar refreshed: {_events.Count} events");
        }
        catch (Exception ex)
        {
            LastError = "Couldn't read the calendar link (check it in Settings > Calendar)";
            Logger.Error("Calendar refresh failed", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
            _ctx.Bus.Publish(new CalendarUpdated(LastError));
        }
    }

    public List<CalOccurrence> Upcoming(int max = 4) => IcsCalendar.Upcoming(_events, DateTime.Now, TimeSpan.FromDays(7), max);

    private void Check()
    {
        try
        {
            var s = _ctx.Settings;
            var now = DateTime.Now;
            foreach (var o in IcsCalendar.Upcoming(_events, now, TimeSpan.FromHours(2), 3))
            {
                double mins = (o.Start - now).TotalMinutes;
                if (mins > Math.Clamp(s.CalendarAlertMinutes, 0, 60) || mins < -1) continue;
                lock (_alerted) { if (!_alerted.Add(o.Key)) continue; if (_alerted.Count > 200) _alerted.Clear(); }
                _ctx.Bus.Publish(new CalendarAlert(o));
            }
        }
        catch (Exception ex) { Logger.Error("Calendar check failed", ex); }
    }

    public void Dispose() { _disposed = true; _fetch?.Dispose(); _check?.Dispose(); }
}
