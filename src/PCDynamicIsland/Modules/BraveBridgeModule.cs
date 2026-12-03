using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Media provider "brave": a loopback-only (127.0.0.1) HTTP listener the Brave MV3 extension posts the playing tab's state to once per second.
/// Off by default; refuses requests without the bearer token (DPAPI-protected in settings), with a foreign Host or a web-page Origin.
/// Commands (play/pause, next, previous, seek) are queued and handed back in the reply to the next post, so the app never connects out.
/// If the extension stops posting for 6 s the source reports "no session". Artwork is fetched only from public https hosts, max 2 MB.
/// NEVER run against a real Brave yet.
/// </summary>
public sealed class BraveBridgeModule : IIslandModule, IMediaControl
{
    public string Name => "Brave bridge";
    public const string ProviderId = "brave";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };

    private IslandContext _ctx = null!;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Timer? _staleTimer;
    private readonly BraveCommandQueue _commands = new();
    private readonly SemaphoreSlim _slots = new(4, 4);
    private readonly object _gate = new();
    private int _port; private bool _applying, _disposed, _reportedNone = true;
    private DateTime _lastSeen = DateTime.MinValue;
    private string _lastKey = "", _artKey = "";
    private ImageSource? _art; private Color? _accent;
    /// <summary>Why the listener is not running although enabled (shown in Settings); empty = fine or disabled.</summary>
    public string Problem { get; private set; } = "";

    public void Start(IslandContext ctx) { _ctx = ctx; ctx.Settings.Changed += Apply; Apply(); }

    private void Apply()
    {
        if (_disposed || _applying) return;
        _applying = true;
        try
        {
            var s = _ctx.Settings;
            if (s.BraveBridgeEnabled && string.IsNullOrEmpty(s.BraveToken)) { s.BraveToken = BraveBridgeLogic.NewToken(); s.Commit(); }
            bool want = s.BraveBridgeEnabled && s.SrcBrave;
            lock (_gate)
            {
                if (want && (_listener == null || _port != s.BraveBridgePort)) { StopListener(); StartListener(s.BraveBridgePort); }
                else if (!want && _listener != null) { StopListener(); Problem = ""; ReportNone(); }
            }
        }
        catch (Exception ex) { Logger.Error("Brave bridge apply failed", ex); }
        finally { _applying = false; }
    }

    private void StartListener(int port)
    {
        try
        {
            var l = new TcpListener(IPAddress.Loopback, Math.Clamp(port, 1024, 65535));
            l.Start(8);
            _listener = l; _port = ((IPEndPoint)l.LocalEndpoint).Port; _cts = new CancellationTokenSource(); Problem = "";
            var ct = _cts.Token;
            _ = Task.Run(() => AcceptLoopAsync(l, ct));
            _staleTimer = new Timer(_ => CheckStale(), null, 2000, 2000);
            Logger.Info($"Brave bridge listening on 127.0.0.1:{_port}");
        }
        catch (Exception ex)
        {
            Problem = ex is SocketException ? $"Port {port} is in use - choose another port" : "Could not start the listener";
            Logger.Info("Brave bridge start failed: " + ex.GetType().Name);
            _listener = null;
        }
    }

    private void StopListener()
    {
        _staleTimer?.Dispose(); _staleTimer = null;
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _cts?.Dispose(); _cts = null; _listener = null;
    }

    private async Task AcceptLoopAsync(TcpListener l, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await l.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
            catch { break; }
            if (!_slots.Wait(0)) { c.Dispose(); continue; }     // at most 4 connections at a time
            _ = Task.Run(async () => { try { await HandleAsync(c, ct).ConfigureAwait(false); } finally { _slots.Release(); } });
        }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(5));
                var stream = client.GetStream();
                var req = await MiniHttp.ReadRequestAsync(stream, cts.Token).ConfigureAwait(false);
                if (req == null) { await MiniHttp.WriteResponseAsync(stream, 400, "{\"error\":\"bad request\"}", cts.Token).ConfigureAwait(false); return; }
                var res = BraveBridgeHandler.Process(req, _port, _ctx.Settings.BraveToken, _commands);
                await MiniHttp.WriteResponseAsync(stream, res.Status, res.Body, cts.Token).ConfigureAwait(false);
                if (res.Media != null) await OnMediaAsync(res.Media).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or System.IO.IOException or ObjectDisposedException) { }
            catch (Exception ex) { Logger.Error("Brave bridge request failed", ex); }
        }
    }

    private async Task OnMediaAsync(BraveMedia m)
    {
        _lastSeen = DateTime.UtcNow;
        var info = BraveBridgeHandler.ToMediaInfo(m);
        bool trackChanged = info.Key != _lastKey;
        if (trackChanged) { _lastKey = info.Key; _art = null; _accent = null; _artKey = ""; }
        if (_art == null && _artKey != info.Key && BraveBridgeHandler.IsSafeArtworkUrl(m.ArtworkUrl))
        {
            _artKey = info.Key;
            await LoadArtAsync(m.ArtworkUrl).ConfigureAwait(false);
        }
        var withArt = new MediaInfo
        {
            HasSession = true, Source = info.Source, SourceName = info.SourceName, Key = info.Key, Title = info.Title, Artist = info.Artist,
            Status = info.Status, IsPlaying = info.IsPlaying, Duration = info.Duration, BasePosition = info.BasePosition, SnapshotUtc = info.SnapshotUtc,
            Rate = 1.0, Art = _art, Accent = _accent, CanPlayPause = true, CanNext = info.CanNext, CanPrev = info.CanPrev, CanSeek = info.CanSeek
        };
        _reportedNone = false;
        _ctx.Bus.Publish(new MediaSourceUpdate(ProviderId, withArt, trackChanged && m.Title.Length > 0));
    }

    private async Task LoadArtAsync(string url)
    {
        try
        {
            using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentLength is > 2_000_000) return;
            if (!(resp.Content.Headers.ContentType?.MediaType ?? "").StartsWith("image", StringComparison.OrdinalIgnoreCase)) return;
            var bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            if (bytes.Length == 0 || bytes.Length > 2_000_000) return;
            if (ArtDecoder.TryDecode(bytes, out var img, out var acc)) { _art = img; _accent = acc; }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
        catch (Exception ex) { Logger.Error("Brave artwork failed", ex); }
    }

    private void CheckStale() { if (!_reportedNone && BraveBridgeLogic.IsStale(_lastSeen, DateTime.UtcNow)) ReportNone(); }

    private void ReportNone()
    {
        if (_reportedNone) return;
        _reportedNone = true; _lastKey = ""; _art = null; _accent = null;
        _ctx.Bus.Publish(new MediaSourceUpdate(ProviderId, MediaInfo.Idle, false));
    }

    public Task PlayPauseAsync() { _commands.EnqueueSimple("playpause"); return Task.CompletedTask; }
    public Task NextAsync() { _commands.EnqueueSimple("next"); return Task.CompletedTask; }
    public Task PreviousAsync() { _commands.EnqueueSimple("prev"); return Task.CompletedTask; }
    public Task SeekAsync(TimeSpan position) { _commands.EnqueueSeek(position.TotalSeconds); return Task.CompletedTask; }

    public void Dispose()
    {
        _disposed = true;
        if (_ctx != null) _ctx.Settings.Changed -= Apply;
        lock (_gate) StopListener();
    }
}
