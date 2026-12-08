using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>Goal = score bug + GOAL banner + scorer photo; Update = kick-off / half-time / full-time / red card;
/// Prematch = countdown before kick-off with formations and starting XIs; Board = one league's matches as mini score bugs.</summary>
public enum MatchViewKind { Goal, Update, Prematch, Board, Table, Live, Shootout, ShotMap, Derby }

public sealed record LineupPlayer(string Name, string Jersey, string Pos);
public sealed record TeamLineup(string Formation, IReadOnlyList<LineupPlayer> XI);

/// <summary>Everything the broadcast-style match card draws. <paramref name="PrevHome"/> / <paramref name="PrevAway"/> = score before
/// the goal (the scoring side's digit rolls from it); -1 = no roll.</summary>
public sealed record MatchView(MatchViewKind Kind, League League, FootballMatch? Match, IReadOnlyList<FootballMatch> Rows,
    string Headline, string Detail, GoalInfo? Goal = null, TeamLineup? HomeXI = null, TeamLineup? AwayXI = null,
    int PrevHome = -1, int PrevAway = -1, string Tag = "", IReadOnlyList<TableRow>? Table = null, IReadOnlyList<MatchStat>? Stats = null,
    string Guess = "", IReadOnlyList<char>? HomeForm = null, IReadOnlyList<char>? AwayForm = null,
    IReadOnlyList<PlayEvent>? Plays = null, double? Pressure = null, StarPlayer? Star = null, IReadOnlyList<Kick>? Kicks = null,
    GoalMove? Move = null, IReadOnlyList<ShotDot>? Shots = null, IReadOnlyList<Meeting>? Meetings = null, string Assist = "");

/// <summary>Sizes of the match card (pure, testable).</summary>
public static class MatchViewLayout
{
    public const double Width = 404, BoardRowH = 28, BoardHeader = 46, XiLineH = 15.5, PitchH = 178;
    public const int BoardCollapsedRows = 3, BoardMaxRows = 10, TableCollapsedRows = 5, TableMaxRows = 20;
    public const double TableRowH = 21;

    public static int TableRows(MatchView v, bool expanded) => Math.Min(v.Table?.Count ?? 0, expanded ? TableMaxRows : TableCollapsedRows);

    public static int BoardRows(MatchView v, bool expanded) => Math.Min(v.Rows.Count, expanded ? BoardMaxRows : BoardCollapsedRows);

    public static (double W, double H) Size(MatchView v, bool expanded) => v.Kind switch
    {
        MatchViewKind.Goal => (Width, 128 + (v.Move != null ? MovePanelH : v.Plays is { Count: > 0 } ? BuildUpH : 0)),
        MatchViewKind.ShotMap => (Width, ShotMapH),
        MatchViewKind.Derby => (Width, 226),
        MatchViewKind.Shootout => (Width, 132),
        MatchViewKind.Update => (Width, (HasStats(v) ? 62 + StatRows(v) * StatRowH + 14 : HasTimeline(v) ? 136 : 100) + (v.Star != null ? StarRowH : 0)),
        MatchViewKind.Prematch => (Width, expanded && HasLineups(v) ? 140 + PitchH + 12 : 132),
        MatchViewKind.Live => (Width, LiveTop + Math.Max(1, LiveRows(v, expanded)) * LiveRowH + 12),
        MatchViewKind.Table => (Width, BoardHeader + 16 + Math.Max(1, TableRows(v, expanded)) * TableRowH + 10),
        _ => (Width, BoardHeader + Math.Max(1, BoardRows(v, expanded)) * BoardRowH + 12 + (v.Rows.Count > BoardRows(v, expanded) ? 14 : 0)),
    };

    /// <summary>Half-time / full-time cards draw the match as a timeline of goals and red cards.</summary>
    public static bool HasTimeline(MatchView v) => v.Tag is "halftime" or "fulltime" && v.Match is { } m && (m.Goals.Count > 0 || m.RedCards.Count > 0);

