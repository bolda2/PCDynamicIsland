using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PCDynamicIsland.Core;

public enum MoveKind { Pass, Cross, Carry, Shot, Goal }

/// <summary>One action of the move that led to a goal, in the scoring side's frame: x runs toward the goal it attacks (100 = goal line),
/// y across the pitch (0 = the attackers' right touchline, 100 = their left).</summary>
public sealed record MoveStep(MoveKind Kind, double X1, double Y1, double X2, double Y2, string Player);

public enum NetHeight { Low, Mid, High }

/// <summary>How the goal came about, as far as the feed says: from a dead ball (a penalty, a free kick, a corner, a throw-in, another set
/// piece), a break away, an own goal, or open play when it says nothing. The replay opens differently for each.</summary>
public enum GoalKind { Open, Penalty, FreeKick, Corner, ThrowIn, Counter, SetPiece, OwnGoal }

/// <summary>The move behind a goal: its actions oldest first (passes, crosses, runs, rebounds, then the goal), where the ball crossed the
/// line (<paramref name="GoalY"/>, between the posts at about 44.6 and 55.4) and how high; how many seconds of play it took
/// (<paramref name="Duration"/>, 0 when unknown) and whether the finish was a header. <paramref name="NetFrac"/> is the height the
/// ball crossed the line at as a share of the goal (0 ground, 1 under the bar; -1 when unknown) and <paramref name="Zone"/> the place in
/// the net as the commentary words it ("top right corner"). <paramref name="Kind"/> is how it came about (see <see cref="GoalMoves.KindOf(GoalMove)"/>).</summary>
public sealed record GoalMove(IReadOnlyList<MoveStep> Steps, double GoalY, NetHeight Height, int Passes, string Scorer, string Assist, bool Penalty, bool OwnGoal,
    double Duration = 0, bool Header = false, double NetFrac = -1, string Zone = "", GoalKind Kind = GoalKind.Open);

/// <summary>Where the keeper went for it, seen from behind the shooter (the screen's left is the shooter's left): <paramref name="Side"/> -1 left,
/// 0 stayed on his feet, +1 right; <paramref name="Reach"/> how high his hands went (0 ground … 1 the bar). ESPN's free feed does not record
/// the keeper's movement, so this is worked out from where the ball went: it is always an estimate.</summary>
public readonly record struct KeeperDive(int Side, double Reach);

/// <summary>A shot of the match for the shot map: whose, how it ended, from where (the shooter's own frame), when and who.</summary>
public enum ShotOutcome { Goal, Saved, Blocked, Missed, Woodwork }

public sealed record ShotDot(bool Home, ShotOutcome Outcome, double X, double Y, double Minute, string Player);

/// <summary>
/// Reads ESPN's play-by-play (every pass, cross and shot with its place on the pitch) back from a goal to where the move began, and the
/// match summary's commentary into every shot for the shot map. Pure logic.
/// </summary>
public static class GoalMoves
{
    public const double PostRight = 44.6, PostLeft = 55.4;          // the goal posts across the pitch (in the attackers' frame)
    /// <summary>The penalty spot where the replay's pitch draws it: 11 m from the goal line on a 105 m pitch (the feed's own 88.5 would put the
    /// ball a metre behind the marking).</summary>
    public const double PenaltySpotX = 89.52;
    private const int MaxSteps = 10;

    private static readonly string[] Stoppages =
    {
        "out", "foul", "offside", "offside-pass", "end-regular-time", "halftime", "kickoff", "start-2nd-half", "substitution",
        "start-delay", "end-delay", "yellow-card", "red-card", "drop-of-ball", "end-extra-time", "var"
    };

