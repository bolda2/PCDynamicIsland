using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PCDynamicIsland.Core;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace PCDynamicIsland.Modules;

/// <summary>
/// All GSMTC media sources (Spotify, YouTube Music, Chrome, Brave, VLC when it exposes controls, other apps) through Windows
/// Global System Media Transport Controls; which sources are followed is chosen by MediaSessionSelector from the user's settings.
/// No credentials, no web API. Publishes MediaSourceUpdate (provider "gsmtc") for the MediaArbiter.
/// </summary>
public sealed class SpotifyModule : IIslandModule, IMediaControl
{
    public string Name => "Media sessions (GSMTC)";
    public const string ProviderId = "gsmtc";

    private IslandContext _ctx = null!;
    private GlobalSystemMediaTransportControlsSessionManager? _mgr;
    private GlobalSystemMediaTransportControlsSession? _session;
    private string _sessionId = "";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _cts = new();

    private string _lastKey = "", _title = "", _artist = "";
    private ImageSource? _art;
    private Color? _accent;
    private int _artRetries, _pending;
    private bool _disposed;
    private HashSet<string> _prevPlaying = new();
    private readonly List<GlobalSystemMediaTransportControlsSession> _watched = new();

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        ctx.Settings.Changed += OnSettingsChanged;
        _ = InitAsync();
    }

    private async Task InitAsync()
    {
        try
        {
            _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _mgr.SessionsChanged += (_, _) => { SyncWatchers(); QueueRefresh(true); };
            _mgr.CurrentSessionChanged += (_, _) => QueueRefresh(true);
            SyncWatchers();
            QueueRefresh(true);
            Logger.Info("GSMTC session manager ready");
        }
        catch (Exception ex)
        {
            Logger.Error("GSMTC initialisation failed", ex);
            _ctx.Bus.Publish(new MediaSourceUpdate(ProviderId, MediaInfo.Idle, false));
        }
    }

    private void OnSettingsChanged() => QueueRefresh(true);

    private void QueueRefresh(bool props, int delayMs = 80)
    {
        if (_disposed) return;
        if (Interlocked.Exchange(ref _pending, 1) == 1) return;     // coalesce bursts of events
        _ = Task.Run(async () =>
        {
            await Task.Delay(delayMs);
            Interlocked.Exchange(ref _pending, 0);
            await RefreshAsync(props);
        });
    }

    /// <summary>Watch playback state of EVERY session so a source that starts playing can take over automatically.</summary>
    private void SyncWatchers()
    {
        if (_mgr == null) return;
        try
        {
            var now = _mgr.GetSessions().ToList();
            lock (_watched)
            {
                foreach (var w in _watched.Where(w => !now.Contains(w)).ToList())
                {
                    try { w.PlaybackInfoChanged -= OnPlayback; } catch { }
                    _watched.Remove(w);
                }
                foreach (var s in now)
                    if (!_watched.Contains(s)) { s.PlaybackInfoChanged += OnPlayback; _watched.Add(s); }
            }
        }
        catch (Exception ex) { Logger.Error("Session watcher sync failed", ex); }
    }

    private GlobalSystemMediaTransportControlsSession? PickSession()
    {
        if (_mgr == null) return null;
        var cands = new List<SessionCandidate>();
        var map = new Dictionary<string, (GlobalSystemMediaTransportControlsSession S, bool Playing)>();
        foreach (var s in _mgr.GetSessions())
        {
            string id = s.SourceAppUserModelId ?? "";
            bool playing = false;
            try { playing = s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; } catch { }
            cands.Add(new SessionCandidate(id, MediaSourceCatalog.Classify(id), playing));
            if (!map.TryGetValue(id, out var ex) || (playing && !ex.Playing)) map[id] = (s, playing);
        }
        var picked = MediaSessionSelector.Pick(cands, _ctx.Settings, _sessionId.Length == 0 ? null : _sessionId, _prevPlaying);
        _prevPlaying = cands.Where(c => c.Playing && MediaSourceCatalog.IsEnabled(c.Source, _ctx.Settings)).Select(c => c.Id).ToHashSet();
        return picked != null && map.TryGetValue(picked, out var hit) ? hit.S : null;
    }

    private async Task RefreshAsync(bool readProps)
    {
        if (_disposed) return;
        await _gate.WaitAsync();
        try
        {
            var picked = PickSession();
            string id = picked?.SourceAppUserModelId ?? "";
            bool trackChanged = false;

            if (id != _sessionId)
            {
                Detach(_session);
                _session = picked; _sessionId = id;
                Attach(_session);
                _lastKey = ""; _title = _artist = ""; _art = null; _accent = null; _artRetries = 0;
                readProps = true;
            }

            if (_session == null)
            {
                _ctx.Bus.Publish(new MediaSourceUpdate(ProviderId, MediaInfo.Idle, false));
                return;
            }

            if (readProps)
            {
                var p = await _session.TryGetMediaPropertiesAsync();
                string key = $"{p.Title}|{p.Artist}";
                if (key != _lastKey)
                {
                    _lastKey = key; _title = p.Title ?? ""; _artist = p.Artist ?? "";
                    _art = null; _accent = null; _artRetries = 0;
                    trackChanged = !string.IsNullOrEmpty(_title);
                }
                if (_art == null && p.Thumbnail != null)
                    await LoadArtAsync(p.Thumbnail, key);
                if (_art == null && _artRetries < 3 && !string.IsNullOrEmpty(_title))
                {
                    _artRetries++;                       // Spotify often publishes the thumbnail a moment after the title
                    QueueRefresh(true, 700);
                }
            }

            var info = Compose();
            _ctx.Bus.Publish(new MediaSourceUpdate(ProviderId, info, trackChanged));
        }
        catch (Exception ex) { Logger.Error("Spotify refresh failed", ex); }
        finally { _gate.Release(); }
    }

    private MediaInfo Compose()
    {
        var s = _session;
        if (s == null) return MediaInfo.Idle;
        var pb = s.GetPlaybackInfo();
        var tl = s.GetTimelineProperties();
        var st = pb.PlaybackStatus;
        bool playing = st == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var dur = tl.EndTime > tl.StartTime ? tl.EndTime - tl.StartTime : TimeSpan.Zero;
        var pos = tl.Position - tl.StartTime;
        var snap = tl.LastUpdatedTime.UtcDateTime;
        if (snap.Year < 2000) snap = DateTime.UtcNow;
        var c = pb.Controls;
        return new MediaInfo
        {
            HasSession = true,
            Source = MediaSourceCatalog.Classify(_sessionId),
            SourceName = MediaSourceCatalog.Name(MediaSourceCatalog.Classify(_sessionId)),
            Key = _lastKey,
            Title = _title,
            Artist = _artist,
            Status = playing ? "Playing" : st == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused ? "Paused" : "Stopped",
            IsPlaying = playing,
            Duration = dur,
            BasePosition = pos < TimeSpan.Zero ? TimeSpan.Zero : pos,
            SnapshotUtc = snap,
            Rate = pb.PlaybackRate ?? 1.0,
            Art = _art,
            Accent = _accent,
            CanPlayPause = c.IsPlayPauseToggleEnabled || c.IsPlayEnabled || c.IsPauseEnabled,
            CanNext = c.IsNextEnabled,
            CanPrev = c.IsPreviousEnabled,
            CanSeek = c.IsPlaybackPositionEnabled && dur > TimeSpan.Zero,
        };
    }

    private async Task LoadArtAsync(IRandomAccessStreamReference thumb, string key)
    {
        try
        {
            using IRandomAccessStreamWithContentType st = await thumb.OpenReadAsync();
            ulong size = st.Size;
            if (size == 0 || size > 8_000_000) return;
            var reader = new DataReader(st.GetInputStreamAt(0));
            await reader.LoadAsync((uint)size);
            var bytes = new byte[size];
            reader.ReadBytes(bytes);

            var bmp = new BitmapImage();
            using (var ms = new MemoryStream(bytes))
            {
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 256;
                bmp.StreamSource = ms;
                bmp.EndInit();
            }
            bmp.Freeze();
            _art = bmp;
            _accent = ColorExtractor.Extract(bmp, Convert.ToHexString(SHA256.HashData(bytes)));
        }
        catch (Exception ex) { Logger.Error($"Artwork load failed for '{key}'", ex); }
    }

    private void Attach(GlobalSystemMediaTransportControlsSession? s)
    {
        if (s == null) return;
        s.MediaPropertiesChanged += OnProps;
        s.TimelinePropertiesChanged += OnTimeline;   // PlaybackInfoChanged is handled for all sessions in SyncWatchers
    }

    private void Detach(GlobalSystemMediaTransportControlsSession? s)
    {
        if (s == null) return;
        try
        {
            s.MediaPropertiesChanged -= OnProps;
            s.TimelinePropertiesChanged -= OnTimeline;
        }
        catch { }
    }

    private void OnProps(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs a) => QueueRefresh(true);
    private void OnPlayback(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs a) => QueueRefresh(false);
    private void OnTimeline(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs a) => QueueRefresh(false);

    // ---- IMediaControl ----
    public async Task PlayPauseAsync() { var s = _session; if (s != null) await s.TryTogglePlayPauseAsync(); }
    public async Task NextAsync() { var s = _session; if (s != null) await s.TrySkipNextAsync(); }
    public async Task PreviousAsync() { var s = _session; if (s != null) await s.TrySkipPreviousAsync(); }
    public async Task SeekAsync(TimeSpan position)
    {
        var s = _session; if (s == null) return;
        var tl = s.GetTimelineProperties();
        await s.TryChangePlaybackPositionAsync((tl.StartTime + position).Ticks);
    }

    public void Dispose()
    {
        _disposed = true;
        _ctx.Settings.Changed -= OnSettingsChanged;
        Detach(_session);
        lock (_watched) { foreach (var w in _watched) { try { w.PlaybackInfoChanged -= OnPlayback; } catch { } } _watched.Clear(); }
        _cts.Cancel();
    }
}
