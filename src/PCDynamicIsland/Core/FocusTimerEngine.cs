using System;

namespace PCDynamicIsland.Core;

public enum FocusPhase { Work, ShortBreak, LongBreak }
public enum FocusRun { Idle, Running, Paused }

public sealed record FocusSnapshot(FocusPhase Phase, FocusRun Run, TimeSpan Remaining, TimeSpan Total, int CompletedWork)
{
    public string PhaseName => Phase switch { FocusPhase.Work => "Focus", FocusPhase.ShortBreak => "Short break", _ => "Long break" };
    /// <summary>0..1 elapsed fraction of the current phase.</summary>
    public double Elapsed => Total <= TimeSpan.Zero ? 0 : Math.Clamp(1 - Remaining.TotalSeconds / Total.TotalSeconds, 0, 1);
}

/// <summary>Pomodoro state machine (no UI, injectable clock). Work -> short break ... every Nth work session -> long break.</summary>
public sealed class FocusTimerEngine
{
    public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;
    public TimeSpan Work { get; private set; } = TimeSpan.FromMinutes(25);
    public TimeSpan Short { get; private set; } = TimeSpan.FromMinutes(5);
    public TimeSpan Long { get; private set; } = TimeSpan.FromMinutes(15);
    public int SessionsBeforeLong { get; private set; } = 4;
    public bool AutoStartNext { get; private set; }

    private FocusPhase _phase = FocusPhase.Work;
    private FocusRun _run = FocusRun.Idle;
    private DateTime _endsAt;
    private TimeSpan _remaining = TimeSpan.FromMinutes(25);
    private int _completed;

    public void Configure(TimeSpan work, TimeSpan shortBreak, TimeSpan longBreak, int sessionsBeforeLong, bool autoStartNext)
    {
        Work = work; Short = shortBreak; Long = longBreak;
        SessionsBeforeLong = Math.Max(1, sessionsBeforeLong); AutoStartNext = autoStartNext;
        if (_run == FocusRun.Idle) _remaining = DurationOf(_phase);   // new durations apply immediately only when nothing is running
    }

    private TimeSpan DurationOf(FocusPhase p) => p switch { FocusPhase.Work => Work, FocusPhase.ShortBreak => Short, _ => Long };

    public FocusSnapshot Snapshot
    {
        get
        {
            var rem = _run == FocusRun.Running ? Max0(_endsAt - Clock()) : _remaining;
            return new FocusSnapshot(_phase, _run, rem, DurationOf(_phase), _completed);
        }
    }

    private static TimeSpan Max0(TimeSpan t) => t < TimeSpan.Zero ? TimeSpan.Zero : t;

    /// <summary>Start from idle (or resume when paused).</summary>
    public void Start()
    {
        if (_run == FocusRun.Running) return;
        if (_run == FocusRun.Paused) { Resume(); return; }
        _remaining = DurationOf(_phase);
        _endsAt = Clock() + _remaining;
        _run = FocusRun.Running;
    }

    public void Pause()
    {
        if (_run != FocusRun.Running) return;
        _remaining = Max0(_endsAt - Clock());
        _run = FocusRun.Paused;
    }

    public void Resume()
    {
        if (_run != FocusRun.Paused) return;
        _endsAt = Clock() + _remaining;
        _run = FocusRun.Running;
    }

    /// <summary>Back to a fresh, idle first work session.</summary>
    public void Reset()
    {
        _phase = FocusPhase.Work; _run = FocusRun.Idle; _completed = 0; _remaining = Work;
    }

    /// <summary>Call regularly. Returns true exactly once when the running phase ends; the engine then moves to the next phase.</summary>
    public bool Tick(out FocusPhase finished)
    {
        finished = _phase;
        if (_run != FocusRun.Running || _endsAt > Clock()) return false;
        finished = _phase;
        if (_phase == FocusPhase.Work)
        {
            _completed++;
            _phase = _completed % SessionsBeforeLong == 0 ? FocusPhase.LongBreak : FocusPhase.ShortBreak;
        }
        else _phase = FocusPhase.Work;
        _remaining = DurationOf(_phase);
        if (AutoStartNext) { _endsAt = Clock() + _remaining; _run = FocusRun.Running; }
        else _run = FocusRun.Idle;
        return true;
    }
}
