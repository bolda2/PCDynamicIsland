using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>A goal read from ESPN's play-by-play: who, when, for which side, and the score it leaves.</summary>
public sealed record WireGoal(string PlayId, GoalInfo Goal, int HomeScore, int AwayScore);

/// <summary>
/// The play-by-play is some seconds ahead of the scoreboard (measured on live Champions League matches: 8 to 24 s), so a goal is read from there
/// first. This is the pure part: which of the newly arrived plays are goals nobody has been told about, and the match as it stands with them.
/// </summary>
public static class GoalWire
{
    /// <summary>The goals among <paramref name="fresh"/> plays (oldest first) that lift the score above what is already announced
    /// (<paramref name="home"/>, <paramref name="away"/>); each one builds on the one before it.</summary>
    public static List<WireGoal> Find(IEnumerable<JsonElement> fresh, FootballMatch m, int home, int away)
    {
        var res = new List<WireGoal>();
        foreach (var p in fresh)
        {
            if (!Bool(p, "scoringPlay") || Bool(p, "shootout") || Bool(p, "valid", falseIsTrue: true) == false) continue;
            if (!Int(p, "homeScore", out int ph) || !Int(p, "awayScore", out int pa)) continue;
            if (ph + pa <= home + away || ph < home || pa < away) continue;           // an old goal, or one the scoreboard already told
            bool own = Bool(p, "ownGoal");
            bool forHome = ph > home;                                              // the side whose score went up (an own goal is filed under the defender's team, so the play's team can't say)
            string who = GoalMoves.NameOf(p);
            if (who.Length == 0 && Regex.Match(Str(p, "text"), @"\. ([^()]+?) \(") is { Success: true } nm) who = nm.Groups[1].Value.Trim();
            bool pen = Bool(p, "penaltyKick") || Str(Obj(p, "type"), "type").StartsWith("penalty", StringComparison.OrdinalIgnoreCase);
            string minute = Str(Obj(p, "clock"), "displayValue");
            res.Add(new WireGoal(Str(p, "id"), new GoalInfo(who, minute, forHome, own, pen, AthleteId(p)), ph, pa));
            home = ph; away = pa;
        }
        return res;
    }

    /// <summary>The match with the goal in: its score and its scorers (the clock and the status stay the scoreboard's).</summary>
    public static FootballMatch Apply(FootballMatch m, WireGoal g) =>
        m with { HomeScore = g.HomeScore, AwayScore = g.AwayScore, Goals = m.Goals.Append(g.Goal).ToList() };

    /// <summary>The score the newest of these plays carries (every play has the running score); null when none does.</summary>
    public static (int Home, int Away)? Latest(IReadOnlyList<JsonElement> plays)
    {
        for (int i = plays.Count - 1; i >= 0; i--)
            if (Int(plays[i], "homeScore", out int h) && Int(plays[i], "awayScore", out int a)) return (h, a);
        return null;
    }

    private static string AthleteId(JsonElement p)
    {
        if (p.TryGetProperty("participants", out var ps) && ps.ValueKind == JsonValueKind.Array && ps.GetArrayLength() > 0
            && ps[0].TryGetProperty("athlete", out var a) && a.ValueKind == JsonValueKind.Object)
        {
            if (Str(a, "id") is { Length: > 0 } id) return id;
            var m = Regex.Match(Str(a, "$ref"), @"/athletes/(\d+)");
            if (m.Success) return m.Groups[1].Value;
        }
        return "";
    }

    private static JsonElement Obj(JsonElement p, string name) => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : default;
    private static string Str(JsonElement p, string name) => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    /// <summary>True only when the property is true; with <paramref name="falseIsTrue"/> a missing property counts as true (for "valid").</summary>
    private static bool Bool(JsonElement p, string name, bool falseIsTrue = false) =>
        p.TryGetProperty(name, out var v) ? v.ValueKind == JsonValueKind.True : falseIsTrue;
    private static bool Int(JsonElement p, string name, out int value)
    {
        value = 0;
        if (!p.TryGetProperty(name, out var v)) return false;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out value)) return true;
        return v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }
}
