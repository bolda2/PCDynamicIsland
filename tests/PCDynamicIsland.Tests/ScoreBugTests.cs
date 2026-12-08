using System;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

public class ScoreBugTests
{
    private static FootballMatch Match(int home, int away, string state = "in", string status = "STATUS_IN_PROGRESS", string clock = "67'", int homePens = -1, int awayPens = -1) =>
        new("m1", "esp.1", "Villarreal", "VIL", 0xFFFFE100, home, "Sabah", "SAB", 0xFFE0338A, away, state, status, clock, "", DateTime.UtcNow,
            Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), "102", "21922", HomePens: homePens, AwayPens: awayPens);

    [Fact]
    public void ALiveMatchShowsTheScoreAndTheTickingMinute()
    {
        var d = ScoreBugData.ForScore(Match(2, 1), TimeSpan.FromMinutes(2));
        Assert.Equal("2 – 1", d.Middle);
        Assert.Equal("69'", d.Status);
        Assert.Equal("102", d.HomeId);
        Assert.Equal("HT", ScoreBugData.ForScore(Match(2, 1, status: "STATUS_HALFTIME"), TimeSpan.Zero).Status);
    }

    [Fact]
    public void FullTimeAndShootoutsReadAsSuch()
    {
        Assert.Equal("FT", ScoreBugData.ForScore(Match(1, 0, state: "post", status: "STATUS_FULL_TIME"), TimeSpan.Zero).Status);
        Assert.Equal("1 (4-2) 1", ScoreBugData.ForScore(Match(1, 1, homePens: 4, awayPens: 2), TimeSpan.Zero).Middle);
    }

    [Fact]
    public void BeforeKickOffThereIsNoScore()
    {
        var d = ScoreBugData.ForComing(Match(0, 0, state: "pre"), "12m");
        Assert.Equal("12m", d.Middle);
        Assert.Equal("", d.Status);
        Assert.Equal(0, ScoreBugData.ForScore(Match(1, 0), TimeSpan.Zero).Scored(d));   // kick-off is not a goal
    }

    [Fact]
    public void ItKnowsWhoScored()
    {
        var before = ScoreBugData.ForScore(Match(2, 1), TimeSpan.Zero);
        Assert.Equal(1, ScoreBugData.ForScore(Match(3, 1), TimeSpan.Zero).Scored(before));
        Assert.Equal(-1, ScoreBugData.ForScore(Match(2, 2), TimeSpan.Zero).Scored(before));
        Assert.Equal(0, ScoreBugData.ForScore(Match(2, 1), TimeSpan.FromMinutes(1)).Scored(before));
        Assert.Equal(0, (ScoreBugData.ForScore(Match(5, 5), TimeSpan.Zero) with { MatchId = "other" }).Scored(before));   // the ticker moved on
    }
}
