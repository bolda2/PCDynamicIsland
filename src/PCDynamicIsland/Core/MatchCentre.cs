using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>What happened, one line of the live commentary: the minute, what kind of moment, for which side, who, and a short line.</summary>
public sealed record PlayEvent(double Minute, string Clock, PlayKind Kind, bool Home, string Player, string Other, string Line);

public enum PlayKind { Goal, ShotOnTarget, ShotWide, ShotBlocked, Woodwork, Corner, Yellow, Red, Sub, Offside, PenaltyMissed, Var, Whistle, Other }

/// <summary>One kick of a penalty shootout, in order.</summary>
public sealed record Kick(bool Home, bool Scored, string Player);

/// <summary>The player who made the match: goals, assists and shots added up.</summary>
public sealed record StarPlayer(string Name, bool Home, string Line);

/// <summary>
/// The match centre: ESPN's live commentary turned into short lines ("Shot saved · Semenyo"), the pressure of the last ten minutes,
/// the player of the match from the same events and a highlights search. Pure logic.
/// </summary>
public static class MatchCentre
{
    /// <summary>The events worth a line, oldest first. Fouls, delays and empty lines are left out.</summary>
    public static List<PlayEvent> ParseCommentary(string summaryJson, FootballMatch m)
    {
        var res = new List<PlayEvent>();
        try
        {
            using var doc = JsonDocument.Parse(summaryJson);
            if (!doc.RootElement.TryGetProperty("commentary", out var com) || com.ValueKind != JsonValueKind.Array) return res;
            // the commentary uses the full club names ("Manchester City") where the scoreboard is short ("Man City"): take both sides'
            // names from the summary's own header
            var names = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            if (doc.RootElement.TryGetProperty("header", out var hd) && hd.TryGetProperty("competitions", out var comps) && comps.ValueKind == JsonValueKind.Array)
                foreach (var comp in comps.EnumerateArray())
                    if (comp.TryGetProperty("competitors", out var cs) && cs.ValueKind == JsonValueKind.Array)
                        foreach (var cp in cs.EnumerateArray())
                        {
                            bool isHome = cp.TryGetProperty("homeAway", out var ha) && ha.GetString() == "home";
                            if (!cp.TryGetProperty("team", out var tm0)) continue;
                            foreach (var key in new[] { "displayName", "name", "shortDisplayName", "location", "abbreviation" })
                                if (tm0.TryGetProperty(key, out var nm) && nm.GetString() is { Length: > 0 } s) names[Norm(s)] = isHome;
                        }
            foreach (var c in com.EnumerateArray())
            {
                if (!c.TryGetProperty("play", out var play) || play.ValueKind != JsonValueKind.Object) continue;
                if (Period(play) == 5) continue;           // the penalty shootout has its own card
                string type = play.TryGetProperty("type", out var t) && t.TryGetProperty("type", out var tt) ? tt.GetString() ?? "" : "";
                var kind = KindOf(type);
                if (kind == PlayKind.Other) continue;
                string clock = c.TryGetProperty("time", out var tm) && tm.TryGetProperty("displayValue", out var dv) ? dv.GetString() ?? "" : "";
                double minute = MatchViewLayout.MinuteOf(clock);
                string team = play.TryGetProperty("team", out var te) && te.TryGetProperty("displayName", out var tn) ? tn.GetString() ?? "" : "";
                var who = new List<string>();
                if (play.TryGetProperty("participants", out var ps) && ps.ValueKind == JsonValueKind.Array)
                    foreach (var p in ps.EnumerateArray())
                        if (p.TryGetProperty("athlete", out var a) && a.TryGetProperty("displayName", out var an) && an.GetString() is { Length: > 0 } n) who.Add(n);
                string text = c.TryGetProperty("text", out var tx) ? tx.GetString() ?? "" : "";
                bool home = team.Length > 0 && names.TryGetValue(Norm(team), out bool known) ? known : IsHome(team, text, m);
                string player = who.Count > 0 ? who[0] : "", other = who.Count > 1 ? who[1] : "";
                res.Add(new PlayEvent(minute < 0 ? 0 : minute, clock, kind, home, player, other, Line(kind, player, other, home ? m.HomeTag : m.AwayTag)));
            }
        }
        catch (JsonException) { }
        // the feed repeats a play as two lines ("X wins a free kick" / "Foul by Y"); one line per moment
        return res.Where((e, i) => i == 0 || !(e.Kind == res[i - 1].Kind && e.Clock == res[i - 1].Clock && e.Player == res[i - 1].Player)).ToList();
    }

