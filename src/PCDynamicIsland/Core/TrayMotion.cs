using System;

namespace PCDynamicIsland.Core;

/// <summary>One thing for the tray to show, and how long to wait before looking again (0 = nothing more until something happens).</summary>
public readonly record struct TrayShot(TrayMood Mood, int Frame, int Levels, bool Dimmed, int WaitMs);

/// <summary>
/// Decides what the tray icon does at a given moment: a goal beats a notification, which beats the music, which beats the little spark
/// that runs round the rim now and then. No drawing and no clock of its own, so it can be tested.
/// </summary>
public sealed class TrayMotion
{
    public const int GoalMs = 4200, PingMs = 1900, ShimmerEveryMs = 6500, ShimmerStepMs = 75;

    private long _goalStart = -1, _pingStart = -1, _shimmerStart = -1, _nextShimmer;
    private double _level;

    /// <summary>Off = one still picture (the setting).</summary>
    public bool Animate { get; set; } = true;
    /// <summary>A game is running: everything stands still.</summary>
    public bool Game { get; set; }
    /// <summary>Effects are reduced (battery, idle, no GPU): only goals and notifications still move.</summary>
    public bool Calm { get; set; }

    public void Goal(long now) { _goalStart = now; _pingStart = -1; }
    public void Ping(long now) => _pingStart = now;

    /// <param name="bass">The music's bass 0..1, or -1 when nothing is measuring it.</param>
    public TrayShot At(long now, TrayState state, double bass)
    {
        if (!Animate || Game) { _goalStart = _pingStart = _shimmerStart = -1; return new TrayShot(TrayMood.Rest, 0, 0, false, 0); }

        if (_goalStart >= 0 && now - _goalStart < GoalMs)
            return new TrayShot(TrayMood.Goal, (int)((now - _goalStart) / 70 % TrayArt.Frames(TrayMood.Goal)), 0, false, 70);
        _goalStart = -1;

        if (_pingStart >= 0 && now - _pingStart < PingMs)
            return new TrayShot(TrayMood.Ping, (int)((now - _pingStart) / 160 % TrayArt.Frames(TrayMood.Ping)), 0, false, 160);
        _pingStart = -1;

        // a critical battery: the rim breathes slowly, nothing else competes with it
        if (state == TrayState.Critical) return new TrayShot(TrayMood.Rest, 0, 0, now / 700 % 2 == 1, 700);

        if (state == TrayState.Playing && !Calm) return new TrayShot(TrayMood.Music, 0, Bars(now, bass), false, 110);

        if (Calm || state == TrayState.Hidden) { _shimmerStart = -1; return new TrayShot(TrayMood.Rest, 0, 0, false, state == TrayState.Hidden ? 0 : 2000); }

        if (_shimmerStart >= 0)
        {
            int frame = (int)((now - _shimmerStart) / ShimmerStepMs);
            if (frame < TrayArt.Frames(TrayMood.Shimmer)) return new TrayShot(TrayMood.Shimmer, frame, 0, false, ShimmerStepMs);
            _shimmerStart = -1;
            _nextShimmer = now + ShimmerEveryMs;
        }
        if (now >= _nextShimmer) { _shimmerStart = now; return new TrayShot(TrayMood.Shimmer, 0, 0, false, ShimmerStepMs); }
        return new TrayShot(TrayMood.Rest, 0, 0, false, (int)Math.Clamp(_nextShimmer - now, ShimmerStepMs, ShimmerEveryMs));
    }

    /// <summary>Four bar heights: the bass drives them, each bar swaying at its own pace so they never move as one block.</summary>
    private int Bars(long now, double bass)
    {
        double target = bass >= 0 ? Math.Clamp(Math.Pow(bass, 0.8), 0, 1) : 0.55;
        _level += (target - _level) * (target > _level ? 0.7 : 0.35);   // jumps up quickly, falls softly
        double t = now / 1000.0;
        int Bar(double speed, double phase) => (int)Math.Round(Math.Clamp((0.35 + _level) * (0.55 + 0.45 * Math.Sin(t * speed + phase)) * 3.6, 0, 4));
        return TrayArt.Pack(Bar(9.1, 0), Bar(11.7, 2.1), Bar(7.9, 4.0), Bar(13.3, 1.2));
    }
}
