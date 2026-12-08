using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;

namespace PCDynamicIsland.Core;

/// <summary>Cards for the calendar, file shelf and quick timer. Pure builders (no WPF controls).</summary>
public static class MoreCards
{
    private static readonly Color Orange = Color.FromRgb(0xFF, 0x9F, 0x0A);

    public static IslandRequest Calendar(IReadOnlyList<CalOccurrence> next, DateTime now, bool configured, bool loaded, string error,
        Action? join, Action refresh, bool alert = false)
    {
        if (!configured)
            return new IslandRequest(IslandKind.Calendar, 2, "cal:off", 6, "Next meeting", "Paste your calendar's iCal link in Settings > Calendar", Glyph: "");
        if (error.Length > 0 && next.Count == 0)
            return new IslandRequest(IslandKind.Calendar, 2, "cal:err", 6, "Calendar", error, Glyph: "", Action1: "Retry", OnAction1: refresh);
        if (!loaded)
            return new IslandRequest(IslandKind.Calendar, 2, "cal:load", 4, "Calendar", "Loading your meetings…", Glyph: "");
        if (next.Count == 0)
            return new IslandRequest(IslandKind.Calendar, 2, "cal:none", 6, "No meetings coming up", "Your next 7 days are free", Glyph: "",
                Action1: "Refresh", OnAction1: refresh);

        var o = next[0];
        string when = IcsCalendar.Relative(o, now);
        string sub = o.Start.Date == now.Date || o.Start <= now ? $"{when} · {Formatters.Time(o.Start)}–{Formatters.Time(o.End)}" : when;
        if (o.Location.Length > 0 && !o.Location.StartsWith("http", StringComparison.OrdinalIgnoreCase)) sub += " · " + Formatters.Truncate(o.Location, 24);
        string body = string.Join("\n", next.Skip(1).Take(3).Select(x => $"{IcsCalendar.Relative(x, now)}   {x.Summary}"));
        bool ongoing = o.Start <= now && o.End > now;
        double prog = ongoing && o.End > o.Start ? (now - o.Start).TotalSeconds / (o.End - o.Start).TotalSeconds : -1;
        return new IslandRequest(IslandKind.Calendar, alert ? 3 : 2, "cal:" + o.Key + (alert ? ":alert" : ""), alert ? 15 : 8,
            Formatters.Truncate(o.Summary, 40), sub, Glyph: "", Body: body, Progress: prog,
            Action1: o.JoinUrl.Length > 0 && join != null ? "Join" : "", OnAction1: join,
            Tint: alert ? Orange : null, Expandable: next.Count > 2);
    }

    public static IslandRequest Shelf(IReadOnlyList<string> items, bool dropping, Action copy, Action clear)
    {
        if (dropping)
            return new IslandRequest(IslandKind.Shelf, 2, "shelf:drop", 6, "Drop to keep it here",
                items.Count == 0 ? "Files stay on the shelf until you drag them out" : $"{items.Count} on the shelf already", Glyph: "");
        if (items.Count == 0)
            return new IslandRequest(IslandKind.Shelf, 2, "shelf:empty", 5, "File shelf", "Drag files onto the island to park them here", Glyph: "");
        string title = items.Count == 1 ? Formatters.Truncate(Path.GetFileName(items[0].TrimEnd('\\')), 34) : $"{items.Count} items on the shelf";
        string body = string.Join("\n", items.AsEnumerable().Reverse().Take(6).Select(p => Path.GetFileName(p.TrimEnd('\\'))));
        return new IslandRequest(IslandKind.Shelf, 2, "shelf:" + items.Count + ":" + items[^1], 8, title,
            "Drag the icon out to drop anywhere", Glyph: "", Body: items.Count > 1 ? body : "",
            Action1: "Copy", OnAction1: copy, Action2: "Clear", OnAction2: clear);
    }

    public static IslandRequest Timer(QuickTimerState t, DateTime nowUtc, Action addMinute, Action stop, Action start5, Action start10)
    {
        if (!t.Running)
            return new IslandRequest(IslandKind.Timer, 2, "timer:idle", 6, "Quick timer", "Tray > Timer, or PCDynamicIsland.exe --timer 10m",
                Glyph: "", Action1: "5 min", OnAction1: start5, Action2: "10 min", OnAction2: start10);
        var rem = t.Remaining(nowUtc);
        return new IslandRequest(IslandKind.Timer, 2, "timer", 8, Formatters.Clock(rem), $"Timer · {Formatters.Clock(t.Total)}",
            Glyph: "", Progress: t.Fraction(nowUtc), Action1: "+1 min", OnAction1: addMinute, Action2: "Stop", OnAction2: stop,
            Tint: rem.TotalSeconds <= 10 ? Orange : null);
    }