    /// <summary>The move behind <paramref name="goal"/>, or null while the play-by-play hasn't got the goal yet.</summary>
    public static GoalMove? Parse(IReadOnlyList<JsonElement> plays, FootballMatch m, GoalInfo goal)
    {
        string side = goal.ForHome ? m.HomeId : m.AwayId;
        double minute = MatchViewLayout.MinuteOf(goal.Minute);
        int gi = -1;
        for (int i = plays.Count - 1; i >= 0; i--)
        {
            var p = plays[i];
            if (!Bool(p, "scoringPlay") || Bool(p, "shootout")) continue;
            double at = MatchViewLayout.MinuteOf(Clock(p));
            if (minute >= 0 && at >= 0 && Math.Abs(at - minute) > 2) continue;
            bool own = Bool(p, "ownGoal");
            if (!own && side.Length > 0 && TeamId(p) != side) continue;
            gi = i; break;
        }
        if (gi < 0) return null;

        var g = plays[gi];
        bool ownGoal = Bool(g, "ownGoal") || goal.OwnGoal;
        string team = ownGoal ? side : TeamId(g);
        if (Num(g, "fieldPositionX") is not { } gx || Num(g, "fieldPositionY") is not { } gy0) return null;
        double goalY = Num(g, "goalPositionY") ?? Num(g, "fieldPosition2Y") ?? 50;
        double sx = gx, sy = gy0;
        // an own goal is recorded in the defender's frame: turn it round so it goes into the same goal as the rest of the move
        if (ownGoal && sx < 50) { sx = 100 - sx; sy = 100 - sy; goalY = 100 - goalY; }
        string text = Str(g, "text");
        string scorer = goal.Scorer.Length > 0 ? goal.Scorer : NameOf(g);
        var assist = Regex.Match(text, @"Assisted by ([^.]+?)(?: with | following |\.)");
        bool penalty = Bool(g, "penaltyKick") || TypeOf(g).StartsWith("penalty", StringComparison.Ordinal) || goal.Penalty;
        var height = HeightOf(text);
        bool header = TypeOf(g).Contains("header", StringComparison.Ordinal) || text.Contains("header", StringComparison.OrdinalIgnoreCase);
        double netFrac = NetFraction(height, Num(g, "goalPositionZ"));
        string zone = ZoneOf(text);

        var shot = new MoveStep(MoveKind.Goal, sx, sy, 100, Math.Clamp(goalY, PostRight, PostLeft), scorer);
        if (penalty)
            return new GoalMove(new[] { shot with { X1 = PenaltySpotX, Y1 = 50 } }, goalY, height, 0, scorer, "", true, ownGoal, 0, false, netFrac, zone, GoalKind.Penalty);

        var back = new List<MoveStep>();                              // newest first while walking back
        string origin = "";                                           // the dead ball the move began with, when the plays show it
        DateTimeOffset? last = Time(g), scored = last, began = last;
        for (int j = gi - 1; j >= 0 && j >= gi - 60 && back.Count < MaxSteps; j--)
        {
            var p = plays[j];
            string type = TypeOf(p);
            if (Stoppages.Contains(type)) break;
            if (type == "corner-awarded") { origin = "corner"; break; }       // whoever the feed credits with it, the move began with the corner
            bool same = TeamId(p) == team;
            if (!same)
            {
                // the other side had the ball: the move starts after that (a save, a header duel or a clearance doesn't end it)
                if (type is "pass" or "cross" or "goal-kick" or "throw-in" or "free-kick" or "claim" or "interception") break;
                continue;
            }
            var at = Time(p);
            bool line = type is "pass" or "cross" or "free-kick" or "throw-in" or "goal-kick" || type.StartsWith("shot-", StringComparison.Ordinal);
            if (line && last is { } l && at is { } t && (l - t).TotalSeconds > 25) break;    // a pause: a different phase of play
            if (line && Num(p, "fieldPositionX") is { } x1 && Num(p, "fieldPositionY") is { } y1 && Num(p, "fieldPosition2X") is { } x2 && Num(p, "fieldPosition2Y") is { } y2)
            {
                var kind = type == "cross" ? MoveKind.Cross : type.StartsWith("shot-", StringComparison.Ordinal) ? MoveKind.Shot : MoveKind.Pass;
                back.Add(new MoveStep(kind, x1, y1, x2, y2, NameOf(p)));
                if (at is { } tm) { last = tm; began = tm; }
            }
            // a set piece or winning the ball back is where the move began
            if (type is "free-kick" or "throw-in") origin = type;
            if (type is "corner-awarded" or "free-kick" or "throw-in" or "goal-kick" or "tackle" or "interception") break;
        }
        back.Reverse();

        var steps = new List<MoveStep>();
        foreach (var s in back.Append(shot))
        {
            // the ball moved between two actions without a pass: someone ran with it (or a rebound fell). A very long jump is a gap in the
            // data, not a run, and is left open
            if (steps.Count > 0 && Dist(steps[^1].X2, steps[^1].Y2, s.X1, s.Y1) is > 3 and < 28) steps.Add(new MoveStep(MoveKind.Carry, steps[^1].X2, steps[^1].Y2, s.X1, s.Y1, s.Player));
            steps.Add(s);
        }
        int passes = back.Count(s => s.Kind is MoveKind.Pass or MoveKind.Cross);
        double duration = scored is { } end && began is { } start && end > start ? Math.Round((end - start).TotalSeconds) : 0;
        return new GoalMove(steps, goalY, height, passes, scorer, assist.Success ? assist.Groups[1].Value.Trim() : "", false, ownGoal, duration, header, netFrac, zone,
            ReadKind(g, text, false, ownGoal, origin));
    }

