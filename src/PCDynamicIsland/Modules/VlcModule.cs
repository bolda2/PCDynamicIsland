using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// VLC through its built-in HTTP ("web") interface on 127.0.0.1 - VLC 3.x does not publish Windows media controls (GSMTC).
/// The user must enable it once: VLC > Tools > Preferences > Show settings: All > Interface > Main interfaces > tick "Web",
/// then Main interfaces > Lua > Lua HTTP > set a password. Polling only happens while vlc.exe is running (no process = no work).
/// If GSMTC already reports VLC, MediaArbiter ignores this provider (no duplicate sessions).
/// </summary>
public sealed class VlcModule : IIslandModule, IMediaControl
{
    public string Name => "VLC (web interface)";
    public const string ProviderId = "vlc";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(2) };
    private IslandContext _ctx = null!;
    private Timer? _timer;
    private int _busy;
    private bool _disposed, _reportedNone = true, _loggedFailure;
    private string _lastKey = "", _artKey = "";
    private ImageSource? _art;
    private Color? _accent;
    private MediaInfo? _last;

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        ctx.Settings.Changed += Apply;
        Apply();
    }

    private void Apply()
    {
        if (_disposed) return;
        bool want = _ctx.Settings.SrcVlc && _ctx.Settings.VlcWebEnabled;
        if (want && _timer == null) _timer = new Timer(state => { _ = PollAsync(); }, null, 1000, 2000);
        else if (!want && _timer != null) { _timer.Dispose(); _timer = null; ReportNone(); }
    }

    private static bool IsVlcRunning()
    {
        var ps = Process.GetProcessesByName("vlc");
        bool running = ps.Length > 0;
        foreach (var p in ps) p.Dispose();
        return running;
    }

    private HttpRequestMessage NewRequest(string pathAndQuery)
    {
        var s = _ctx.Settings;
        var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{s.VlcPort}{pathAndQuery}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + s.VlcSecret)));
        return req;
    }

    private async Task<JsonDocument?> RequestAsync(string pathAndQuery)
    {
        using var req = NewRequest(pathAndQuery);
        using var resp = await Http.SendAsync(req);
        if (resp.StatusCode == HttpStatusCode.Unauthorized)
        {
            if (!_loggedFailure) { _loggedFailure = true; Logger.Info("VLC web interface rejected the password (set the same password in Settings > Media)."); }
            return null;
        }
        if (!resp.IsSuccessStatusCode) return null;
        _loggedFailure = false;
        return JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
    }

    private async Task PollAsync()
    {
        if (_disposed || Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            if (!IsVlcRunning()) { ReportNone(); return; }
            using var doc = await RequestAsync("/requests/status.json");
            if (doc == null) { ReportNone(); return; }
            var root = doc.RootElement;
            string state = Str(root, "state");
            if (state != "playing" && state != "paused") { ReportNone(); return; }

            JsonElement meta = default; bool hasMeta = false;
            if (root.TryGetProperty("information", out var inf) && inf.TryGetProperty("category", out var cat) && cat.TryGetProperty("meta", out var m))
            { meta = m; hasMeta = true; }
            string title = hasMeta ? Str(meta, "title") : "";
            if (title.Length == 0 && hasMeta) title = Str(meta, "filename");
            string artist = hasMeta ? Str(meta, "artist") : "";
            if (artist.Length == 0 && hasMeta) artist = Str(meta, "album");
            string plid = root.TryGetProperty("currentplid", out var p) ? p.ToString() : "";
            string key = $"{plid}|{title}|{artist}";
            double len = Num(root, "length"), time = Num(root, "time");

            bool trackChanged = key != _lastKey;
            if (trackChanged) { _lastKey = key; _art = null; _accent = null; _artKey = ""; }
            if (_art == null && _artKey != key && hasMeta && Str(meta, "artwork_url").Length > 0)
            {
                _artKey = key;
                await LoadArtAsync();
            }

            var info = new MediaInfo
            {
                HasSession = true,
                Source = MediaSource.Vlc,
                SourceName = "VLC",
                Key = key,
                Title = title,
                Artist = artist,
                Status = state == "playing" ? "Playing" : "Paused",
                IsPlaying = state == "playing",
                Duration = TimeSpan.FromSeconds(Math.Max(0, len)),
                BasePosition = TimeSpan.FromSeconds(Math.Max(0, time)),
                SnapshotUtc = DateTime.UtcNow,
                Rate = 1.0,
                Art = _art,
                Accent = _accent,
                CanPlayPause = true, CanNext = true, CanPrev = true,
                CanSeek = len > 0,
            };
            if (!trackChanged && _last != null && !_reportedNone && Same(_last, info)) return;   // nothing new: stay quiet
            _last = info; _reportedNone = false;
            _ctx.Bus.Publish(new MediaSourceUpdate(ProviderId, info, trackChanged && title.Length > 0));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            if (!_loggedFailure)
            {
                _loggedFailure = true;
                Logger.Info($"VLC is running but its web interface is not reachable on port {_ctx.Settings.VlcPort} (enable it in VLC preferences).");
            }
            ReportNone();
        }
        catch (Exception ex) { Logger.Error("VLC poll failed", ex); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    private static bool Same(MediaInfo a, MediaInfo b) =>
        a.Key == b.Key && a.Status == b.Status && a.Duration == b.Duration && a.Art == b.Art
        && Math.Abs((a.PositionNow - b.BasePosition).TotalSeconds) < 2.5;

    private async Task LoadArtAsync()
    {
        try
        {
            using var req = NewRequest("/art");
            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return;
            if (!(resp.Content.Headers.ContentType?.MediaType ?? "").StartsWith("image", StringComparison.OrdinalIgnoreCase)) return;
            var bytes = await resp.Content.ReadAsByteArrayAsync();
            if (bytes.Length == 0 || bytes.Length > 8_000_000) return;
            if (ArtDecoder.TryDecode(bytes, out var img, out var acc)) { _art = img; _accent = acc; }
        }
        catch (Exception ex) { Logger.Error("VLC artwork failed", ex); }
    }

    private void ReportNone()
    {
        if (_reportedNone) return;
        _reportedNone = true; _last = null; _lastKey = ""; _art = null; _accent = null;
        _ctx.Bus.Publish(new MediaSourceUpdate(ProviderId, MediaInfo.Idle, false));
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static double Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    // ---- IMediaControl (VLC commands; every command is followed by an immediate refresh) ----
    private async Task CommandAsync(string query)
    {
        try { using var _ = await RequestAsync("/requests/status.json?command=" + query); }
        catch (Exception ex) { Logger.Error("VLC command failed", ex); }
        _ = PollAsync();
    }

    public Task PlayPauseAsync() => CommandAsync("pl_pause");
    public Task NextAsync() => CommandAsync("pl_next");
    public Task PreviousAsync() => CommandAsync("pl_previous");
    public Task SeekAsync(TimeSpan position) => CommandAsync("seek&val=" + (int)position.TotalSeconds);

    public void Dispose()
    {
        _disposed = true;
        if (_ctx != null) _ctx.Settings.Changed -= Apply;
        _timer?.Dispose();
    }
}
