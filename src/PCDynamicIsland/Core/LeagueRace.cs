using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>A team's running total during a season.</summary>
public sealed record RaceRow(string TeamId, int Points, int Played, int GoalDiff, int GoalsFor);

/// <summary>The table after one round.</summary>
public sealed record RaceFrame(int Matchday, DateTime Date, IReadOnlyList<RaceRow> Table);

/// <summary>
/// The season so far as a race (the table after every round, from the results) and the rounds still to come, for the "what if" table.
/// Pure.
/// </summary>
public static class LeagueRace
{
    /// <summary>The first day of the season running now (seasons start in the summer).</summary>
    public static DateTime SeasonStart(DateTime now) => new(now.Month >= 7 ? now.Year : now.Year - 1, 7, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>The calendar years the season so far touches (the feed answers one year at a time).</summary>
    public static IReadOnlyList<int> Years(DateTime now)
    {
        var s = SeasonStart(now);
        return now.Year == s.Year ? new[] { s.Year } : new[] { s.Year, s.Year + 1 };
    }

    /// <summary>Results grouped into rounds: a round ends when a team would play a second time.</summary>
    public static List<List<FootballMatch>> Rounds(IEnumerable<FootballMatch> games)
    {
        var rounds = new List<List<FootballMatch>>();
        var current = new List<FootballMatch>();
        var busy = new HashSet<string>();
        foreach (var g in games.OrderBy(g => g.StartUtc))
        {
            if (busy.Contains(g.HomeId) || busy.Contains(g.AwayId))
            {
                rounds.Add(current);
                current = new List<FootballMatch>();
                busy.Clear();
            }
            current.Add(g); busy.Add(g.HomeId); busy.Add(g.AwayId);
        }
        if (current.Count > 0) rounds.Add(current);
        // a stray postponed match played between rounds joins the round before it rather than making a round of its own
        for (int i = rounds.Count - 1; i > 0; i--)
            if (rounds[i].Count <= 2 && rounds.Count > 2 && rounds[i - 1].Count >= 6) { rounds[i - 1].AddRange(rounds[i]); rounds.RemoveAt(i); }
        return rounds;
    }

    /// <summary>The table after every round played, best first (points, goal difference, goals scored).</summary>
    public static List<RaceFrame> Frames(IEnumerable<FootballMatch> games)
    {
        var all = games.ToList();
        var played = all.Where(g => g.Finished && g.HomeId.Length > 0 && g.AwayId.Length > 0).ToList();
        var rows = all.SelectMany(g => new[] { g.HomeId, g.AwayId }).Where(id => id.Length > 0).Distinct().ToDictionary(id => id, id => new RaceRow(id, 0, 0, 0, 0));
        var frames = new List<RaceFrame> { new(0, played.Count > 0 ? played.Min(g => g.StartUtc) : DateTime.UtcNow, Sorted(rows.Values)) };
        int day = 1;
        foreach (var round in Rounds(played))
        {
            foreach (var g in round)
            {
                void Add(string id, int scored, int conceded)
                {
                    var r = rows[id];
                    rows[id] = new RaceRow(id, r.Points + (scored > conceded ? 3 : scored == conceded ? 1 : 0), r.Played + 1, r.GoalDiff + scored - conceded, r.GoalsFor + scored);
                }
                Add(g.HomeId, g.HomeScore, g.AwayScore);
                Add(g.AwayId, g.AwayScore, g.HomeScore);
            }
            frames.Add(new RaceFrame(day++, round.Max(g => g.StartUtc), Sorted(rows.Values)));
        }
        return frames;
    }

    private static List<RaceRow> Sorted(IEnumerable<RaceRow> rows) =>
        rows.OrderByDescending(r => r.Points).ThenByDescending(r => r.GoalDiff).ThenByDescending(r => r.GoalsFor).ThenBy(r => r.TeamId, StringComparer.Ordinal).ToList();

    /// <summary>The next rounds still to play (each team once per round).</summary>
    public static List<List<FootballMatch>> Upcoming(IEnumerable<FootballMatch> games, DateTime now, int rounds = 3) =>
        Rounds(games.Where(g => g.State == "pre" && g.StartUtc > now.AddHours(-3))).Take(rounds).ToList();

    /// <summary>The table if the picked results come true: 1 home win, 0 draw, 2 away win (a win counts as 1-0).</summary>
    public static List<TableRow> WhatIf(IReadOnlyList<TableRow> table, IEnumerable<(FootballMatch Game, int Pick)> picks) =>
        Standings.AsItStands(table, picks.Select(p => p.Game with
        {
            State = "in", HomeScore = p.Pick == 1 ? 1 : 0, AwayScore = p.Pick == 2 ? 1 : 0,
        }));
}
