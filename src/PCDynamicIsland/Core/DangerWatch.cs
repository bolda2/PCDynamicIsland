using System;
using System.Collections.Generic;
using System.Text.Json;

namespace PCDynamicIsland.Core;

public enum DangerKind { Corner, FreeKick, Penalty }

/// <summary>A dangerous moment about to happen: a corner, a free kick within range or a penalty, for which side, and how far out
/// (metres; free kicks only).</summary>
public sealed record Danger(string PlayId, DangerKind Kind, bool ForHome, string Minute, double Metres);

/// <summary>
/// Reads ESPN's play-by-play for the moments before something may happen. A corner is filed under the side that takes it; a foul (and the
/// penalty it gives) under the side that committed it, with the place in that side's own frame. Pure.
/// </summary>
public static class DangerWatch
{
    /// <summary>The new dangerous moments (not in <paramref name="seen"/>, which gains every play looked at).</summary>
    public static List<Danger> Find(IReadOnlyList<JsonElement> plays, FootballMatch m, ISet<string> seen)
    {
        var res = new List<Danger>();
        foreach (var p in plays)
        {
            string id = Str(p, "id");
            if (id.Length == 0 || !seen.Add(id)) continue;
            string type = p.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.Object ? Str(t, "type").ToLowerInvariant() : "";
            if (type is not ("corner-awarded" or "foul")) continue;
            string team = GoalMoves.TeamId(p);
            if (team != m.HomeId && team != m.AwayId) continue;
            string minute = p.TryGetProperty("clock", out var c) && c.ValueKind == JsonValueKind.Object ? Str(c, "displayValue") : "";
            if (type == "corner-awarded") { res.Add(new Danger(id, DangerKind.Corner, team == m.HomeId, minute, 0)); continue; }
            // a foul: the other side gets the ball
            bool forHome = team != m.HomeId;
            if (Str(p, "text").StartsWith("Penalty", StringComparison.OrdinalIgnoreCase)) { res.Add(new Danger(id, DangerKind.Penalty, forHome, minute, 11)); continue; }
            if (Num(p, "fieldPositionX") is not { } x || Num(p, "fieldPositionY") is not { } y) continue;
            double ax = 100 - x, ay = 100 - y;                                   // where it is, seen by the side attacking
            double dx = (100 - ax) * 1.05, dz = (50 - ay) * 0.68, metres = Math.Sqrt(dx * dx + dz * dz);
            if (metres <= 30) res.Add(new Danger(id, DangerKind.FreeKick, forHome, minute, metres));
        }
        return res;
    }

    /// <summary>"Corner · Real Madrid", "Free kick 22 m · Barcelona", "PENALTY · Liverpool".</summary>
    public static string Title(Danger d, FootballMatch m)
    {
        string who = d.ForHome ? m.Home : m.Away;
        return d.Kind switch
        {
            DangerKind.Penalty => "PENALTY · " + who,
            DangerKind.Corner => "Corner · " + who,
            _ => $"Free kick {d.Metres:0} m out · {who}",
        };
    }

    private static string Str(JsonElement p, string name) => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static double? Num(JsonElement p, string name) =>
        p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : null;
}