    // ------------------------------------------------------------------ how it came about
    /// <summary>How a goal came about from its own play and the plays before it. ESPN files each goal with the situation it came from
    /// (<c>shotInfo.text</c>: Penalty, Free Kick, From Corner, Throw-in Set Piece, Set Piece, Fast Break, Regular Play, Own Goal); its words say
    /// the same ("following a corner", "from a free kick"). When the feed names no situation, the dead ball the move began with
    /// (<paramref name="origin"/>: corner, free-kick or throw-in) decides.</summary>
    public static GoalKind ReadKind(JsonElement g, string text, bool penalty, bool ownGoal, string origin = "")
    {
        if (ownGoal) return GoalKind.OwnGoal;
        if (penalty) return GoalKind.Penalty;
        string type = TypeOf(g), info = ShotInfo(g).ToLowerInvariant(), words = text.ToLowerInvariant();
        if (type.Contains("free-kick", StringComparison.Ordinal) || info == "free kick" || words.Contains("from a free kick", StringComparison.Ordinal)) return GoalKind.FreeKick;
        if (info == "from corner" || words.Contains("following a corner", StringComparison.Ordinal) || words.Contains("from a corner", StringComparison.Ordinal)) return GoalKind.Corner;
        if (info.StartsWith("throw-in", StringComparison.Ordinal) || words.Contains("following a throw-in", StringComparison.Ordinal)) return GoalKind.ThrowIn;
        if (info == "fast break" || words.Contains("following a fast break", StringComparison.Ordinal)) return GoalKind.Counter;
        if (info == "set piece" || words.Contains("set piece", StringComparison.Ordinal))
            return origin switch { "free-kick" => GoalKind.FreeKick, "throw-in" => GoalKind.ThrowIn, "corner" => GoalKind.Corner, _ => GoalKind.SetPiece };
        if (info.Length > 0) return GoalKind.Open;                                      // the feed says: regular play
        return origin switch { "free-kick" => GoalKind.FreeKick, "throw-in" => GoalKind.ThrowIn, "corner" => GoalKind.Corner, _ => GoalKind.Open };
    }

    /// <summary>The kind of a move: the one it was read with, or what its flags say (moves made by hand carry only the flags).</summary>
    public static GoalKind KindOf(GoalMove m) => m.Kind != GoalKind.Open ? m.Kind : m.Penalty ? GoalKind.Penalty : m.OwnGoal ? GoalKind.OwnGoal : GoalKind.Open;

    /// <summary>The short tag the replay carries for a kind ("" for open play).</summary>
    public static string KindLabel(GoalKind k) => k switch
    {
        GoalKind.Penalty => "PENALTY", GoalKind.FreeKick => "FREE KICK", GoalKind.Corner => "CORNER", GoalKind.ThrowIn => "THROW-IN",
        GoalKind.Counter => "COUNTER-ATTACK", GoalKind.SetPiece => "SET PIECE", GoalKind.OwnGoal => "OWN GOAL", _ => "",
    };

    private static string ShotInfo(JsonElement p) => p.TryGetProperty("shotInfo", out var si) && si.ValueKind == JsonValueKind.Object ? Str(si, "text") : "";

