using System;
using System.Globalization;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>A match as the resting island's little TV score bug shows it. A score of -1 means the match has not started.</summary>
public sealed record ScoreBugData(string MatchId, string HomeTag, string AwayTag, string HomeId, string AwayId, uint HomeArgb, uint AwayArgb,
    string Middle, string Status, int HomeScore = -1, int AwayScore = -1)
{
    public int HomeReds { get; init; }
    public int AwayReds { get; init; }
    /// <summary>The latest goal ("Mauro Icardi 86'"), for the banner when one goes in; empty while the feed hasn't named it yet.</summary>
    public string Scorer { get; init; } = "";
    public bool ScorerHome { get; init; }

    /// <summary>The match is on (half-time included): its clock runs.</summary>
    public bool InPlay => HomeScore >= 0 && Status.Length > 0 && Status != "FT";

    /// <summary>A match in play or just over: the score in the middle (with the shootout once there is one), the minute, HT or FT beside it.</summary>
    public static ScoreBugData ForScore(FootballMatch m, TimeSpan sincePoll)
    {
        string middle = m.Shootout ? $"{m.HomeScore} ({Math.Max(0, m.HomePens)}-{Math.Max(0, m.AwayPens)}) {m.AwayScore}" : $"{m.HomeScore} – {m.AwayScore}";
        string status = m.Live ? (m.Shootout ? "PEN" : LiveTicker.Clock(m, sincePoll)) : m.Finished ? "FT" : "";
        // the feed can move the score before it lists the goal: then the last one listed is an older goal, not this one
        var last = m.Goals.Count > 0 && m.Goals.Count >= m.HomeScore + m.AwayScore ? m.Goals[^1] : null;
        return new(m.Id, m.HomeTag, m.AwayTag, m.HomeId, m.AwayId, m.HomeArgb, m.AwayArgb, middle, status, m.HomeScore, m.AwayScore)
        {
            HomeReds = m.RedCards.Count(c => c.ForHome),
            AwayReds = m.RedCards.Count(c => !c.ForHome),
            Scorer = last == null || last.Scorer.Length == 0 ? ""
                : $"{Formatters.Truncate(last.Scorer, 22)}{(last.OwnGoal ? " (OG)" : last.Penalty ? " (P)" : "")} {last.Minute}".TrimEnd(),
            ScorerHome = last?.ForHome ?? false,
        };
    }

    /// <summary>Before kick-off: the minutes left, or the kick-off time, in the middle.</summary>
    public static ScoreBugData ForComing(FootballMatch m, string when) =>
        new(m.Id, m.HomeTag, m.AwayTag, m.HomeId, m.AwayId, m.HomeArgb, m.AwayArgb, when, "");

    /// <summary>Which side just scored, comparing with what was shown before: 1 home, -1 away, 0 neither (or another match).</summary>
    public int Scored(ScoreBugData? before) =>
        before == null || before.MatchId != MatchId || before.HomeScore < 0 ? 0
        : HomeScore > before.HomeScore ? 1 : AwayScore > before.AwayScore ? -1 : 0;

    /// <summary>The clock for the dial: how far round it is (of 90 minutes, or 120 in extra time), the minute and the added time.</summary>
    public (double Fraction, string Minute, string Added) Dial()
    {
        switch (Status)
        {
            case "HT": return (0.5, "HT", "");
            case "FT": return (1, "FT", "");
            case "PEN": return (1, "PEN", "");
        }
        var parts = Status.Replace("'", "").Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int minute)) return (0, Status, "");
        double full = minute > 90 ? 120 : 90;
        return (Math.Clamp(minute / full, 0, 1), minute.ToString(CultureInfo.InvariantCulture), parts.Length > 1 ? "+" + parts[1] : "");
    }
}
