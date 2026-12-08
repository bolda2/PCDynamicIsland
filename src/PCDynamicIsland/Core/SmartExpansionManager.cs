using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using PCDynamicIsland.Views;

namespace PCDynamicIsland.Core;

/// <summary>
/// Decides when the island expands/collapses. UI-thread only.
/// Rules: identical event keys within 1.5 s are dropped; a lower-priority event cannot interrupt a higher-priority one that is still
/// showing; notification-class events (priority >= 2, not volume) that are blocked or arrive while an equal-priority one is showing are
/// QUEUED (max 4, max 20 s old) and shown one after another, so nothing overlaps and nothing is silently lost;
/// user-pinned (clicked / scrolled) expansion suppresses automatic events.
/// </summary>
public sealed class SmartExpansionManager
{
    private readonly AppSettings _s;
    private readonly IIslandPresenter _w;
    private readonly DispatcherTimer _autoTimer = new();
    private readonly DispatcherTimer _hoverTimer = new();
    private readonly DispatcherTimer _hoverDelayTimer = new();
    private readonly Dictionary<string, DateTime> _recent = new();
    private readonly List<(IslandRequest R, DateTime At)> _queue = new();
    private IslandRequest? _active;
    private DateTime _activeSince;
    private bool _pinned, _hover;
    // Island IQ feedback about the card on screen
    private IslandRequest? _learnR;
    private DateTime _learnAt;
    private bool _learnEngaged;
    private int _learnAction;
    private readonly List<(IslandRequest R, DateTime At)> _deferred = new();
    private readonly DispatcherTimer _deferTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>Island IQ: decides how a request is shown (null = show as asked).</summary>
    public Func<IslandRequest, IQDecision?>? Brain { get; set; }
    /// <summary>A request Island IQ turned into a silent drop-in (icon only).</summary>
    public Action<IslandRequest>? Dropped { get; set; }
    /// <summary>True while deferred requests should keep waiting (you're still typing).</summary>
    public Func<bool>? StillBusy { get; set; }
    /// <summary>What happened to a shown card: (request, engaged, seconds you kept it, button used 0/1/2).</summary>
    public Action<IslandRequest, bool, double, int>? Learned { get; set; }