    // ---------------------------------------------------------------- football
    private static FxSpec MatchFx(FootballMatch m, FxKind kind, bool homeFirst = true)
    {
        var lg = Leagues.Find(m.LeagueId);
        return homeFirst
            ? new FxSpec(kind, HomeArgb: m.HomeArgb, AwayArgb: m.AwayArgb, HomeTag: m.HomeTag, AwayTag: m.AwayTag, Live: m.Live, LeagueArgb: lg.Argb, Style: lg.GoalStyle)
            : new FxSpec(kind, HomeArgb: m.AwayArgb, AwayArgb: m.HomeArgb, HomeTag: m.AwayTag, AwayTag: m.HomeTag, Live: m.Live, LeagueArgb: lg.Argb, Style: lg.GoalStyle);
    }

    /// <summary>The goal celebration card: broadcast score bug whose scoring digit rolls, a GOAL banner in the competition colour,
    /// then the scorer (photo loaded by the island) and the minute. The background burst is styled by competition.</summary>
    public static IslandRequest Goal(FootballMatch m, GoalInfo g)
    {
        string who = g.Scorer.Length > 0 ? g.Scorer : (g.ForHome ? m.Home : m.Away);
        string tag = g.OwnGoal ? " (OG)" : g.Penalty ? " (pen)" : "";
        string min = g.Minute.Length > 0 ? " " + g.Minute : "";
        var lg = Leagues.Find(m.LeagueId);
        int ph = g.ForHome ? Math.Max(0, m.HomeScore - 1) : m.HomeScore, pa = g.ForHome ? m.AwayScore : Math.Max(0, m.AwayScore - 1);
        string detail = (g.Minute.Length > 0 ? g.Minute : m.Clock) + (g.Penalty ? " · Penalty" : g.OwnGoal ? " · Own goal" : "") + " · " + (g.ForHome ? m.Home : m.Away);
        return new IslandRequest(IslandKind.Football, 3, $"goal:{m.Id}:{m.HomeScore}-{m.AwayScore}", 10,
            $"GOAL!  {who}{tag}{min}", $"{m.ScoreLine} · {lg.Name}", Glyph: "⚽",
            Fx: MatchFx(m, FxKind.Goal, g.ForHome),
            Match: new MatchView(MatchViewKind.Goal, lg, m, new[] { m }, "GOAL", detail, g with { Scorer = who }, PrevHome: ph, PrevAway: pa));
    }

    public static IslandRequest MatchUpdate(MatchChange c)
    {
        var m = c.Match; var lg = Leagues.Find(m.LeagueId);
        string what = c.Kind switch
        {
            "kickoff" => "Kick-off",
            "halftime" => "Half-time",
            "fulltime" => "Full-time",
            "red" when c.Card != null => $"Red card · {c.Card.Player} {c.Card.Minute}".Trim(),
            "yellow" when c.Card != null => $"Yellow card · {c.Card.Player} {c.Card.Minute}".Trim(),
            "penmiss" when c.Card != null => $"Penalty missed · {c.Card.Player} {c.Card.Minute}".Trim(),
            "var" => "VAR · goal disallowed",
            _ => m.Status
        };
        string headline = c.Kind switch { "kickoff" => "KICK-OFF", "halftime" => "HALF-TIME", "fulltime" => "FULL-TIME", "red" => "RED CARD", "yellow" => "YELLOW CARD", "penmiss" => "PENALTY MISSED", "var" => "GOAL DISALLOWED", _ => m.Status.ToUpperInvariant() };
        string detail = c.Kind is "red" or "yellow" or "penmiss" && c.Card != null ? $"{c.Card.Player} {c.Card.Minute} · {(c.Card.ForHome ? m.Home : m.Away)}".Trim()
            : c.Kind == "var" && c.Goal != null ? $"{(c.Goal.Scorer.Length > 0 ? c.Goal.Scorer + "'s goal" : "The goal")} ruled out · {(c.Goal.ForHome ? m.Home : m.Away)}"
            : c.Kind == "fulltime" && m.HomePens >= 0 && m.AwayPens >= 0 ? $"{(m.HomePens > m.AwayPens ? m.Home : m.Away)} win {Math.Max(m.HomePens, m.AwayPens)}–{Math.Min(m.HomePens, m.AwayPens)} on penalties"
            : c.Kind is "halftime" or "fulltime" ? string.Join("   ", new[] { MatchViewLayout.Scorers(m, true), MatchViewLayout.Scorers(m, false) }.Where(x => x.Length > 0))
            : $"{m.Home} v {m.Away}";
        if (detail.Length == 0) detail = $"{m.Home} v {m.Away}";
        return new IslandRequest(IslandKind.Football, 2, $"match:{m.Id}:{c.Kind}:{m.HomeScore}-{m.AwayScore}", 7,
            m.ScoreLine, $"{what} · {lg.Name}", Glyph: "⚽", Fx: MatchFx(m, FxKind.Football),
            Match: new MatchView(MatchViewKind.Update, lg, m, new[] { m }, headline, detail, Tag: c.Kind,
                // VAR: the score bug winds the disallowed goal back
                Goal: c.Kind == "var" ? c.Goal : null,
                PrevHome: c.Kind == "var" && c.Goal?.ForHome == true ? m.HomeScore + 1 : -1,
                PrevAway: c.Kind == "var" && c.Goal?.ForHome == false ? m.AwayScore + 1 : -1));
    }