    // ------------------------------------------------------------------ the net and the keeper
    /// <summary>How far across the goal the ball went, seen from behind the shooter: 0 at the left post, 1 at the right.</summary>
    public static double Across(double goalY) => Math.Clamp((PostLeft - goalY) / (PostLeft - PostRight), 0, 1);

    /// <summary>How high the ball crossed the line as a share of the goal's height. The zone the commentary names (bottom / centre / top) sets
    /// the band and the feed's own height number (<paramref name="z"/>, 0 ground; its bottom and top zones meet at about 20) places the ball
    /// inside it, so the picture always agrees with the words.</summary>
    public static double NetFraction(NetHeight zone, double? z)
    {
        double v = z ?? double.NaN;
        return zone switch
        {
            NetHeight.High => double.IsNaN(v) ? 0.82 : 0.70 + 0.22 * Math.Clamp((v - 20) / 13, 0, 1),
            NetHeight.Low => double.IsNaN(v) ? 0.14 : 0.07 + 0.23 * Math.Clamp(v / 20, 0, 1),
            _ => double.IsNaN(v) ? 0.46 : 0.18 + 0.44 * Math.Clamp((v - 2) / 17, 0, 1),
        };
    }

    /// <summary>The height share of a move's finish: the feed's number when it had one, else the zone's middle.</summary>
    public static double NetFractionOf(GoalMove m) => m.NetFrac >= 0 ? Math.Clamp(m.NetFrac, 0, 1) : NetFraction(m.Height, null);

    /// <summary>The place in the net as the commentary words it ("the top right corner" -> "top right corner"); empty when it says nothing.</summary>
    public static string ZoneOf(string text)
    {
        foreach (Match m in Regex.Matches(text, @"\bto the ([a-z ]+?)(?=\.|,| Assisted| following| with|$)", RegexOptions.IgnoreCase))
        {
            string z = m.Groups[1].Value.Trim().ToLowerInvariant();
            if (z.Contains("corner") || z.Contains("goal") || z.Contains("left") || z.Contains("right") || z.Contains("centre") || z.Contains("center")
                || z.Contains("post") || z.Contains("bar")) return z;
        }
        return "";
    }

    /// <summary>"Top right corner", "Centre of the goal": the zone in the commentary's words, or worked out from where the ball crossed.</summary>
    public static string ZoneLabel(GoalMove m)
    {
        if (m.Zone.Length > 0) return char.ToUpperInvariant(m.Zone[0]) + m.Zone[1..];
        double across = Across(m.GoalY), frac = NetFractionOf(m);
        string side = across < 1.0 / 3 ? "left" : across > 2.0 / 3 ? "right" : "centre", level = frac > 0.66 ? "top" : frac < 0.34 ? "bottom" : "";
        if (side == "centre") return level.Length == 0 ? "Centre of the goal" : level == "top" ? "High centre of the goal" : "Bottom centre of the goal";
        return level.Length == 0 ? char.ToUpperInvariant(side[0]) + side[1..] + " side" : char.ToUpperInvariant(level[0]) + level[1..] + " " + side + " corner";
    }

    /// <summary>Where the keeper went: toward the side the ball went (he gets across, but not far enough); a ball down the middle finds
    /// him on his feet, and from the spot he picks a side. Stable for one goal, so every replay shows the same.</summary>
    public static KeeperDive Keeper(GoalMove m)
    {
        double across = Across(m.GoalY);
        int side = across < 1.0 / 3 ? -1 : across > 2.0 / 3 ? 1 : 0;                   // the goal in thirds, as the commentary divides it
        if (side == 0 && KindOf(m) == GoalKind.Penalty) side = (m.Scorer.Sum(c => (int)c) & 1) == 0 ? -1 : 1;
        return new KeeperDive(side, NetFractionOf(m));
    }

    /// <summary>How far the ball travelled in the move, in metres (a 105 × 68 pitch).</summary>
    public static double Meters(GoalMove m) => m.Steps.Sum(s => Math.Sqrt(Math.Pow((Math.Min(100, s.X2) - s.X1) * 1.05, 2) + Math.Pow((s.Y2 - s.Y1) * 0.68, 2)));