    public SmartExpansionManager(AppSettings s, IIslandPresenter w)
    {
        _s = s; _w = w;
        _autoTimer.Tick += (_, _) => OnAutoTimerElapsed();
        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer.Stop();
            if (_hover) return;
            _pinned = false; _active = null; _w.Collapse();
        };
        _deferTimer.Tick += (_, _) => ReleaseDeferred(false);
        _hoverDelayTimer.Tick += (_, _) =>
        {
            _hoverDelayTimer.Stop();
            if (_hover && _s.HoverExpand && !_pinned && _active == null) _w.PresentMedia();
        };
    }

    public bool IsPinned => _pinned;
    public int QueuedCount => _queue.Count;

    private static bool Queueable(IslandRequest r) => r.Priority >= 2 && r.Kind != IslandKind.Volume;

    /// <summary>Called when the auto-collapse timer fires (internal so tests can drive it without a dispatcher loop).</summary>
    internal void OnAutoTimerElapsed()
    {
        _autoTimer.Stop();
        if (_hover) { Arm(1.5); return; }          // never collapse under the cursor
        EndLearn();
        _active = null;
        if (!ShowNextQueued()) _w.Collapse();
    }

    private bool ShowNextQueued()
    {
        var now = DateTime.UtcNow;
        _queue.RemoveAll(q => (now - q.At).TotalSeconds > 20);
        if (_queue.Count == 0) return false;
        var best = _queue.OrderByDescending(q => q.R.Priority).ThenBy(q => q.At).First();
        _queue.Remove(best);
        _active = best.R; _activeSince = now;
        _w.Present(best.R);
        BeginLearn(best.R);
        Arm(best.R.Seconds);
        return true;
    }

    private void Enqueue(IslandRequest r)
    {
        if (!Queueable(r)) return;
        _queue.RemoveAll(q => q.R.Key == r.Key);
        _queue.Add((r, DateTime.UtcNow));
        while (_queue.Count > 4) _queue.RemoveAt(0);
    }

    /// <summary>Optional filter (e.g. quiet while on a call); false = the request is dropped.</summary>
    public Func<IslandRequest, bool>? Gate { get; set; }

    public void Submit(IslandRequest r)
    {
        if (!_s.SmartExpansion) return;
        if (Gate != null && !Gate(r)) return;
        if (r.Kind == IslandKind.Volume && !_s.VolumeNotifications) return;
        if (r.Kind == IslandKind.Device && !_s.DeviceNotifications) return;

        var now = DateTime.UtcNow;
        if (!_releasing && _recent.TryGetValue(r.Key, out var last) && (now - last).TotalSeconds < 1.5) return;   // duplicate (a released deferred card isn't one)
        _recent[r.Key] = now;
        if (_recent.Count > 64)
            foreach (var k in _recent.Where(p => (now - p.Value).TotalSeconds > 30).Select(p => p.Key).ToList()) _recent.Remove(k);

        if (_pinned) return;

        // Island IQ: open, glance, drop in silently, or wait for a pause in your typing
        if (!_releasing && Brain?.Invoke(r) is { } d)
        {
            switch (d.Action)
            {
                case IQAction.Drop: Dropped?.Invoke(r); return;
                case IQAction.Defer:
                    _deferred.RemoveAll(q => q.R.Key == r.Key);
                    _deferred.Add((r, now));
                    while (_deferred.Count > 6) _deferred.RemoveAt(0);
                    _deferTimer.Start();
                    return;
                case IQAction.Glance: r = r with { Shape = IslandShape.Mini, Seconds = d.Seconds }; break;
                default:
                    r = r with { Seconds = d.Seconds };
                    if (d.SwapActions) r = r with { Action1 = r.Action2, Action2 = r.Action1, OnAction1 = r.OnAction2, OnAction2 = r.OnAction1 };
                    break;
            }
        }

        if (_active != null && (now - _activeSince).TotalSeconds < _active.Seconds)
        {
            if (_active.Priority > r.Priority) { Enqueue(r); return; }
            if (_active.Priority == r.Priority && Queueable(r) && Queueable(_active)) { Enqueue(r); return; }
        }

        EndLearn();
        _active = r; _activeSince = now;
        _hoverTimer.Stop();
        _w.Present(r);
        BeginLearn(r);
        Arm(r.Seconds);
    }

    private bool _releasing;

    /// <summary>Updates the card on show in place (same key) without replaying it or queueing a second one; false when it isn't showing.</summary>
    public bool Refresh(IslandRequest r)
    {
        if (_active == null || _active.Key != r.Key) return false;
        _active = r with { Seconds = _active.Seconds };
        _w.Present(_active);
        return true;
    }

    /// <summary>A card still waiting its turn (queued, or held back while you type) takes the newer version; false when none waits.</summary>
    public bool UpdateWaiting(IslandRequest r)
    {
        int i = _queue.FindIndex(q => q.R.Key == r.Key);
        if (i >= 0) { _queue[i] = (r, _queue[i].At); return true; }
        i = _deferred.FindIndex(q => q.R.Key == r.Key);
        if (i >= 0) { _deferred[i] = (r, _deferred[i].At); return true; }
        return false;
    }

    /// <summary>Something worth watching joined the card on show (a goal's drawing): it stays at least this long from now.</summary>
    public bool KeepOpen(IslandRequest r, double seconds)
    {
        if (_active == null || _active.Key != r.Key) return false;
        _active = r with { Seconds = seconds };
        Arm(seconds);
        return true;
    }

    /// <summary>Deferred cards come out as soon as you pause typing (or after 25 s at most), the newest first.</summary>
    internal void ReleaseDeferred(bool force)
    {
        if (_deferred.Count == 0) { _deferTimer.Stop(); return; }
        var now = DateTime.UtcNow;
        bool overdue = _deferred.Any(q => (now - q.At).TotalSeconds > 25);
        if (!force && !overdue && StillBusy?.Invoke() == true) return;
        var list = _deferred.ToList(); _deferred.Clear(); _deferTimer.Stop();
        _releasing = true;
        try { foreach (var q in list.OrderBy(q => q.R.Priority)) Submit(q.R); }
        finally { _releasing = false; }
    }

    public int DeferredCount => _deferred.Count;

    private void BeginLearn(IslandRequest r) { _learnR = r; _learnAt = DateTime.UtcNow; _learnEngaged = false; _learnAction = 0; }

    private void EndLearn()
    {
        var r = _learnR; if (r == null) return;
        _learnR = null;
        Learned?.Invoke(r, _learnEngaged, (DateTime.UtcNow - _learnAt).TotalSeconds, _learnAction);
    }

    /// <summary>A button of the card on screen was used (1 or 2).</summary>
    public void NoteAction(int which) { if (_learnR != null) { _learnEngaged = true; _learnAction = which; } }

    /// <summary>User-initiated display (tray menu, mouse wheel paging). Bypasses smart-expansion settings, dedupe and queueing.
    /// null request = media panel. pin = stay until the user clicks away / inactivity.</summary>
    public void Show(IslandRequest? r, bool pin)
    {
        EndLearn();
        _autoTimer.Stop(); _hoverTimer.Stop(); _hoverDelayTimer.Stop();
        _queue.Clear();
        _pinned = pin;
        _active = pin ? null : r;
        _activeSince = DateTime.UtcNow;
        if (r == null) _w.PresentMedia(); else _w.Present(r);
        if (pin) { if (!_hover) StartHoverCountdown(); }
        else if (r != null) Arm(r.Seconds);
    }

    public void ClickToggle()
    {
        if (_learnR != null) { _learnEngaged = true; EndLearn(); }
        if (_pinned) { _pinned = false; _active = null; _autoTimer.Stop(); _w.Collapse(); return; }
        _pinned = true; _active = null; _autoTimer.Stop();
        if (_w.Mode != IslandMode.Widget) _w.PresentMedia();   // a widget card the user clicked stays as it is, but pinned
        if (!_hover) StartHoverCountdown();
    }

    public void HoverEnter()
    {
        _hover = true; _hoverTimer.Stop();
        if (_learnR != null) _learnEngaged = true;
        if (!_s.HoverExpand || _pinned || _active != null) return;
        int delay = Math.Clamp(_s.HoverDelayMs, 0, 2000);
        if (delay == 0) { _w.PresentMedia(); return; }
        // expand only if the cursor rests on the island: passing over it (e.g. on the way to browser tabs) does nothing
        _hoverDelayTimer.Interval = TimeSpan.FromMilliseconds(delay);
        _hoverDelayTimer.Stop(); _hoverDelayTimer.Start();
    }

    public void HoverLeave()
    {
        _hover = false; _hoverDelayTimer.Stop();
        if (_active == null) StartHoverCountdown();
    }

    private void StartHoverCountdown()
    {
        // pinned panels collapse after inactivity; hover-only panels collapse quickly
        _hoverTimer.Interval = TimeSpan.FromSeconds(_pinned ? Math.Max(8, _s.AutoCollapseSeconds * 2) : 0.6);
        _hoverTimer.Start();
    }

    private void Arm(double seconds)
    {
        _autoTimer.Interval = TimeSpan.FromSeconds(Math.Max(1, seconds));
        _autoTimer.Stop(); _autoTimer.Start();
    }
}
