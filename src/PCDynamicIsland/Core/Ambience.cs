using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>Time-of-day light on the island: a soft glow along its top edge that drifts through the day.</summary>
public sealed record AmbienceTint(string Name, uint Argb);

public static class Ambience
{
    // (hour, colour) keyframes; the glow is interpolated between them so it changes imperceptibly, never in steps
    private static readonly (double H, uint C, string N)[] Keys =
    {
        (0, 0xFF2F5BFF, "Night"), (5, 0xFF5B5BFF, "Night"), (6.5, 0xFFFF9E6B, "Dawn"), (8.5, 0xFFFFC56B, "Morning"),
        (12, 0xFFFFE3A3, "Midday"), (16, 0xFFFFB347, "Afternoon"), (18, 0xFFFF7A3D, "Golden hour"), (19.5, 0xFFB45CFF, "Dusk"),
        (21.5, 0xFF6A5CFF, "Evening"), (24, 0xFF2F5BFF, "Night"),
    };

    public static AmbienceTint At(DateTime local)
    {
        double h = local.Hour + local.Minute / 60.0;
        for (int i = 1; i < Keys.Length; i++)
            if (h <= Keys[i].H)
            {
                var a = Keys[i - 1]; var b = Keys[i];
                double f = (h - a.H) / (b.H - a.H);
                return new AmbienceTint(f < 0.5 ? a.N : b.N, Lerp(a.C, b.C, f));
            }
        return new AmbienceTint("Night", Keys[0].C);
    }

    private static uint Lerp(uint a, uint b, double f)
    {
        byte L(int s) => (byte)Math.Round(((a >> s) & 0xFF) + ((((b >> s) & 0xFF) - (double)((a >> s) & 0xFF)) * Math.Clamp(f, 0, 1)));
        return 0xFF000000 | ((uint)L(16) << 16) | ((uint)L(8) << 8) | L(0);
    }
}

/// <summary>How the island opens for a kind of event: a sound-wave ripple for music, a heartbeat pulse for notifications,
/// a double burst in the competition colour for goals, a plain spring for everything else.</summary>
public enum OpenEffect { None, Ripple, Pulse, Burst }

public static class OpenEffects
{
    public static OpenEffect For(IslandRequest r) => r.Kind switch
    {
        IslandKind.Track => OpenEffect.Ripple,
        IslandKind.Notification or IslandKind.Device or IslandKind.Calendar or IslandKind.Timer => OpenEffect.Pulse,
        IslandKind.Football when r.Match is { Kind: MatchViewKind.Goal, Tag: not "replay" } => OpenEffect.Burst,
        IslandKind.Discord => OpenEffect.Ripple,
        _ => OpenEffect.None,
    };
}

/// <summary>A Live Activity shown beside the island when more than one thing is going on (like the phone's split island):
/// short text, optional ring progress (0..1, -1 none), colour, optional picture key (avatar / artwork) and what a click opens.</summary>
public sealed record LiveActivity(string Id, string Text, double Progress, uint Argb, string ImageKey = "", bool Pulse = false, IslandKind Opens = IslandKind.Track, string Glyph = "", ScoreBugData? Bug = null);

public static class LiveActivities
{
    /// <summary>The badge shows the first activity, the bubble the second (if any). Order = priority.</summary>
    public static (LiveActivity? Badge, LiveActivity? Bubble) Split(IEnumerable<LiveActivity?> byPriority)
    {
        var list = byPriority.Where(a => a != null).Select(a => a!).ToList();
        return (list.ElementAtOrDefault(0), list.ElementAtOrDefault(1));
    }
}
