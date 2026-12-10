using System;
using System.Collections.Generic;
using System.Linq;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

/// <summary>The edge ticker: which matches it shows, in what order, and when it shows nothing.</summary>
public class TickerLogicTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 18, 0, 0, DateTimeKind.Utc);

    private static FootballMatch M(string id, string home, string away, string state, int hs = 0, int @as = 0, DateTime? start = null, string league = "eng.1", string clock = "67'", string status = "") =>
        new(id, league, home, home[..3].ToUpperInvariant(), 0xFF112233, hs, away, away[..3].ToUpperInvariant(), 0xFF445566, @as, state, status, clock, "", start ?? Now.AddHours(-1),
            new List<GoalInfo>(), new List<CardInfo>());

    private static List<TickerItem> Build(IReadOnlyList<FootballMatch> all, bool always = false, string mine = "") =>
        TickerLogic.Build(all, new[] { "eng.1", "esp.1" }, mine, always, Now, TimeSpan.Zero);

    [Fact]
    public void NothingIsShownWhenNoMatchIsLiveUnlessAsked()
    {
        var all = new[] { M("1", "Liverpool", "Everton", "pre", start: Now.AddHours(2)), M("2", "Arsenal", "Chelsea", "post", 1, 0, Now.AddHours(-3)) };
        Assert.Empty(Build(all));
        Assert.Equal(2, Build(all, always: true).Count);
    }

    [Fact]
    public void LiveMatchesComeFirstAndMyTeamsMatchIsFirstOfThem()
    {
        var all = new[] { M("1", "Liverpool", "Everton", "in"), M("2", "Arsenal", "Chelsea", "in", league: "esp.1"), M("3", "Barcelona", "Sevilla", "pre", start: Now.AddHours(1)) };
        var items = Build(all, mine: "Chelsea");
        Assert.Equal(new[] { "2", "1" }, items.Select(i => i.Id).ToArray());
        Assert.True(items[0].Mine); Assert.False(items[1].Mine);
        Assert.All(items, i => Assert.True(i.Live));
    }

    [Fact]
    public void WithAlwaysTodaysKickOffsAndTheLatestResultsFollowTheLiveOnes()
    {
        var all = new[]
        {
            M("1", "Liverpool", "Everton", "in", 1, 0),
            M("2", "Barcelona", "Sevilla", "pre", start: Now.AddHours(1)),
            M("3", "Arsenal", "Chelsea", "post", 2, 1, Now.AddHours(-3)),
            M("4", "Napoli", "Roma", "post", 0, 0, Now.AddHours(-9)),           // too long ago
        };
        var items = Build(all, always: true);
        Assert.Equal(new[] { "1", "2", "3" }, items.Select(i => i.Id).ToArray());
        Assert.Equal("FT", items[2].Status); Assert.True(items[2].HasScore);
        Assert.False(items[1].HasScore); Assert.False(items[1].Live);
    }

    [Fact]
    public void AtMostEightMatchesAreShown()
    {
        var all = Enumerable.Range(0, 12).Select(i => M(i.ToString(), "Home" + i, "Away" + i, "in")).ToArray();
        Assert.Equal(TickerLogic.MaxItems, Build(all).Count);
    }

    [Fact]
    public void LongNamesFallBackToTheTags()
    {
        var item = new TickerItem("1", "Wolverhampton Wanderers", "Brighton and Hove Albion", "WOL", "BHA", 0, 0, "10'", true, false, true);
        Assert.Equal(("WOL", "BHA"), TickerLogic.Names(item, 38));
        Assert.Equal(("Wolverhampton Wanderers", "Brighton and Hove Albion"), TickerLogic.Names(item, 70));
    }

    [Theory]
    [InlineData(0, 3, 1)]
    [InlineData(2, 3, 0)]
    [InlineData(0, 1, 0)]
    [InlineData(5, 0, 0)]
    public void ThePagesGoRoundAndRoundAgain(int current, int count, int next) => Assert.Equal(next, TickerLogic.Next(current, count));
}