    /// <summary>Live stats of a match in play (opened from my team's card): the score bug and the stats right away.</summary>
    public static IslandRequest LiveStats(FootballMatch m, IReadOnlyList<MatchStat> stats, Action? shots = null)
    {
        var lg = Leagues.Find(m.LeagueId);
        return new IslandRequest(IslandKind.Football, 2, $"stats:{m.Id}:{m.HomeScore}-{m.AwayScore}:{DateTime.UtcNow.Ticks}", 14, m.ScoreLine, $"Live stats · {lg.Name}",
            Glyph: "⚽", Fx: MatchFx(m, FxKind.Football), Action1: shots != null ? "Shot map" : "", OnAction1: shots,
            Match: new MatchView(MatchViewKind.Update, lg, m, new[] { m }, "LIVE STATS", $"{m.Home} v {m.Away}", Tag: "stats", Stats: stats));
    }

    /// <summary>The goal card with the move drawn under it; it stays long enough to watch.</summary>
    public static IslandRequest WithMove(IslandRequest card, GoalMove move) =>
        card.Match is not { Kind: MatchViewKind.Goal } v ? card
            : card with { Seconds = Math.Max(card.Seconds, Core.GoalMoves.Seconds(move) + 8), Match = v with { Move = move, Assist = move.Assist } };

    /// <summary>The goal card with who set it up (when the drawing is switched off).</summary>
    public static IslandRequest WithAssist(IslandRequest card, string assist) =>
        card.Match is not { Kind: MatchViewKind.Goal } v ? card : card with { Match = v with { Assist = assist } };

    /// <summary>The play-by-play arrived after the goal card had gone: the goal comes back as a short replay, just the drawing (no second
    /// celebration, no sound).</summary>
    public static IslandRequest GoalReplay(IslandRequest card, GoalMove move)
    {
        var c = WithMove(card, move);
        if (c.Match is not { } v) return c;
        return c with { Key = "replay:" + card.Key, Priority = 2, Seconds = Core.GoalMoves.Seconds(move) + 7, Title = $"Goal replay · {move.Scorer}", Match = v with { Tag = "replay" } };
    }

    /// <summary>Derby day: the two sides face to face with the countdown and the last meetings.</summary>
    public static IslandRequest DerbyDay(FootballMatch m, string name, IReadOnlyList<Meeting> meetings)
    {
        var lg = Leagues.Find(m.LeagueId);
        return new IslandRequest(IslandKind.Football, 3, $"derby:{m.Id}", 18, $"{name} · {m.Home} v {m.Away}",
            $"Kick-off {Formatters.Time(m.StartUtc.ToLocalTime())} · {lg.Name}", Glyph: "⚽", Fx: MatchFx(m, FxKind.Football),
            Match: new MatchView(MatchViewKind.Derby, lg, m, new[] { m }, name.ToUpperInvariant(), "", Meetings: meetings));
    }