    private static int Period(JsonElement play) =>
        play.TryGetProperty("period", out var p) ? p.ValueKind == JsonValueKind.Object && p.TryGetProperty("number", out var n) && n.TryGetInt32(out int pn) ? pn
            : p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out int pv) ? pv : 0 : 0;

    /// <summary>The penalty shootout kick by kick (the commentary's fifth period), in the order they were taken.</summary>
    public static List<Kick> ParseShootout(string summaryJson, FootballMatch m)
    {
        var res = new List<Kick>();
        try
        {
            using var doc = JsonDocument.Parse(summaryJson);
            if (!doc.RootElement.TryGetProperty("commentary", out var com) || com.ValueKind != JsonValueKind.Array) return res;
            var names = TeamNames(doc.RootElement);
            foreach (var c in com.EnumerateArray())
            {
                if (!c.TryGetProperty("play", out var play) || play.ValueKind != JsonValueKind.Object || Period(play) != 5) continue;
                string type = play.TryGetProperty("type", out var t) && t.TryGetProperty("type", out var tt) ? (tt.GetString() ?? "").ToLowerInvariant() : "";
                if (!type.StartsWith("penalty---", StringComparison.Ordinal)) continue;
                string team = play.TryGetProperty("team", out var te) && te.TryGetProperty("displayName", out var tn) ? tn.GetString() ?? "" : "";
                string text = c.TryGetProperty("text", out var tx) ? tx.GetString() ?? "" : "";
                string who = play.TryGetProperty("participants", out var ps) && ps.ValueKind == JsonValueKind.Array && ps.GetArrayLength() > 0
                    && ps[0].TryGetProperty("athlete", out var a) && a.TryGetProperty("displayName", out var an) ? an.GetString() ?? "" : "";
                bool home = team.Length > 0 && names.TryGetValue(Norm(team), out bool known) ? known : IsHome(team, text, m);
                res.Add(new Kick(home, type == "penalty---scored", who));
            }
        }
        catch (JsonException) { }
        return res;
    }

    /// <summary>Both sides' names as the summary's header has them (full, short, abbreviation) -> home?</summary>
    private static Dictionary<string, bool> TeamNames(JsonElement root)
    {
        var names = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("header", out var hd) && hd.TryGetProperty("competitions", out var comps) && comps.ValueKind == JsonValueKind.Array)
            foreach (var comp in comps.EnumerateArray())
                if (comp.TryGetProperty("competitors", out var cs) && cs.ValueKind == JsonValueKind.Array)
                    foreach (var cp in cs.EnumerateArray())
                    {
                        bool isHome = cp.TryGetProperty("homeAway", out var ha) && ha.GetString() == "home";
                        if (!cp.TryGetProperty("team", out var tm0)) continue;
                        foreach (var key in new[] { "displayName", "name", "shortDisplayName", "location", "abbreviation" })
                            if (tm0.TryGetProperty(key, out var nm) && nm.GetString() is { Length: > 0 } s) names[Norm(s)] = isHome;
                    }
        return names;
    }

    /// <summary>
    /// How a goal came about: the goal's own line (with the assist) and up to two moments just before it, from the same side or the
    /// other, within four minutes. Empty while the commentary hasn't got the goal yet.
    /// </summary>
    public static List<PlayEvent> BuildUp(IReadOnlyList<PlayEvent> plays, GoalInfo goal)
    {
        double gm = MatchViewLayout.MinuteOf(goal.Minute);
        int gi = -1;
        for (int i = plays.Count - 1; i >= 0; i--)
        {
            var p = plays[i];
            if (p.Kind != PlayKind.Goal) continue;
            if (gm >= 0 && Math.Abs(p.Minute - gm) > 2) continue;
            if (p.Home != goal.ForHome && !goal.OwnGoal) continue;
            gi = i; break;
        }
        if (gi < 0) return new List<PlayEvent>();
        var g = plays[gi];
        var before = plays.Take(gi).Where(p => p.Kind is not (PlayKind.Whistle or PlayKind.Sub) && p.Minute >= g.Minute - 4).TakeLast(2);
        return before.Append(g).ToList();
    }

    public static PlayKind KindOf(string type)
    {
        type = type.ToLowerInvariant();
        if (type.StartsWith("goal", StringComparison.Ordinal) || type is "penalty---scored" or "own-goal") return PlayKind.Goal;
        return type switch
        {
            "shot-on-target" or "shot-saved" => PlayKind.ShotOnTarget,
            "shot-off-target" or "shot-missed" => PlayKind.ShotWide,
            "shot-blocked" => PlayKind.ShotBlocked,
            "shot-hit-woodwork" or "hit-woodwork" or "shot-hit-post" => PlayKind.Woodwork,
            "corner-awarded" => PlayKind.Corner,
            "yellow-card" => PlayKind.Yellow,
            "red-card" or "second-yellow-card" => PlayKind.Red,
            "substitution" => PlayKind.Sub,
            "offside" => PlayKind.Offside,
            "penalty---missed" or "penalty---saved" => PlayKind.PenaltyMissed,
            "var" or "var-decision" or "var---goal-disallowed" => PlayKind.Var,
            "kickoff" or "halftime" or "end-regular-time" or "start-2nd-half" or "end-extra-time" => PlayKind.Whistle,
            _ => PlayKind.Other,
        };
    }

    private static string Norm(string s) => new string(s.ToLowerInvariant().Where(char.IsLetter).ToArray());

    /// <summary>Which side a line is about: the team's name in the play, else "(Team)" in the text.</summary>
    public static bool IsHome(string team, string text, FootballMatch m)
    {
        if (team.Length > 0)
        {
            string t = Norm(team), h = Norm(m.Home), a = Norm(m.Away);
            if (t == h) return true;
            if (t == a) return false;
            if (h.Length > 0 && (t.Contains(h) || h.Contains(t))) return true;
            if (a.Length > 0 && (t.Contains(a) || a.Contains(t))) return false;
        }
        int hi = text.IndexOf("(" + m.Home + ")", StringComparison.OrdinalIgnoreCase), ai = text.IndexOf("(" + m.Away + ")", StringComparison.OrdinalIgnoreCase);
        return ai < 0 || (hi >= 0 && hi < ai);
    }

    /// <summary>"Goal · Salah", "Shot saved · Semenyo", "Corner · LIV", "Sub · McConnell for Szoboszlai".</summary>
    public static string Line(PlayKind k, string player, string other, string tag)
    {
        string p = player.Length > 0 ? Lineup.ShortName(player) : tag, o = other.Length > 0 ? Lineup.ShortName(other) : "";
        return k switch
        {
            PlayKind.Goal => o.Length > 0 && player.Length > 0 ? $"Goal · {p} (assist {o})" : $"Goal · {p}",
            PlayKind.ShotOnTarget => $"Shot saved · {p}",
            PlayKind.ShotWide => $"Shot wide · {p}",
            PlayKind.ShotBlocked => $"Shot blocked · {p}",
            PlayKind.Woodwork => $"Off the woodwork · {p}",
            PlayKind.Corner => $"Corner · {tag}",
            PlayKind.Yellow => $"Yellow card · {p}",
            PlayKind.Red => $"Red card · {p}",
            PlayKind.Sub => o.Length > 0 ? $"Sub · {p} on for {o}" : $"Sub · {p}",
            PlayKind.Offside => $"Offside · {p}",
            PlayKind.PenaltyMissed => $"Penalty missed · {p}",
            PlayKind.Var => "VAR check",
            PlayKind.Whistle => "Whistle",
            _ => p,
        };
    }

    /// <summary>How much a moment says about who is on top.</summary>
    public static double Weight(PlayKind k) => k switch
    {
        PlayKind.Goal => 6, PlayKind.Woodwork => 3.5, PlayKind.ShotOnTarget => 3, PlayKind.ShotWide => 2, PlayKind.ShotBlocked => 2,
        PlayKind.PenaltyMissed => 3, PlayKind.Corner => 1.5, PlayKind.Offside => 0.6, _ => 0,
    };

    /// <summary>
    /// The home side's share (0..1) of the pressure over the last <paramref name="window"/> minutes before <paramref name="nowMinute"/>:
    /// shots, corners and goals weighted, the newest counting most. Null when nothing happened in front of either goal.
    /// </summary>
    public static double? Pressure(IReadOnlyList<PlayEvent> plays, double nowMinute, double window = 10)
    {
        double h = 0, a = 0;
        foreach (var e in plays)
        {
            double w = Weight(e.Kind), age = nowMinute - e.Minute;
            if (w <= 0 || age < 0 || age > window) continue;
            w *= 1 - age / window * 0.5;     // the last few minutes count twice as much as ten minutes ago
            if (e.Home) h += w; else a += w;
        }
        return h + a <= 0 ? null : h / (h + a);
    }

    /// <summary>"Liverpool on top" / "Even" for the pressure bar.</summary>
    public static string PressureLabel(double? share, FootballMatch m) => share switch
    {
        null => "Quiet spell",
        >= 0.62 => $"{m.HomeTag} pushing",
        <= 0.38 => $"{m.AwayTag} pushing",
        _ => "Even",
    };

    /// <summary>The newest <paramref name="n"/> lines, newest first (whistles left out).</summary>
    public static List<PlayEvent> Latest(IReadOnlyList<PlayEvent> plays, int n) =>
        plays.Where(p => p.Kind != PlayKind.Whistle).Reverse().Take(n).ToList();

    /// <summary>Player of the match from the events: a goal 4, an assist 2.5, a shot on target 1, other shots 0.4, a red card -3.
    /// Null when nobody did anything in front of goal.</summary>
    public static StarPlayer? Star(IReadOnlyList<PlayEvent> plays)
    {
        var score = new Dictionary<string, (double Pts, bool Home, int Goals, int Assists, int OnTarget, int Shots)>();
        void Add(string name, bool home, double pts, int g = 0, int a = 0, int ot = 0, int sh = 0)
        {
            if (name.Length == 0) return;
            score.TryGetValue(name, out var s);
            score[name] = (s.Pts + pts, home, s.Goals + g, s.Assists + a, s.OnTarget + ot, s.Shots + sh);
        }
        foreach (var e in plays)
            switch (e.Kind)
            {
                case PlayKind.Goal: Add(e.Player, e.Home, 4, g: 1, sh: 1); Add(e.Other, e.Home, 2.5, a: 1); break;
                case PlayKind.ShotOnTarget: Add(e.Player, e.Home, 1, ot: 1, sh: 1); Add(e.Other, e.Home, 0.3); break;
                case PlayKind.Woodwork: Add(e.Player, e.Home, 0.8, sh: 1); break;
                case PlayKind.ShotWide: case PlayKind.ShotBlocked: Add(e.Player, e.Home, 0.4, sh: 1); break;
                case PlayKind.Red: Add(e.Player, e.Home, -3); break;
            }
        var best = score.Where(x => x.Value.Pts >= 1.5).OrderByDescending(x => x.Value.Pts).ThenByDescending(x => x.Value.Goals).FirstOrDefault();
        if (best.Key == null) return null;
        var v = best.Value;
        var parts = new List<string>();
        if (v.Goals > 0) parts.Add(v.Goals == 1 ? "1 goal" : $"{v.Goals} goals");
        if (v.Assists > 0) parts.Add(v.Assists == 1 ? "1 assist" : $"{v.Assists} assists");
        if (v.Goals == 0 && v.OnTarget > 0) parts.Add(v.OnTarget == 1 ? "1 shot on target" : $"{v.OnTarget} shots on target");
        if (parts.Count < 2 && v.Shots > v.Goals && v.Goals > 0) parts.Add($"{v.Shots} shots");
        return new StarPlayer(best.Key, v.Home, string.Join(" · ", parts));
    }

    /// <summary>A YouTube search for the match's highlights (they appear there an hour or two after full time).</summary>
    public static string HighlightsUrl(FootballMatch m) =>
        "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString($"{m.Home} vs {m.Away} highlights {m.StartUtc.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture)}");

    /// <summary>The minute to measure the pressure from: the match clock, or the newest event when the clock can't be read.</summary>
    public static double NowMinute(FootballMatch m, IReadOnlyList<PlayEvent> plays)
    {
        double c = MatchViewLayout.MinuteOf(m.Clock);
        if (c >= 0) return c;
        return plays.Count > 0 ? plays[^1].Minute : 0;
    }

    public static string MinuteText(PlayEvent e) => e.Clock.Length > 0 ? e.Clock : Math.Round(e.Minute).ToString(CultureInfo.InvariantCulture) + "'";
}
