using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>The league table as it stands while matches are being played (pure, testable).</summary>
public static class Standings
{
    /// <summary>
    /// The table with every live match counted at its current score: points, goal difference and games played change, the table is
    /// re-sorted (points, then goal difference, then the official order), and each row says how many places it gained or lost and
    /// whether the team is playing now. Without live matches the table comes back unchanged. The feed's table only counts finished
    /// matches, so nothing is counted twice.
    /// </summary>
    public static List<TableRow> AsItStands(IReadOnlyList<TableRow> table, IEnumerable<FootballMatch> matches)
    {
        var live = matches.Where(m => m.Live && m.HomeId.Length > 0 && m.AwayId.Length > 0).ToList();
        if (live.Count == 0 || table.Count == 0) return table.ToList();
        var rows = table.ToDictionary(r => r.TeamId.Length > 0 ? r.TeamId : "#" + r.Rank, r => r);
        foreach (var m in live)
        {
            void Add(string id, int scored, int conceded)
            {
                if (!rows.TryGetValue(id, out var r)) return;
                int pts = scored > conceded ? 3 : scored == conceded ? 1 : 0;
                rows[id] = r with { Played = r.Played + 1, Points = r.Points + pts, GoalDiff = r.GoalDiff + scored - conceded, Live = true };
            }
            Add(m.HomeId, m.HomeScore, m.AwayScore);
            Add(m.AwayId, m.AwayScore, m.HomeScore);
        }
        var sorted = rows.Values.OrderByDescending(r => r.Points).ThenByDescending(r => r.GoalDiff).ThenBy(r => r.Rank).ToList();
        for (int i = 0; i < sorted.Count; i++) sorted[i] = sorted[i] with { Move = sorted[i].Rank - (i + 1), Rank = i + 1 };
        return sorted;
    }

    /// <summary>"1st", "2nd", "3rd", "4th", "11th", "21st".</summary>
    public static string Ordinal(int n)
    {
        int t = n % 100;
        string suf = t is >= 11 and <= 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return n.ToString(CultureInfo.InvariantCulture) + suf;
    }

    /// <summary>"now 1st ▲2" for a team in the table as it stands; empty when the team isn't in it.</summary>
    public static string PlaceLine(IReadOnlyList<TableRow> asItStands, string teamId)
    {
        var r = asItStands.FirstOrDefault(x => x.TeamId == teamId);
        if (r == null) return "";
        string move = r.Move > 0 ? $" ▲{r.Move}" : r.Move < 0 ? $" ▼{-r.Move}" : "";
        return $"now {Ordinal(r.Rank)}{move}";
    }
}

/// <summary>Where each player of a starting XI stands on the pitch (pure, testable).</summary>
public static class Lineup
{
    /// <summary>
    /// Places for a starting XI from its formation: depth 0 (goalkeeper) to 1 (the most advanced line), across 0 (one touchline) to 1
    /// (the other). Players come in the feed's order (goalkeeper, then back to front); a line is ordered by side from the position
    /// ("RB", "CD-R", "LW"...): right-sided players toward 0. Without a usable formation the outfield players are spread as 4-4-2.
    /// </summary>
    public static List<(LineupPlayer Player, double Depth, double Across)> Place(TeamLineup t)
    {
        var res = new List<(LineupPlayer, double, double)>();
        var xi = t.XI.Take(11).ToList();
        if (xi.Count == 0) return res;
        res.Add((xi[0], 0, 0.5));
        var lines = t.Formation.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(s => int.TryParse(s, out int n) ? n : 0).ToList();
        if (lines.Count == 0 || lines.Any(n => n <= 0) || lines.Sum() != xi.Count - 1) lines = Spread(xi.Count - 1);
        int at = 1;
        for (int li = 0; li < lines.Count; li++)
        {
            var group = xi.Skip(at).Take(lines[li]).ToList();
            at += lines[li];
            var ordered = group.Select((p, i) => (p, i)).OrderBy(x => Side(x.p.Pos)).ThenBy(x => x.i).Select(x => x.p).ToList();
            double depth = (li + 1.0) / lines.Count;
            for (int i = 0; i < ordered.Count; i++)
                res.Add((ordered[i], depth, ordered.Count == 1 ? 0.5 : 0.08 + 0.84 * i / (ordered.Count - 1)));
        }
        return res;
    }

    private static readonly string[] Particles = { "van", "von", "de", "der", "den", "da", "di", "dos", "das", "del", "della", "le", "la", "mac", "mc", "ten", "ter", "el", "al", "ben", "abu", "bin" };

    /// <summary>The name on the shirt: the surname with its particle ("van Dijk", "Mac Allister", "De Bruyne"); one-word names stay.</summary>
    public static string ShortName(string name)
    {
        var w = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (w.Length <= 1) return name.Trim();
        int i = w.Length - 1;
        while (i > 1 && Particles.Contains(w[i - 1].ToLowerInvariant())) i--;
        if (i == 1 && w.Length > 2 && Particles.Contains(w[0].ToLowerInvariant())) i = 0;
        return string.Join(' ', w[i..]);
    }

    private static List<int> Spread(int outfield) => outfield == 10 ? new List<int> { 4, 4, 2 } : new List<int> { outfield };

    /// <summary>-1 right side, 0 centre, 1 left side, from position codes like "RB", "CD-R", "LM", "CF-L".</summary>
    public static int Side(string pos)
    {
        pos = pos.ToUpperInvariant();
        string tail = pos.Contains('-') ? pos[(pos.LastIndexOf('-') + 1)..] : "";
        if (tail == "R" || (tail.Length == 0 && pos.Length > 1 && pos[0] == 'R')) return -1;
        if (tail == "L" || (tail.Length == 0 && pos.Length > 1 && pos[0] == 'L')) return 1;
        return 0;
    }
}