    /// <summary>Roughly how often a shot from there goes in (our own estimate from the distance and the angle on goal, lower for a header;
    /// a penalty about 3 in 4); null for an own goal.</summary>
    public static double? Chance(GoalMove m)
    {
        if (m.OwnGoal) return null;
        if (KindOf(m) == GoalKind.Penalty) return 0.76;
        var s = m.Steps[^1];
        double dx = Math.Max(0.5, (100 - s.X1) * 1.05), dz = (50 - s.Y1) * 0.68, d = Math.Sqrt(dx * dx + dz * dz);
        double angle = Math.Atan2(7.32 * dx, dx * dx + dz * dz - 3.66 * 3.66);
        if (angle < 0) angle += Math.PI;
        double logit = -2.29 + 2.50 * angle - 0.0765 * d - (m.Header ? 0.6 : 0);
        return Math.Clamp(1 / (1 + Math.Exp(-logit)), 0.01, 0.97);
    }

    /// <summary>Every shot and goal of the match from the summary's commentary, for the shot map (each in its shooter's own frame).</summary>
    public static List<ShotDot> ParseShots(string summaryJson, FootballMatch m)
    {
        var res = new List<ShotDot>();
        try
        {
            using var doc = JsonDocument.Parse(summaryJson);
            if (!doc.RootElement.TryGetProperty("commentary", out var com) || com.ValueKind != JsonValueKind.Array) return res;
            var seen = new HashSet<string>();
            foreach (var c in com.EnumerateArray())
            {
                if (!c.TryGetProperty("play", out var p) || p.ValueKind != JsonValueKind.Object || Period(p) == 5) continue;
                var kind = MatchCentre.KindOf(TypeOf(p));
                ShotOutcome? outcome = kind switch
                {
                    PlayKind.Goal => ShotOutcome.Goal, PlayKind.ShotOnTarget => ShotOutcome.Saved, PlayKind.ShotBlocked => ShotOutcome.Blocked,
                    PlayKind.ShotWide => ShotOutcome.Missed, PlayKind.Woodwork => ShotOutcome.Woodwork,
                    PlayKind.PenaltyMissed => ShotOutcome.Missed, _ => null,
                };
                if (outcome == null || Num(p, "fieldPositionX") is not { } x || Num(p, "fieldPositionY") is not { } y) continue;
                string id = Str(p, "id");
                if (id.Length > 0 && !seen.Add(id)) continue;                 // the commentary repeats a play over two lines
                string team = p.TryGetProperty("team", out var te) && te.TryGetProperty("displayName", out var tn) ? tn.GetString() ?? "" : "";
                string text = c.TryGetProperty("text", out var tx) ? tx.GetString() ?? "" : "";
                bool home = MatchCentre.IsHome(team, text, m);
                if (Bool(p, "ownGoal") || TypeOf(p) == "own-goal") { home = !home; if (x < 50) { x = 100 - x; y = 100 - y; } }
                string clock = c.TryGetProperty("time", out var t) && t.TryGetProperty("displayValue", out var dv) ? dv.GetString() ?? "" : "";
                string who = p.TryGetProperty("participants", out var ps) && ps.ValueKind == JsonValueKind.Array && ps.GetArrayLength() > 0
                    && ps[0].TryGetProperty("athlete", out var a) && a.TryGetProperty("displayName", out var an) ? an.GetString() ?? "" : "";
                res.Add(new ShotDot(home, outcome.Value, x, y, Math.Max(0, MatchViewLayout.MinuteOf(clock)), who));
            }
        }
        catch (JsonException) { }
        return res;
    }

    // ------------------------------------------------------------------ drawing it
    /// <summary>The whole replay: the move, the finish in slow motion, the view from behind the shooter, then the full picture.</summary>
    public static double Seconds(GoalMove m) => GoalStage.Seconds(m);

