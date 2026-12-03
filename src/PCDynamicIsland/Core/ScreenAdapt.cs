using System;

namespace PCDynamicIsland.Core;

/// <summary>How the island adapts to the screen: frame rate from the refresh rate, glow strength from brightness and the time of night,
/// and when to make way for what's under it. Pure logic.</summary>
public static class ScreenAdapt
{
    /// <summary>Frames per second: the screen's own rate up to 120 when allowed, never above 60 when saving power; 50 Hz screens get 50.</summary>
    public static int TargetFps(int refreshHz, bool matchScreen, bool saving)
    {
        int hz = refreshHz is >= 24 and <= 500 ? refreshHz : 60;
        if (!matchScreen || saving) return Math.Min(hz, 60);
        return Math.Min(hz, 120);
    }

    /// <summary>Glow strength 0.35..1: softer on a dim screen and at night so the island never glares.</summary>
    public static double GlowStrength(int? brightnessPercent, bool night)
    {
        double k = 1;
        if (brightnessPercent is { } b) k *= Math.Clamp(0.45 + b / 100.0 * 0.7, 0.45, 1);
        if (night) k *= 0.7;
        return Math.Clamp(k, 0.35, 1);
    }

    /// <summary>Warmer light at night (less blue), like a night-light.</summary>
    public static (byte R, byte G, byte B) Warm(byte r, byte g, byte b, bool night) =>
        night ? ((byte)Math.Min(255, r + 18), g, (byte)(b * 0.72)) : (r, g, b);

    /// <summary>The resting island fades out of the way (and lets clicks through) while you drag or select across it, or hold Ctrl over it.</summary>
    public static bool MakeWay(bool cursorOver, bool leftButton, bool pressedOutside, bool ctrl) =>
        cursorOver && (ctrl || (leftButton && pressedOutside));
}

/// <summary>How each kind of activity moves: music flows, charging breathes calmly, notifications pop softly, downloads run as progress.</summary>
public enum MotionPersonality { Default, Fluid, Calm, Pop, Progress }

public static class Personality
{
    public static MotionPersonality For(IslandKind? widget, bool media, bool notice)
    {
        if (media) return MotionPersonality.Fluid;
        if (notice) return MotionPersonality.Pop;
        return widget switch
        {
            IslandKind.Battery => MotionPersonality.Calm,
            IslandKind.Shelf or IslandKind.Update => MotionPersonality.Progress,
            IslandKind.Notification or IslandKind.Clipboard => MotionPersonality.Pop,
            _ => MotionPersonality.Default,
        };
    }

    /// <summary>Spring for a personality; Default keeps the look's own spring.</summary>
    public static (double Response, double Damping)? Spring(MotionPersonality p, bool grow) => p switch
    {
        MotionPersonality.Fluid => grow ? (0.52, 0.74) : (0.44, 0.9),
        MotionPersonality.Calm => (0.62, 0.96),
        MotionPersonality.Pop => grow ? (0.34, 0.6) : (0.3, 0.88),
        MotionPersonality.Progress => grow ? (0.42, 0.84) : (0.36, 0.9),
        _ => null,
    };
}

/// <summary>Smart Glow: the kinds of light the island can make.</summary>
public enum GlowKind { Flash, Breathe, Sweep, Tint }

public static class SmartGlow
{
    /// <summary>Soft inner light per activity (0 = none): violet-red for games, blue for deep work, amber for films, green for calls.</summary>
    public static uint ActivityArgb(ActivityMode m) => m switch
    {
        ActivityMode.Gaming => 0xFFBF5AF2,
        ActivityMode.Work => 0xFF0A84FF,
        ActivityMode.Watching => 0xFFFF9F0A,
        ActivityMode.Meeting => 0xFF30D158,
        _ => 0,
    };
}
