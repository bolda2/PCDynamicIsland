using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>What goes on the match room's wall and how it is laid out. Pure.</summary>
public static class MatchRoomPlan
{
    public const int Most = 12;

    /// <summary>Live matches first (mine ahead of the rest, then in the order of my competitions); when there is room left, what is
    /// still to come today, then what finished today.</summary>
    public static List<FootballMatch> Pick(IEnumerable<FootballMatch> all, string myTeams, IReadOnlyList<string> leagues, DateTime nowLocal)
    {
        int Order(FootballMatch m) { int i = leagues.ToList().IndexOf(m.LeagueId); return i < 0 ? int.MaxValue : i; }
        var matches = all.GroupBy(m => m.Id).Select(g => g.First()).ToList();
        var live = matches.Where(m => m.Live)
            .OrderByDescending(m => Football.IsFollowed(m, myTeams)).ThenBy(Order).ThenBy(m => m.StartUtc).ToList();
        if (live.Count >= 6) return live.Take(Most).ToList();
        var soon = matches.Where(m => m.State == "pre" && m.StartUtc.ToLocalTime().Date == nowLocal.Date)
            .OrderByDescending(m => Football.IsFollowed(m, myTeams)).ThenBy(m => m.StartUtc).ThenBy(Order);
        var over = matches.Where(m => m.Finished && m.StartUtc.ToLocalTime().Date == nowLocal.Date)
            .OrderByDescending(m => Football.IsFollowed(m, myTeams)).ThenByDescending(m => m.StartUtc).ThenBy(Order);
        return live.Concat(soon).Concat(over).Take(6).ToList();
    }

    /// <summary>Columns and rows for that many tiles on a screen of that shape.</summary>
    public static (int Columns, int Rows) Grid(int count, bool wide)
    {
        (int c, int r) = count switch
        {
            <= 1 => (1, 1),
            2 => (1, 2),
            <= 4 => (2, 2),
            <= 6 => (3, 2),
            <= 9 => (3, 3),
            _ => (4, 3),
        };
        return wide ? (c, r) : (r, c);
    }
}