    /// <summary>The pass or cross by the named assister that set the goal up, as a step of the move; -1 when it can't be told.</summary>
    public static int AssistStep(GoalMove m)
    {
        if (m.Assist.Length == 0) return -1;
        string who = Lineup.ShortName(m.Assist);
        for (int i = m.Steps.Count - 2; i >= 0; i--)
            if (m.Steps[i].Kind is MoveKind.Pass or MoveKind.Cross && string.Equals(Lineup.ShortName(m.Steps[i].Player), who, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    /// <summary>"9 passes · assist Muniz", "From a corner · assist Charles", "Penalty".</summary>
    public static string Caption(GoalMove m)
    {
        var kind = KindOf(m);
        if (kind == GoalKind.Penalty) return "Penalty";
        var parts = new List<string>();
        var first = m.Steps.Count > 0 ? m.Steps[0] : null;
        bool cornerShape = first is { Kind: MoveKind.Cross } && first.X1 > 95 && (first.Y1 > 95 || first.Y1 < 5);
        if (kind == GoalKind.Corner || (kind == GoalKind.Open && cornerShape)) parts.Add("From a corner");
        else if (kind == GoalKind.FreeKick) parts.Add(m.Steps.Count == 1 && first != null ? $"Free kick · {Math.Round(Math.Sqrt(Math.Pow((100 - first.X1) * 1.05, 2) + Math.Pow((first.Y1 - 50) * 0.68, 2)))} m" : "From a free kick");
        else if (kind == GoalKind.ThrowIn) parts.Add("From a throw-in");
        else if (kind == GoalKind.SetPiece) parts.Add("From a set piece");
        else if (kind == GoalKind.Counter) parts.Add(m.Passes > 1 ? $"Counter-attack · {m.Passes} passes" : "Counter-attack");
        else if (m.Passes > 1) parts.Add($"{m.Passes} passes");
        if (m.OwnGoal) parts.Add("own goal");
        if (m.Assist.Length > 0) parts.Add("assist " + Lineup.ShortName(m.Assist));
        return string.Join(" · ", parts);
    }

    // ------------------------------------------------------------------ reading a play
    private static bool Bool(JsonElement p, string name) => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    private static string Str(JsonElement p, string name) => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static double? Num(JsonElement p, string name) =>
        p.TryGetProperty(name, out var v) ? v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d
            : v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : null : null;
    private static string TypeOf(JsonElement p) => p.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.Object ? Str(t, "type").ToLowerInvariant() : "";
    private static string Clock(JsonElement p) => p.TryGetProperty("clock", out var c) && c.ValueKind == JsonValueKind.Object ? Str(c, "displayValue") : "";
    private static DateTimeOffset? Time(JsonElement p) =>
        DateTimeOffset.TryParse(Str(p, "wallclock"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : null;
    private static int Period(JsonElement p) => p.TryGetProperty("period", out var per) && per.ValueKind == JsonValueKind.Object && per.TryGetProperty("number", out var n) && n.TryGetInt32(out int v) ? v : 0;

    /// <summary>The team's ESPN id from the play's team link (".../teams/370?...").</summary>
    public static string TeamId(JsonElement p)
    {
        if (!p.TryGetProperty("team", out var t) || t.ValueKind != JsonValueKind.Object) return "";
        if (Str(t, "id") is { Length: > 0 } id) return id;
        var m = Regex.Match(Str(t, "$ref"), @"/teams/(\d+)");
        return m.Success ? m.Groups[1].Value : "";
    }

    /// <summary>"Hugo Larsson Pass" -> "Hugo Larsson": the short text is the player's name and the action.</summary>
    public static string NameOf(JsonElement p)
    {
        string s = Str(p, "shortText").Trim();
        string action = p.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.Object ? Str(t, "text") : "";
        if (action.Length > 0 && s.EndsWith(action, StringComparison.OrdinalIgnoreCase)) s = s[..^action.Length].Trim();
        return s;
    }

    public static NetHeight HeightOf(string text)
    {
        string t = text.ToLowerInvariant();
        int into = t.IndexOf("to the ", StringComparison.Ordinal);
        if (into >= 0) t = t[into..];                                           // "...to the high centre of the goal", "...to the bottom right corner"
        if (t.Contains("high") || t.Contains("top") || t.Contains("under the bar") || t.Contains("roof")) return NetHeight.High;
        if (t.Contains("bottom") || t.Contains("low")) return NetHeight.Low;
        return NetHeight.Mid;
    }

    private static double Dist(double x1, double y1, double x2, double y2) => Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
}