    /// <summary>Every shot of the match where it was taken, both sides.</summary>
    public static IslandRequest ShotMap(FootballMatch m, IReadOnlyList<ShotDot> shots)
    {
        var lg = Leagues.Find(m.LeagueId);
        return new IslandRequest(IslandKind.Football, 2, $"shots:{m.Id}:{shots.Count}", 20, m.ScoreLine, $"Shot map · {lg.Name}", Glyph: "⚽",
            Fx: MatchFx(m, FxKind.Football),
            Match: new MatchView(MatchViewKind.ShotMap, lg, m, new[] { m }, "SHOT MAP", $"{m.Home} v {m.Away}", Shots: shots));
    }

    /// <summary>
    /// The match centre of a live match (opened from the live score on the island): the score bug, a bar showing who is pushing over the
    /// last ten minutes, and the latest moments of the match (three; eight when expanded). Kept up to date while it is open.
    /// </summary>
    public static IslandRequest MatchCentre(FootballMatch m, IReadOnlyList<PlayEvent>? plays, Action? stats)
    {
        var lg = Leagues.Find(m.LeagueId);
        double? pressure = plays == null ? null : Core.MatchCentre.Pressure(plays, Core.MatchCentre.NowMinute(m, plays));
        int lines = plays?.Count(p => p.Kind != PlayKind.Whistle) ?? 0;
        return new IslandRequest(IslandKind.Football, 2, "centre:" + m.Id, 25, m.ScoreLine, $"{(m.Live ? "Live" : m.Status)} · {lg.Name}", Glyph: "⚽",
            Expandable: lines > 3, Fx: MatchFx(m, FxKind.Football),
            Action1: stats != null ? "Stats" : "", OnAction1: stats,
            Match: new MatchView(MatchViewKind.Live, lg, m, new[] { m }, "LIVE", $"{m.Home} v {m.Away}", Plays: plays, Pressure: pressure));
    }

    /// <summary>The penalty shootout, kick by kick: a dot per kick (scored / missed / still to take) and the shootout score.</summary>
    public static IslandRequest Shootout(FootballMatch m, IReadOnlyList<Kick> kicks)
    {
        var lg = Leagues.Find(m.LeagueId);
        int hp = Math.Max(0, m.HomePens), ap = Math.Max(0, m.AwayPens);
        string state = m.Finished ? (hp > ap ? $"{m.Home} win {hp}–{ap} on penalties" : $"{m.Away} win {ap}–{hp} on penalties") : $"Penalties · {m.HomeTag} {hp}–{ap} {m.AwayTag}";
        return new IslandRequest(IslandKind.Football, 3, "pens:" + m.Id, m.Finished ? 14 : 30, $"{m.Home} v {m.Away}", state, Glyph: "⚽",
            Fx: MatchFx(m, FxKind.Football),
            Match: new MatchView(MatchViewKind.Shootout, lg, m, new[] { m }, "PENALTIES", state, Kicks: kicks));
    }

    /// <summary>Full time: the player of the match on the card and a button for the highlights.</summary>
    public static IslandRequest WithSummary(IslandRequest card, StarPlayer? star, Action? highlights) =>
        card.Match is not { Tag: "fulltime" } v ? card : card with
        {
            Seconds = Math.Max(card.Seconds, 14),
            Action1 = highlights != null ? "Highlights" : card.Action1, OnAction1 = highlights ?? card.OnAction1,
            Match = v with { Star = star },
        };

    /// <summary>The full-time card with the match stats on its back (it turns over after the timeline) and a little longer on screen.</summary>
    public static IslandRequest WithStats(IslandRequest card, IReadOnlyList<MatchStat> stats) =>
        card.Match is { Tag: "fulltime" } v && stats.Count > 0 ? card with { Seconds = Math.Max(card.Seconds, 13), Match = v with { Stats = stats } } : card;

    /// <summary>Countdown before kick-off with the formations; "Line-ups" expands both starting XIs (when published).</summary>
    public static IslandRequest Prematch(FootballMatch m, TeamLineup? home, TeamLineup? away)
    {
        var lg = Leagues.Find(m.LeagueId);
        bool xi = home is { XI.Count: > 0 } || away is { XI.Count: > 0 };
        string detail = xi ? $"{(home?.Formation is { Length: > 0 } hf ? hf : "–")}  ·  {(away?.Formation is { Length: > 0 } af ? af : "–")}" : "Line-ups not out yet";
        return new IslandRequest(IslandKind.Football, 3, $"pre:{m.Id}:{(xi ? 1 : 0)}", 14,
            $"{m.Home} v {m.Away}", $"Kick-off {Formatters.Time(m.StartUtc.ToLocalTime())} · {lg.Name}", Glyph: "⚽", Expandable: xi,
            Fx: MatchFx(m, FxKind.Football),
            Match: new MatchView(MatchViewKind.Prematch, lg, m, new[] { m }, "KICK-OFF IN", detail, HomeXI: home, AwayXI: away));
    }

