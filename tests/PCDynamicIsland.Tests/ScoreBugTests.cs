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

    [Theory]
    [InlineData("67'", 67 / 90.0, "67", "")]
    [InlineData("90'+4'", 1.0, "90", "+4")]
    [InlineData("45'+2'", 0.5, "45", "+2")]
    [InlineData("105'", 105 / 120.0, "105", "")]
    [InlineData("HT", 0.5, "HT", "")]
    [InlineData("FT", 1.0, "FT", "")]
    public void TheDialReadsTheClock(string status, double fraction, string minute, string added)
    {
        var d = ScoreBugData.ForScore(Match(1, 0), TimeSpan.Zero) with { Status = status };
        var dial = d.Dial();
        Assert.Equal(fraction, dial.Fraction, 3);
        Assert.Equal(minute, dial.Minute);
        Assert.Equal(added, dial.Added);
    }

    [Fact]
    public void RedCardsAndTheScorerComeAlongOnceTheFeedListsTheGoal()
    {
        var icardi = new GoalInfo("Mauro Icardi", "86'", false, false, true);
        var listed = Match(0, 1) with { Goals = new[] { icardi }, RedCards = new[] { new CardInfo("A", "40'", false), new CardInfo("B", "70'", false) } };
        var d = ScoreBugData.ForScore(listed, TimeSpan.Zero);
        Assert.Equal("Mauro Icardi (P) 86'", d.Scorer);
        Assert.False(d.ScorerHome);
        Assert.Equal(2, d.AwayReds);
        Assert.Equal(0, d.HomeReds);
        // the score moved before the goal was listed: no name yet, rather than the previous scorer's
        Assert.Equal("", ScoreBugData.ForScore(Match(1, 1) with { Goals = new[] { icardi } }, TimeSpan.Zero).Scorer);
    }

    [Fact]
    public void OnlyAMatchInPlayCountsAsRunning()
    {
        Assert.True(ScoreBugData.ForScore(Match(0, 0), TimeSpan.Zero).InPlay);
        Assert.True(ScoreBugData.ForScore(Match(0, 0, status: "STATUS_HALFTIME"), TimeSpan.Zero).InPlay);
        Assert.False(ScoreBugData.ForScore(Match(2, 0, state: "post", status: "STATUS_FULL_TIME"), TimeSpan.Zero).InPlay);
        Assert.False(ScoreBugData.ForComing(Match(0, 0, state: "pre"), "21:00").InPlay);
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
