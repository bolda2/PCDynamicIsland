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
        string sub = o.Start.Date == now.Date || o.Start <= now ? $"{when} · {o.Start:HH:mm}–{o.End:HH:mm}" : when;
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

    /// <summary>The goal celebration card: who scored, the minute, the new score and the competition (animation styled by competition).</summary>
    public static IslandRequest Goal(FootballMatch m, GoalInfo g)
    {
        string who = g.Scorer.Length > 0 ? g.Scorer : (g.ForHome ? m.Home : m.Away);
        string tag = g.OwnGoal ? " (OG)" : g.Penalty ? " (pen)" : "";
        string min = g.Minute.Length > 0 ? " " + g.Minute : "";
        return new IslandRequest(IslandKind.Football, 3, $"goal:{m.Id}:{m.HomeScore}-{m.AwayScore}", 9,
            $"GOAL!  {who}{tag}{min}", $"{m.ScoreLine} · {Leagues.Find(m.LeagueId).Name}", Glyph: "⚽",
            Fx: MatchFx(m, FxKind.Goal, g.ForHome));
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
            _ => m.Status
        };
        return new IslandRequest(IslandKind.Football, 2, $"match:{m.Id}:{c.Kind}:{m.HomeScore}-{m.AwayScore}", 6,
            m.ScoreLine, $"{what} · {lg.Name}", Glyph: "⚽", Fx: MatchFx(m, FxKind.Football));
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
            lg.Name, sub, Glyph: "⚽", Body: body, Action1: "Table", OnAction1: showTable, Expandable: ordered.Count > 2,
            Fx: live > 0 ? MatchFx(first, FxKind.Football) with { LeagueArgb = lg.Argb } : new FxSpec(FxKind.Football, HomeArgb: lg.Argb, AwayArgb: lg.Argb, LeagueArgb: lg.Argb));
    }

    public static IslandRequest Table(League lg, IReadOnlyList<TableRow>? rows, Action next)
    {
        string body = rows == null ? "" : string.Join("\n", rows.Take(20).Select(r => $"{r.Rank,2}.  {r.Tag,-4}  {r.Played} pl   {r.Points} pts   {(r.GoalDiff > 0 ? "+" : "")}{r.GoalDiff}"));
        return new IslandRequest(IslandKind.Football, 2, "tbl:" + lg.Id + ":" + (rows?.Count ?? -1), 12, $"{lg.Name} table",
            rows == null ? "Loading the table…" : rows.Count == 0 ? "No table for this competition" : $"Leader: {rows[0].Team} · {rows[0].Points} pts",
            Glyph: "⚽", Body: body, Action1: "Next league", OnAction1: next, Expandable: rows is { Count: > 2 },
            Fx: new FxSpec(FxKind.Football, HomeArgb: lg.Argb, AwayArgb: lg.Argb, LeagueArgb: lg.Argb));
    }

    // ---------------------------------------------------------------- temperatures
    public static IslandRequest Thermal(ThermalReading? r)
    {
        if (r == null || (r.CpuTemp == null && r.GpuTemp == null))
            return new IslandRequest(IslandKind.Thermal, 2, "therm:none", 8, "Temperatures",
                "Argus Monitor > Settings > enable the Data API to show CPU / GPU temperatures", Glyph: "");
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