    /// <summary>A short football note (a guess saved, guessing closed).</summary>
    public static IslandRequest Info(string key, string title, string subtitle) =>
        new(IslandKind.Football, 2, key, 4, title, subtitle, Glyph: "⚽");

    /// <summary>This week's guesses: points, exact scores, right results, then the latest guesses with how each went.</summary>
    public static IslandRequest Predictions(PredictionWeek wk, IReadOnlyList<Prediction> all)
    {
        string title = wk.Settled == 0 && wk.Pending == 0 ? "No guesses this week" : $"{wk.Points} pts this week";
        string sub = wk.Settled == 0 && wk.Pending == 0 ? "Press Predict on a match card before kick-off"
            : $"{wk.Exact} exact · {wk.Right} right of {wk.Settled}" + (wk.Pending > 0 ? $" · {wk.Pending} still to play" : "");
        string body = string.Join("\n", all.Take(8).Select(p => p.Points is int pts
            ? $"{p.HomeTag} {p.FinalHome}–{p.FinalAway} {p.AwayTag}   guess {p.HomeGoals}–{p.AwayGoals}   {(pts > 0 ? "+" + pts : "0")}"
            : $"{p.HomeTag} v {p.AwayTag}   guess {p.HomeGoals}–{p.AwayGoals}   {Formatters.DayTime(p.StartUtc.ToLocalTime())}"));
        return new IslandRequest(IslandKind.Football, 2, "predictions", 12, title, sub, Glyph: "⚽", Body: body, Expandable: all.Count > 2);
    }

    /// <summary>The pre-match card with the score-guess button (and your guess and both teams' recent form on it).</summary>
    public static IslandRequest WithGuess(IslandRequest card, Prediction? guess, Action predict, IReadOnlyList<char>? homeForm = null, IReadOnlyList<char>? awayForm = null) =>
        card.Match is not { } v ? card : card with
        {
            Action1 = guess == null ? "Predict" : "Change guess", OnAction1 = predict,
            Match = v with { Guess = guess == null ? "" : PredictionStore.Line(guess), HomeForm = homeForm ?? v.HomeForm, AwayForm = awayForm ?? v.AwayForm }
        };

    /// <summary>Several matches kicking off together (no favourite team set): one card listing them with a countdown.</summary>
    public static IslandRequest PrematchGroup(IReadOnlyList<FootballMatch> ms)
    {
        var first = ms.OrderBy(x => x.StartUtc).First(); var lg = Leagues.Find(first.LeagueId);
        return new IslandRequest(IslandKind.Football, 2, $"pregroup:{string.Join(",", ms.Select(x => x.Id))}", 12,
            $"{ms.Count} matches kick off soon", lg.Name, Glyph: "⚽", Expandable: ms.Count > MatchViewLayout.BoardCollapsedRows,
            Fx: new FxSpec(FxKind.Football, HomeArgb: lg.Argb, AwayArgb: lg.Argb, LeagueArgb: lg.Argb),
            Match: new MatchView(MatchViewKind.Board, lg, first, ms.OrderBy(x => x.StartUtc).ToList(), "KICK-OFF IN", "", Tag: "pre"));
    }

    /// <summary>One league's matches today (or of the current matchday): live first, then upcoming, then finished.</summary>
    public static IslandRequest Scoreboard(League lg, IReadOnlyList<FootballMatch>? matches, bool loaded, string error, Action showTable, bool hasMore)
    {
        if (matches == null || matches.Count == 0)
            return new IslandRequest(IslandKind.Football, 2, "fb:" + lg.Id + ":empty", 8, lg.Name,
                !loaded ? "Loading scores…" : error.Length > 0 ? error : "No matches today", Glyph: "⚽",
                Action1: "Table", OnAction1: showTable, Fx: new FxSpec(FxKind.Football, HomeArgb: lg.Argb, AwayArgb: lg.Argb, LeagueArgb: lg.Argb));
        var ordered = matches.OrderBy(m => m.Live ? 0 : m.State == "pre" ? 1 : 2).ThenBy(m => m.StartUtc).ToList();
        int live = matches.Count(m => m.Live);
        string body = string.Join("\n", ordered.Select(m => $"{m.ScoreLine}   {(m.State == "pre" ? "" : m.Status)}".TrimEnd()));
        var first = ordered[0];
        string sub = live > 0 ? $"{live} live · {matches.Count} matches" : $"{matches.Count} matches";
        return new IslandRequest(IslandKind.Football, 2, $"fb:{lg.Id}:{string.Join(",", ordered.Select(m => m.HomeScore + "-" + m.AwayScore + m.Clock))}", 10,
            lg.Name, sub, Glyph: "⚽", Body: body, Action1: "Table", OnAction1: showTable, Expandable: ordered.Count > MatchViewLayout.BoardCollapsedRows,
            Fx: live > 0 ? MatchFx(first, FxKind.Football) with { LeagueArgb = lg.Argb } : new FxSpec(FxKind.Football, HomeArgb: lg.Argb, AwayArgb: lg.Argb, LeagueArgb: lg.Argb),
            Match: new MatchView(MatchViewKind.Board, lg, first, ordered, lg.Name, sub));
    }