    /// <summary>Minute for the timeline: "67'" -> 67, "90'+2'" -> 92, "45+1" -> 46; unknown -> -1.</summary>
    public static double MinuteOf(string clock)
    {
        double total = 0; bool any = false;
        foreach (var part in clock.Replace("'", "").Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (double.TryParse(part, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) { total += v; any = true; }
        return any ? total : -1;
    }

    /// <summary>Full-time card with stats: after the timeline it flips over to show them.</summary>
    public static bool HasStats(MatchView v) => v.Tag is "fulltime" or "stats" && v.Stats is { Count: > 0 };
    public static int StatRows(MatchView v) => Math.Min(5, v.Stats?.Count ?? 0);
    public const double StatRowH = 17;
    /// <summary>Second at which the full-time card turns over (after the timeline has drawn itself).</summary>
    public static double FlipAt(MatchView v) => v.Tag == "stats" ? 0.5 : HasTimeline(v) ? 4.4 : 2.2;

    /// <summary>"59%" / "25" / "6.5".</summary>
    public static string StatText(double x, bool pct) => pct ? Math.Round(x).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%" :
        (Math.Abs(x - Math.Round(x)) < 0.05 ? Math.Round(x).ToString(System.Globalization.CultureInfo.InvariantCulture) : x.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Share of the home side for the bar (0.5 when both are zero).</summary>
    public static double HomeShare(MatchStat s) => s.Home + s.Away <= 0 ? 0.5 : s.Home / (s.Home + s.Away);

    /// <summary>Match centre: score bug, pressure bar, then the latest moments (3, or 8 when expanded).</summary>
    public const double LiveTop = 104, LiveRowH = 19, StarRowH = 24, BuildUpH = 64;
    /// <summary>The goal drawn pass by pass under the goal card, and the shot map's pitch and card.</summary>
    public const double MovePanelH = 218, ShotMapPitchH = 188, ShotMapH = 58 + ShotMapPitchH + 42;   // header, pitch, counts and the key

    /// <summary>Penalty shootout: the kicks of one side, five slots at least (sudden death adds more; the last eight show).</summary>
    public static int KickSlots(IReadOnlyList<Kick>? kicks) => Math.Min(8, Math.Max(5, Math.Max(kicks?.Count(k => k.Home) ?? 0, kicks?.Count(k => !k.Home) ?? 0)));
    public static int LiveRows(MatchView v, bool expanded) => Math.Min(v.Plays?.Count(p => p.Kind != PlayKind.Whistle) ?? 0, expanded ? 8 : 3);

    public static bool HasLineups(MatchView v) => v.HomeXI is { XI.Count: > 0 } || v.AwayXI is { XI.Count: > 0 };

    /// <summary>"14:05" until kick-off (mm:ss under an hour, else h:mm:ss); "Now" once it has started.</summary>
    public static string Countdown(DateTime startUtc, DateTime nowUtc)
    {
        var d = startUtc - nowUtc;
        if (d <= TimeSpan.Zero) return "Now";
        return d.TotalHours >= 1 ? $"{(int)d.TotalHours}:{d.Minutes:00}:{d.Seconds:00}" : $"{(int)d.TotalMinutes:00}:{d.Seconds:00}";
    }

    /// <summary>When a later match starts, for the scoreboard's status column: "14m", "Today", "Sat".</summary>
    public static string StartsIn(DateTime startUtc, DateTime nowUtc)
    {
        var d = startUtc - nowUtc;
        if (d <= TimeSpan.Zero) return "Soon";
        if (d.TotalMinutes < 60) return $"{Math.Max(1, (int)Math.Ceiling(d.TotalMinutes))}m";
        var local = startUtc.ToLocalTime();
        return local.Date == nowUtc.ToLocalTime().Date ? "Today" : local.ToString("ddd", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Initials for the photo placeholder: "Mohamed Salah" -> "MS", "Rodri" -> "RO".</summary>
    public static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "⚽";
        if (parts.Length == 1) return parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant();
        return (parts[0][..1] + parts[^1][..1]).ToUpperInvariant();
    }

    /// <summary>Scorers of one side for the half-time / full-time line: "Salah 12', 67'".</summary>
    public static string Scorers(FootballMatch m, bool home)
    {
        var g = m.Goals.Where(x => x.ForHome == home && x.Scorer.Length > 0)
            .GroupBy(x => x.Scorer.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? x.Scorer)
            .Select(x => $"{x.Key} {string.Join(", ", x.Select(y => y.Minute + (y.Penalty ? " p" : y.OwnGoal ? " og" : "")))}");
        return string.Join(" · ", g);
    }

    /// <summary>Black or white text for a team colour block (relative luminance).</summary>
    public static bool DarkText(uint argb)
    {
        double r = (argb >> 16 & 0xFF) / 255.0, g = (argb >> 8 & 0xFF) / 255.0, b = (argb & 0xFF) / 255.0;
        return 0.2126 * r + 0.7152 * g + 0.0722 * b > 0.62;
    }
}

/// <summary>Look of the resting (compact) pill. Rotates by itself every <see cref="PeriodMinutes"/> minutes so it never feels the same.</summary>
public enum CompactStyle { Classic, Glass, Neon, Capsules, Aurora, Minimal }

public static class CompactStyles
{
    public const int PeriodMinutes = 20;
    public static readonly string[] Names = { "Classic", "Glass", "Neon ring", "Capsules", "Aurora", "Minimal" };
    public static int Count => Names.Length;

    /// <summary>-1 = rotate automatically; otherwise the fixed style.</summary>
    public static CompactStyle Current(int setting, DateTime local)
    {
        if (setting >= 0) return (CompactStyle)Math.Clamp(setting, 0, Count - 1);
        long period = (long)Math.Floor((local - DateTime.UnixEpoch).TotalMinutes / PeriodMinutes);
        return (CompactStyle)Looks.Shuffled(period, Count, salt: 977);
    }
}
