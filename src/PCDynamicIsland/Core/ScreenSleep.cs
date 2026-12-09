using System;

namespace PCDynamicIsland.Core;

/// <summary>When a second screen may doze off: nothing used it for a while. Pure.</summary>
public sealed class ScreenSleeper
{
    private DateTime _lastUse;
    public bool Asleep { get; private set; }

    public ScreenSleeper(DateTime now) => _lastUse = now;

    /// <summary>One look at the screen. <paramref name="used"/>: the mouse is on it, you type into a window on it, or something on it moves.
    /// Returns true when it just fell asleep or woke.</summary>
    public bool Tick(DateTime now, bool used, TimeSpan after)
    {
        if (used) _lastUse = now;
        bool sleep = !used && now - _lastUse >= after;
        if (sleep == Asleep) return false;
        Asleep = sleep;
        return true;
    }

    /// <summary>Two tiny pictures of a screen (one brightness per cell) differ in more than a clock or a caret would: something plays on it.</summary>
    public static bool Moved(byte[]? before, byte[]? now, int tolerance = 12, double share = 0.006)
    {
        if (before == null || now == null || before.Length != now.Length || now.Length == 0) return false;
        int changed = 0;
        for (int i = 0; i < now.Length; i++)
            if (Math.Abs(now[i] - before[i]) > tolerance) changed++;
        return changed > now.Length * share;
    }

    /// <summary>Apps that may be showing a film even when the picture can't be read (protected video looks black).</summary>
    public static bool IsViewer(string process) => AppThemes.Normalize(process) is
        "brave" or "chrome" or "msedge" or "firefox" or "opera" or "vlc" or "netflix" or "primevideo" or "disneyplus" or "potplayermini64"
        or "potplayer" or "mpc-hc64" or "mpc-be64" or "kmplayer" or "wmplayer" or "video.ui" or "microsoft.media.player" or "iptvsmarterspro" or "obs64";
}