    /// <summary>League table drawn like on TV: rank, crest, team, played, goal difference, points; Champions League places and the
    /// relegation zone marked. Collapsed shows the top five, "Expand" the whole table (up to 20).</summary>
    public static IslandRequest Table(League lg, IReadOnlyList<TableRow>? rows, Action next, int liveMatches = 0)
    {
        string body = rows == null ? "" : string.Join("\n", rows.Take(20).Select(r => $"{r.Rank,2}.  {r.Tag,-4}  {r.Played} pl   {r.Points} pts   {(r.GoalDiff > 0 ? "+" : "")}{r.GoalDiff}"));
        string sub = rows == null ? "Loading the table…" : rows.Count == 0 ? "No table for this competition"
            : liveMatches > 0 ? $"As it stands · {liveMatches} live · {rows[0].Team} top" : $"Leader: {rows[0].Team} · {rows[0].Points} pts";
        // while matches are live the table moves with every goal: it is redrawn in place (the key stays the same)
        var view = rows is { Count: > 0 } ? new MatchView(MatchViewKind.Table, lg, null, Array.Empty<FootballMatch>(), $"{lg.Name} table", sub,
            Table: rows.Take(MatchViewLayout.TableMaxRows).ToList(), Tag: liveMatches > 0 ? "live" : "") : null;
        return new IslandRequest(IslandKind.Football, 2, "tbl:" + lg.Id + ":" + (rows?.Count ?? -1), 12, liveMatches > 0 ? $"{lg.Name} · live table" : $"{lg.Name} table", sub,
            Glyph: "⚽", Body: body, Action1: "Next league", OnAction1: next, Expandable: rows is { Count: > MatchViewLayout.TableCollapsedRows },
            Fx: new FxSpec(FxKind.Football, HomeArgb: lg.Argb, AwayArgb: lg.Argb, LeagueArgb: lg.Argb), Match: view);
    }

    // ---------------------------------------------------------------- temperatures
    public static IslandRequest Thermal(ThermalReading? r)
    {
        if (r == null || (r.CpuTemp == null && r.GpuTemp == null))
            return new IslandRequest(IslandKind.Thermal, 2, "therm:none", 8, "Temperatures",
                "Argus Monitor > Settings > Logging > measurements to CSV (or the Data API)", Glyph: "");
        string T(double? v) => v is { } x ? $"{Math.Round(x)}°" : "–";
        string L(double? v) => v is { } x ? $"{Math.Round(x)}%" : "–";
        double hot = Math.Max(r.CpuTemp ?? 0, r.GpuTemp ?? 0);
        double load = Math.Max(r.CpuLoad ?? 0, r.GpuLoad ?? 0) / 100.0;
        return new IslandRequest(IslandKind.Thermal, 2, $"therm:{Math.Round(r.CpuTemp ?? 0)}:{Math.Round(r.GpuTemp ?? 0)}", 8,
            $"CPU {T(r.CpuTemp)}  ·  GPU {T(r.GpuTemp)}", $"Load {L(r.CpuLoad)} · {L(r.GpuLoad)}", Glyph: "",
            Progress: Math.Clamp(hot / 100.0, 0, 1), Tint: hot >= 85 ? Color.FromRgb(0xFF, 0x37, 0x5F) : hot >= 75 ? Orange : null,
            Fx: new FxSpec(FxKind.Thermal, r.CpuTemp ?? double.NaN, r.GpuTemp ?? double.NaN, load));
    }
}
