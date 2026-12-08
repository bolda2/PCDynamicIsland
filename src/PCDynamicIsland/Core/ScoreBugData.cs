using System;

namespace PCDynamicIsland.Core;

/// <summary>A match as the resting island's little TV score bug shows it. A score of -1 means the match has not started.</summary>
public sealed record ScoreBugData(string MatchId, string HomeTag, string AwayTag, string HomeId, string AwayId, uint HomeArgb, uint AwayArgb,
    string Middle, string Status, int HomeScore = -1, int AwayScore = -1)
{
    /// <summary>A match in play or just over: the score in the middle (with the shootout once there is one), the minute, HT or FT beside it.</summary>
    public static ScoreBugData ForScore(FootballMatch m, TimeSpan sincePoll)
    {
        string middle = m.Shootout ? $"{m.HomeScore} ({Math.Max(0, m.HomePens)}-{Math.Max(0, m.AwayPens)}) {m.AwayScore}" : $"{m.HomeScore} – {m.AwayScore}";
        string status = m.Live ? LiveTicker.Clock(m, sincePoll) : m.Finished ? "FT" : "";
        return new(m.Id, m.HomeTag, m.AwayTag, m.HomeId, m.AwayId, m.HomeArgb, m.AwayArgb, middle, status, m.HomeScore, m.AwayScore);
    }

    /// <summary>Before kick-off: the minutes left, or the kick-off time, in the middle.</summary>
    public static ScoreBugData ForComing(FootballMatch m, string when) =>
        new(m.Id, m.HomeTag, m.AwayTag, m.HomeId, m.AwayId, m.HomeArgb, m.AwayArgb, when, "");

    /// <summary>Which side just scored, comparing with what was shown before: 1 home, -1 away, 0 neither (or another match).</summary>
    public int Scored(ScoreBugData? before) =>
        before == null || before.MatchId != MatchId || before.HomeScore < 0 ? 0
        : HomeScore > before.HomeScore ? 1 : AwayScore > before.AwayScore ? -1 : 0;
}
