using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace PCDynamicIsland.Core;

/// <summary>
/// Sits between media providers (GSMTC, VLC web interface) and the UI. Providers publish MediaSourceUpdate; the arbiter keeps the
/// latest per provider, picks ONE active provider (a provider that just started playing wins, otherwise the current one is kept),
/// suppresses the VLC web provider when GSMTC already reports VLC (no duplicates), publishes MediaUpdated/TrackStarted and routes
/// transport commands only to the active provider (no conflicting controls).
/// </summary>
public sealed class MediaArbiter : IMediaControl, IDisposable
{
    private readonly EventBus _bus;
    private readonly object _gate = new();
    private readonly Dictionary<string, MediaInfo> _latest = new();
    private readonly Dictionary<string, IMediaControl> _controls = new();
    private readonly List<string> _order = new();
    private readonly HashSet<string> _prevPlaying = new();
    private readonly IDisposable _sub;
    private string? _active;

    public MediaArbiter(EventBus bus)
    {
        _bus = bus;
        _sub = bus.Subscribe<MediaSourceUpdate>(OnUpdate);
    }

    public string? ActiveProvider { get { lock (_gate) return _active; } }

    /// <summary>Registration order is the tie-break priority (first = preferred).</summary>
    public void Register(string provider, IMediaControl control)
    {
        lock (_gate)
        {
            _controls[provider] = control;
            if (!_order.Contains(provider)) _order.Add(provider);
        }
    }

    private void OnUpdate(MediaSourceUpdate u)
    {
        MediaUpdated pub; TrackStarted? ts = null;
        lock (_gate)
        {
            _latest[u.Provider] = u.Info;
            var before = _active;
            _active = Choose();
            if (_active == null) pub = new MediaUpdated(MediaInfo.Idle);
            else
            {
                var info = _latest[_active];
                pub = new MediaUpdated(info);
                bool switched = before != _active;
                if (info.IsPlaying && !string.IsNullOrEmpty(info.Title) && ((u.TrackChanged && u.Provider == _active) || switched))
                    ts = new TrackStarted(info);
            }
        }
        _bus.Publish(pub);
        if (ts != null) _bus.Publish(ts);
    }

    private string? Choose()
    {
        var cands = _order.Where(p => _latest.TryGetValue(p, out var i) && i.HasSession).ToList();
        // GSMTC already exposes VLC -> ignore the web-interface duplicate.
        if (_latest.TryGetValue("gsmtc", out var g) && g.HasSession && g.Source == MediaSource.Vlc) cands.Remove("vlc");
        // The Brave extension bridge knows the exact tab (and next/prev/seek handlers): when it reports a live session, drop GSMTC's duplicate "Brave" session.
        if (_latest.TryGetValue("brave", out var bv) && bv.HasSession && _latest.TryGetValue("gsmtc", out var g2) && g2.HasSession && g2.Source == MediaSource.Brave) cands.Remove("gsmtc");
        if (cands.Count == 0) { _prevPlaying.Clear(); return null; }

        var playing = cands.Where(p => _latest[p].IsPlaying).ToList();
        var fresh = playing.Where(p => !_prevPlaying.Contains(p)).ToList();
        _prevPlaying.Clear();
        foreach (var p in playing) _prevPlaying.Add(p);

        if (fresh.Count > 0) return fresh.Contains(_active ?? "") ? _active : fresh[0];
        if (playing.Count > 0) return playing.Contains(_active ?? "") ? _active : playing[0];
        return _active != null && cands.Contains(_active) ? _active : cands[0];
    }

    private IMediaControl? ActiveControl()
    {
        lock (_gate) return _active != null && _controls.TryGetValue(_active, out var c) ? c : null;
    }

    public Task PlayPauseAsync() => ActiveControl()?.PlayPauseAsync() ?? Task.CompletedTask;
    public Task NextAsync() => ActiveControl()?.NextAsync() ?? Task.CompletedTask;
    public Task PreviousAsync() => ActiveControl()?.PreviousAsync() ?? Task.CompletedTask;
    public Task SeekAsync(TimeSpan position) => ActiveControl()?.SeekAsync(position) ?? Task.CompletedTask;

    public void Dispose() => _sub.Dispose();
}
