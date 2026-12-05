using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>
/// The live score in the middle of the resting island: your team's match if it's live, plus every other live match of the same league,
/// taking turns every <see cref="SlotSeconds"/> (yours gets two turns). The minute keeps ticking between polls of the scores feed.
/// Pure logic.
/// </summary>
public static class LiveTicker
{
    public const double SlotSeconds = 6;

    /// <summary>The live matches to rotate: every live match of the selected leagues (a LaLiga match plays its turn even while the
    /// Premier League is on), in the leagues' order, my team's match first.</summary>
    public static List<FootballMatch> Lineup(IReadOnlyList<FootballMatch> all, IReadOnlyList<string> leagueOrder, string myTeams)
    {
        var live = all.Where(m => m.Live).ToList();
        if (live.Count == 0) return live;
        int Rank(FootballMatch m) { int i = leagueOrder.ToList().IndexOf(m.LeagueId); return i < 0 ? int.MaxValue : i; }
        var list = live.OrderBy(Rank).ThenBy(m => m.StartUtc).ThenBy(m => m.Id).ToList();
        var mine = list.FirstOrDefault(m => Football.IsFollowed(m, myTeams));
        if (mine != null) { list.Remove(mine); list.Insert(0, mine); }
        return list;
    }

    /// <summary>Which match is on now. With a followed match first in the lineup it gets two slots per round.</summary>
    public static int Index(int count, bool firstIsMine, DateTime nowUtc)
    {
        if (count <= 1) return 0;
        int slots = count + (firstIsMine ? 1 : 0);
        int slot = (int)(Math.Floor(nowUtc.Ticks / (double)TimeSpan.TicksPerSecond / SlotSeconds) % slots);
        return firstIsMine ? Math.Max(0, slot - 1) : slot;
    }

    /// <summary>The match clock now: "67'" polled 2 minutes ago reads "69'", but never runs past 45' / 90' on its own (stoppage time
    /// comes from the feed). "HT", "45'+2'" and unknown clocks are shown as they are.</summary>
    public static string Clock(FootballMatch m, TimeSpan sincePoll)
    {
        if (m.HalfTime) return "HT";
        string c = m.Clock.Trim();
        if (c.Contains('+') || sincePoll < TimeSpan.Zero) return c;
        double min = MatchViewLayout.MinuteOf(c);
        if (min < 0) return c;
        double cap = min < 45 ? 45 : min < 90 ? 90 : min < 105 ? 105 : 120;
        int now = (int)Math.Min(cap, min + Math.Floor(sincePoll.TotalMinutes));
        return now.ToString(CultureInfo.InvariantCulture) + "'";
    }

    /// <summary>"LIV 2-1 EVE 67'".</summary>
    public static string Text(FootballMatch m, TimeSpan sincePoll) => $"{m.HomeTag} {m.HomeScore}-{m.AwayScore} {m.AwayTag} {Clock(m, sincePoll)}";
}
