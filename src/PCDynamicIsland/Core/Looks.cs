using System;
using System.Linq;

namespace PCDynamicIsland.Core;

public enum VizStyle { Bars, Wave, Dots, Pulse }
public enum BackdropStyle { Ambient, Aurora, Spotlight, Glass, Midnight }
public enum EntranceStyle { Spring, Zoom, Rise, Bloom, Elastic }

/// <summary>A complete visual personality of the island: visualizer shape, background of the expanded player, how panels arrive,
/// whether a light sweep runs around the edge on expansion, and how round the expanded corners are.</summary>
public sealed record IslandLook(string Name, VizStyle Viz, BackdropStyle Backdrop, EntranceStyle Entrance, bool Shimmer, double ExpandedCorner);

public enum LookRotationMode { EveryTrack, Hourly, Daily, Fixed }

/// <summary>
/// The island changes its look over time so it never feels the same (every song, every hour or every day), or stays on one look.
/// Time-based choices are deterministic (the same hour/day always gives the same look, and consecutive periods never repeat). Pure logic.
/// </summary>
public static class Looks
{
    public static readonly IslandLook[] All =
    {
        new("Aurora",     VizStyle.Bars,  BackdropStyle.Aurora,    EntranceStyle.Spring,  true,  30),
        new("Vinyl",      VizStyle.Pulse, BackdropStyle.Ambient,   EntranceStyle.Zoom,    false, 26),
        new("Neon wave",  VizStyle.Wave,  BackdropStyle.Midnight,  EntranceStyle.Rise,    true,  22),
        new("Glass",      VizStyle.Dots,  BackdropStyle.Glass,     EntranceStyle.Bloom,   true,  30),
        new("Spotlight",  VizStyle.Bars,  BackdropStyle.Spotlight, EntranceStyle.Elastic, false, 28),
        new("Lagoon",     VizStyle.Wave,  BackdropStyle.Ambient,   EntranceStyle.Spring,  false, 30),
        new("Pulse",      VizStyle.Pulse, BackdropStyle.Aurora,    EntranceStyle.Rise,    true,  24),
        new("Constellation", VizStyle.Dots, BackdropStyle.Midnight, EntranceStyle.Zoom,   true,  20),
        new("Sunrise",    VizStyle.Wave,  BackdropStyle.Spotlight, EntranceStyle.Bloom,   false, 30),
        new("Studio",     VizStyle.Bars,  BackdropStyle.Glass,     EntranceStyle.Rise,    false, 18),
    };

    public static string[] Names => All.Select(l => l.Name).ToArray();

    /// <summary>Look index for a period (song number, hour or day): every look appears once per cycle in a shuffled order,
    /// and two consecutive periods never get the same look (also across cycle boundaries).</summary>
    public static int ForPeriod(long period) => Shuffled(period, All.Length);

    /// <summary>Item index in 0..n-1 for a period: each item once per cycle in a shuffled order, never the same item twice in a row
    /// (also across cycle boundaries). <paramref name="salt"/> gives an independent sequence for another rotation.</summary>
    public static int Shuffled(long period, int n, long salt = 0)
    {
        if (n <= 1) return 0;
        long block = Math.DivRem(period, n, out long r0);
        if (r0 < 0) { r0 += n; block--; }
        int r = (int)r0;
        var perm = Perm(block, n, salt);
        if (r <= 1 && perm[0] == Perm(block - 1, n, salt)[n - 1]) (perm[0], perm[1]) = (perm[1], perm[0]);
        return perm[r];
    }

    private static int[] Perm(long block, int n, long salt)
    {
        var a = Enumerable.Range(0, n).ToArray();
        for (int i = n - 1; i > 0; i--)
        {
            int j = (int)(Mix(block * 31 + i + salt * 7919) % (ulong)(i + 1));
            (a[i], a[j]) = (a[j], a[i]);
        }
        return a;
    }

    private static ulong Mix(long p)
    {
        unchecked
        {
            ulong x = (ulong)p * 0x9E3779B97F4A7C15UL;
            x ^= x >> 29; x *= 0xBF58476D1CE4E5B9UL; x ^= x >> 32;
            return x;
        }
    }

    public static long HourPeriod(DateTime local) => (long)(local - DateTime.UnixEpoch).TotalHours;
    public static long DayPeriod(DateTime local) => (long)(local.Date - DateTime.UnixEpoch).TotalDays;

    /// <summary>The look to use now. <paramref name="trackCounter"/> increases on every new song (EveryTrack mode).</summary>
    public static int Current(LookRotationMode mode, int fixedIndex, DateTime local, int trackCounter) => mode switch
    {
        LookRotationMode.Fixed => Math.Clamp(fixedIndex, 0, All.Length - 1),
        LookRotationMode.Hourly => ForPeriod(HourPeriod(local)),
        LookRotationMode.Daily => ForPeriod(DayPeriod(local)),
        _ => ForPeriod(trackCounter),
    };
}
