using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>Which matches are big ones, even when your team isn't playing: the classic derbies, Egypt, two giants meeting, or two of
/// the top four of a league. Pure.</summary>
public static class BigMatches
{
    // club -> names it goes by in the feed (whole words, lower case)
    private static readonly Dictionary<string, string[]> Clubs = new()
    {
        ["RMA"] = new[] { "real madrid" }, ["BAR"] = new[] { "barcelona" }, ["ATM"] = new[] { "atletico madrid", "atlético madrid" },
        ["MUN"] = new[] { "man united", "manchester united", "man utd" }, ["MCI"] = new[] { "man city", "manchester city" },
        ["LIV"] = new[] { "liverpool" }, ["EVE"] = new[] { "everton" }, ["ARS"] = new[] { "arsenal" }, ["TOT"] = new[] { "tottenham", "tottenham hotspur", "spurs" },
        ["CHE"] = new[] { "chelsea" }, ["INT"] = new[] { "inter milan", "internazionale", "inter" }, ["MIL"] = new[] { "ac milan", "milan" },
        ["JUV"] = new[] { "juventus" }, ["ROM"] = new[] { "as roma", "roma" }, ["LAZ"] = new[] { "lazio" },
        ["BAY"] = new[] { "bayern munich", "bayern münchen", "bayern" }, ["BVB"] = new[] { "borussia dortmund", "dortmund" },
        ["PSG"] = new[] { "paris saint-germain", "paris sg", "psg" }, ["OM"] = new[] { "marseille", "olympique marseille" },
        ["AHLY"] = new[] { "al ahly" }, ["ZAM"] = new[] { "zamalek" },
        ["HIL"] = new[] { "al hilal" }, ["NAS"] = new[] { "al nassr", "al-nassr" }, ["ITT"] = new[] { "al ittihad", "al-ittihad" }, ["AHLI"] = new[] { "al ahli" },
        ["EGY"] = new[] { "egypt" },
    };

    private static readonly (string A, string B, string Label)[] Derbies =
    {
        ("RMA", "BAR", "El Clásico"), ("RMA", "ATM", "Madrid derby"), ("MUN", "MCI", "Manchester derby"), ("LIV", "EVE", "Merseyside derby"),
        ("LIV", "MUN", "North-West derby"), ("ARS", "TOT", "North London derby"), ("INT", "MIL", "Milan derby"), ("JUV", "INT", "Derby d'Italia"),
        ("ROM", "LAZ", "Rome derby"), ("BAY", "BVB", "Der Klassiker"), ("PSG", "OM", "Le Classique"), ("AHLY", "ZAM", "Cairo derby"),
        ("HIL", "NAS", "Riyadh derby"), ("ITT", "AHLI", "Jeddah derby"),
    };

    private static readonly HashSet<string> Giants = new() { "RMA", "BAR", "BAY", "MCI", "LIV", "ARS", "PSG", "INT", "JUV", "MIL", "CHE", "MUN", "ATM", "BVB" };

    /// <summary>The club key for a team name ("Man City" -> MCI), or "" for none of the known ones.</summary>
    public static string Club(string team)
    {
        string t = " " + string.Join(' ', team.ToLowerInvariant().Split(new[] { ' ', '.', '-' }, StringSplitOptions.RemoveEmptyEntries)) + " ";
        if (t.Contains(" miami ", StringComparison.Ordinal)) return "";      // Inter Miami isn't Inter
        // longer names first, so "inter milan" is Inter and not Milan, and "al ahli" isn't taken for "al ahly"
        foreach (var (key, names) in Clubs.SelectMany(c => c.Value.Select(n => (c.Key, n))).OrderByDescending(x => x.n.Length).GroupBy(x => x.n).Select(g => g.First()))
            if (t.Contains(" " + names.Replace('-', ' ') + " ", StringComparison.Ordinal)) return key;
        return "";
    }

    /// <summary>Why this match is a big one ("El Clásico", "Egypt", "Big clash", "Top-4 clash · 2nd v 3rd"), or null.</summary>
    public static string? Why(FootballMatch m, IReadOnlyList<TableRow>? table = null)
    {
        string h = Club(m.Home), a = Club(m.Away);
        foreach (var d in Derbies)
            if ((h == d.A && a == d.B) || (h == d.B && a == d.A)) return d.Label;
        if (h == "EGY" || a == "EGY") return "Egypt";
        if (Giants.Contains(h) && Giants.Contains(a)) return "Big clash";
        if (table is { Count: > 4 })
        {
            var rh = table.FirstOrDefault(r => r.TeamId.Length > 0 && r.TeamId == m.HomeId);
            var ra = table.FirstOrDefault(r => r.TeamId.Length > 0 && r.TeamId == m.AwayId);
            if (rh is { Rank: <= 4 } && ra is { Rank: <= 4 })
                return $"Top-4 clash · {Standings.Ordinal(Math.Min(rh.Rank, ra.Rank))} v {Standings.Ordinal(Math.Max(rh.Rank, ra.Rank))}";
        }
        return null;
    }

    /// <summary>One line of the evening card: "9:00 PM  Real Madrid v Barcelona · El Clásico".</summary>
    public static string Line(FootballMatch m, string why) => $"{Formatters.Time(m.StartUtc.ToLocalTime())}  {m.Home} v {m.Away} · {why}";
}
