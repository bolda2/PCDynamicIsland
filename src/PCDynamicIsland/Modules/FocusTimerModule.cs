using System;
using System.Windows.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>Pomodoro focus timer: wraps FocusTimerEngine with a 250 ms UI-thread timer that only runs while a phase is counting down.</summary>
public sealed class FocusTimerModule : IIslandModule
{
    public string Name => "Focus timer";
    public FocusTimerEngine Engine { get; } = new();
    private IslandContext _ctx = null!;
    private DispatcherTimer _timer = null!;
    private int _lastSecond = -1;

    public bool Enabled => _ctx.Settings.FocusTimer;
    public FocusSnapshot Snapshot => Engine.Snapshot;

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => OnTick();
        ctx.Settings.Changed += Apply;
        Apply();
    }

    private void Apply()
    {
        var s = _ctx.Settings;
        Engine.Configure(TimeSpan.FromMinutes(Math.Clamp(s.FocusWorkMinutes, 1, 180)),
            TimeSpan.FromMinutes(Math.Clamp(s.FocusBreakMinutes, 1, 60)),
            TimeSpan.FromMinutes(Math.Clamp(s.FocusLongBreakMinutes, 1, 120)),
            s.FocusSessionsBeforeLong, s.FocusAutoStartNext);
        if (!s.FocusTimer && Engine.Snapshot.Run != FocusRun.Idle) Reset();
        else Publish("tick");
    }

    private void Publish(string reason) => _ctx.Bus.Publish(new FocusTick(Engine.Snapshot, reason));

    /// <summary>Start (idle), resume (paused) or pause (running).</summary>
    public void Toggle()
    {
        if (!Enabled) return;
        switch (Engine.Snapshot.Run)
        {
            case FocusRun.Running: Pause(); break;
            case FocusRun.Paused: Resume(); break;
            default: StartTimer(); break;
        }
    }

    public void StartTimer() { if (!Enabled) return; Engine.Start(); _timer.Start(); _lastSecond = -1; Publish("started"); }
    public void Pause() { Engine.Pause(); _timer.Stop(); Publish("paused"); }
    public void Resume() { Engine.Resume(); _timer.Start(); Publish("resumed"); }
    public void Reset() { Engine.Reset(); _timer.Stop(); Publish("reset"); }

    private void OnTick()
    {
        if (Engine.Tick(out var finished))
        {
            var snap = Engine.Snapshot;
            if (_ctx.Settings.FocusSound) { try { System.Media.SystemSounds.Asterisk.Play(); } catch { } }
            string title, message;
            if (finished == FocusPhase.Work)
            {
                title = "Focus session complete";
                message = $"Take a {(int)snap.Total.TotalMinutes} min {(snap.Phase == FocusPhase.LongBreak ? "long " : "")}break";
            }
            else { title = "Break over"; message = snap.Run == FocusRun.Running ? "Next focus session started" : "Ready for the next focus session"; }
            if (snap.Run != FocusRun.Running) _timer.Stop();
            _ctx.Bus.Publish(new NotificationPosted(title, message, "focus", _ctx.Settings.NotificationSeconds));
            Publish("completed");
            return;
        }
        int sec = (int)Engine.Snapshot.Remaining.TotalSeconds;
        if (sec != _lastSecond) { _lastSecond = sec; Publish("tick"); }
    }

    public void Dispose()
    {
        if (_ctx != null) _ctx.Settings.Changed -= Apply;
        _timer?.Stop();
    }
}
