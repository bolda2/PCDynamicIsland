using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

/// <summary>A goal read from the play-by-play before the scoreboard has it (announced once, never twice, withdrawn when it doesn't hold),
/// and where the replay puts the ball in the net and the keeper.</summary>
public class LiveGoalTests
{
    private static FootballMatch Game(int home = 0, int away = 0, string state = "in", IReadOnlyList<GoalInfo>? goals = null) =>
        new("401", "uefa.champions", "Arsenal", "ARS", 0xFFEF0107, home, "Real Madrid", "RMA", 0xFFFFFFFF, away, state, "STATUS_IN_PROGRESS", "13'", "",
            DateTime.UtcNow, goals ?? Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), "359", "86");

    private static JsonElement Play(string id, string type, bool scoring, int home, int away, string shortText = "", string extra = "", string minute = "13'", string team = "86")
    {
        string json = $"{{\"id\":\"{id}\",\"type\":{{\"type\":\"{type}\",\"text\":\"{type}\"}},\"scoringPlay\":{(scoring ? "true" : "false")},\"homeScore\":{home},\"awayScore\":{away}," +
                      $"\"clock\":{{\"displayValue\":\"{minute}\"}},\"team\":{{\"$ref\":\"http://x/teams/{team}?lang=en\"}},\"shortText\":\"{shortText}\"{extra}}}";
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    /// <summary>The shape of a real goal play from ESPN's feed (Real Madrid's first, away at Arsenal).</summary>
    private static JsonElement MadridGoal(string id = "9001", int home = 0, int away = 1) =>
        Play(id, "goal", true, home, away, "Kylian Mbappe Goal",
            ",\"text\":\"Goal! Arsenal 0, Real Madrid 1. Kylian Mbappe (Real Madrid) right footed shot from the left side of the box to the top right corner. Assisted by Yan Diomande.\"," +
            "\"participants\":[{\"athlete\":{\"$ref\":\"http://x/athletes/231388?lang=en\"}}],\"goalPositionY\":48.1,\"goalPositionZ\":20.9,\"fieldPositionX\":89.7,\"fieldPositionY\":64.4");

    // ------------------------------------------------------------------ reading a goal from the plays
    [Fact]
    public void AGoalPlayGivesScorerMinuteSideAndTheScoreItLeaves()
    {
        var found = GoalWire.Find(new[] { Play("1", "pass", false, 0, 0, "Someone Pass"), MadridGoal() }, Game(), 0, 0);
        var g = Assert.Single(found);
        Assert.Equal("Kylian Mbappe", g.Goal.Scorer);
        Assert.Equal("13'", g.Goal.Minute);
        Assert.False(g.Goal.ForHome);                         // the away side's score went up
        Assert.Equal((0, 1), (g.HomeScore, g.AwayScore));
        Assert.Equal("231388", g.Goal.AthleteId);
        var now = GoalWire.Apply(Game(), g);
        Assert.Equal(1, now.AwayScore);
        Assert.Single(now.Goals);
    }

    [Fact]
    public void AGoalAlreadyAnnouncedAShootoutKickAndAPlayThatIsNotValidAreNotGoals()
    {
        Assert.Empty(GoalWire.Find(new[] { MadridGoal() }, Game(0, 1), 0, 1));                                   // the scoreboard had it already
        Assert.Empty(GoalWire.Find(new[] { Play("2", "goal", true, 0, 1, "X Goal", ",\"shootout\":true") }, Game(), 0, 0));
        Assert.Empty(GoalWire.Find(new[] { Play("3", "goal", true, 0, 1, "X Goal", ",\"valid\":false") }, Game(), 0, 0));
        Assert.Empty(GoalWire.Find(new[] { Play("4", "shot-on-target", false, 0, 1, "X Shot") }, Game(), 0, 0));   // a shot is not a goal
    }

    [Fact]
    public void TwoGoalsInOneReadComeOutInOrderAndAnOwnGoalGoesToTheSideWhoseScoreWentUp()
    {
        var found = GoalWire.Find(new[] { MadridGoal("1", 0, 1), Play("2", "own-goal", true, 1, 1, "Defender Own Goal", ",\"ownGoal\":true", team: "86") }, Game(), 0, 0);
        Assert.Equal(2, found.Count);
        Assert.False(found[0].Goal.ForHome);
        Assert.True(found[1].Goal.ForHome);                   // filed under Real Madrid's player, but Arsenal's score went up
        Assert.True(found[1].Goal.OwnGoal);
    }

    // ------------------------------------------------------------------ the window of plays
    [Fact]
    public void APlayIsNewOnceUnlessItsKindOrScoreChanges()
    {
        var w = new PlayWindow();
        Assert.Empty(w.Absorb(new[] { Play("1", "shot-on-target", false, 0, 0) }, quiet: true));      // history: kept, not reported
        Assert.Empty(w.Absorb(new[] { Play("1", "shot-on-target", false, 0, 0) }));                     // seen already
        Assert.Single(w.Absorb(new[] { Play("2", "pass", false, 0, 0) }));
        Assert.Single(w.Absorb(new[] { Play("1", "goal", true, 0, 1) }));                               // the shot became a goal: news again
        Assert.Equal(2, w.Plays.Count);                                                                 // ... in place, not twice
        Assert.Equal((0, 1), GoalWire.Latest(new[] { w.Plays[0] }));                                    // the goal sits where the shot was
    }

    [Fact]
    public void TheWindowKeepsTheNewestStretch()
    {
        var w = new PlayWindow();
        for (int i = 0; i < PlayWindow.Keep + 90; i++) w.Absorb(new[] { Play(i.ToString(CultureInfo.InvariantCulture), "pass", false, 0, 0) });
        Assert.InRange(w.Plays.Count, PlayWindow.Keep, PlayWindow.Keep + 40);
        Assert.Equal((PlayWindow.Keep + 89).ToString(CultureInfo.InvariantCulture), PlayWindow.Id(w.Plays[^1]));
        Assert.Empty(w.Absorb(new[] { Play((PlayWindow.Keep + 89).ToString(CultureInfo.InvariantCulture), "pass", false, 0, 0) }));
    }

    // ------------------------------------------------------------------ who has been told
    [Fact]
    public void AGoalFromThePlaysIsAnnouncedOnceEvenWhenTheScoreboardCatchesUpLater()
    {
        var ledger = new GoalLedger(); var w = new PlayWindow();
        var board = Game();
        var changes = ledger.FromPlays(board, w, new[] { MadridGoal() }, DateTime.UtcNow);
        var c = Assert.Single(changes);
        Assert.Equal("goal", c.Kind);
        Assert.Equal(1, c.Match.AwayScore);
        Assert.Equal("Kylian Mbappe", c.Goal!.Scorer);
        // the scoreboard, still behind, is read: no goal, no VAR, and the island keeps showing the new score
        var same = Game();
        Assert.Empty(ledger.WithoutTold(Football.Diff(board, same), board, same, DateTime.UtcNow.AddSeconds(5)));
        Assert.Equal(1, ledger.Overlaid(same).AwayScore);
        // then it catches up: that goal is not announced a second time
        var caught = Game(0, 1, goals: new[] { new GoalInfo("Kylian Mbappe", "13'", false, false, false) });
        var diff = Football.Diff(same, caught);
        Assert.Contains(diff, x => x.Kind == "goal");                                                  // on its own, the scoreboard would announce it
        Assert.Empty(ledger.WithoutTold(diff, same, caught, DateTime.UtcNow.AddSeconds(16)));
        Assert.Null(ledger.Ahead(caught.Id));
        Assert.Equal(1, ledger.Overlaid(caught).AwayScore);
    }

    [Fact]
    public void AGoalTheScoreboardHadFirstIsNotAnnouncedAgainFromThePlays()
    {
        var ledger = new GoalLedger(); var w = new PlayWindow();
        var board = Game(0, 1, goals: new[] { new GoalInfo("Kylian Mbappe", "13'", false, false, false) });
        Assert.Empty(ledger.FromPlays(board, w, new[] { MadridGoal() }, DateTime.UtcNow));
        // and the next goal, which the plays do have first, is announced
        var second = Play("9002", "goal", true, 1, 1, "Martin Odegaard Goal", ",\"text\":\"Goal! Arsenal 1, Real Madrid 1.\"", "40'", "359");
        var c = Assert.Single(ledger.FromPlays(board, w, new[] { second }, DateTime.UtcNow));
        Assert.True(c.Goal!.ForHome);
        Assert.Equal((1, 1), (c.Match.HomeScore, c.Match.AwayScore));
    }

    [Fact]
    public void AGoalTheFeedTakesBackTwiceRunningIsWithdrawnLikeAVarDecision()
    {
        var ledger = new GoalLedger(); var w = new PlayWindow();
        var board = Game();
        w.Absorb(new[] { MadridGoal() }, quiet: true);
        Assert.Single(ledger.FromPlays(board, w, new[] { MadridGoal() }, DateTime.UtcNow));
        // later plays carry the score back at 0-0: once is not enough, twice is
        var back1 = Play("10", "pass", false, 0, 0, "A Pass"); w.Absorb(new[] { back1 });
        Assert.Empty(ledger.FromPlays(board, w, new[] { back1 }, DateTime.UtcNow));
        var back2 = Play("11", "pass", false, 0, 0, "B Pass"); w.Absorb(new[] { back2 });
        var v = Assert.Single(ledger.FromPlays(board, w, new[] { back2 }, DateTime.UtcNow));
        Assert.Equal("var", v.Kind);
        Assert.Equal(0, v.Match.AwayScore);
        Assert.Empty(v.Match.Goals);
        Assert.Null(ledger.Ahead(board.Id));
        Assert.Equal(0, ledger.Overlaid(board).AwayScore);
    }

    [Fact]
    public void AGoalThatNeverReachesTheScoreboardIsForgottenAfterTwoAndAHalfMinutes()
    {
        var ledger = new GoalLedger(); var w = new PlayWindow();
        var board = Game();
        var t0 = DateTime.UtcNow;
        ledger.FromPlays(board, w, new[] { MadridGoal() }, t0);
        Assert.Equal(1, ledger.Overlaid(board).AwayScore);
        ledger.WithoutTold(Football.Diff(board, board), board, board, t0.AddSeconds(160));
        Assert.Equal(0, ledger.Overlaid(board).AwayScore);
        Assert.Null(ledger.Ahead(board.Id));
    }

    [Fact]
    public void WhenTheScoreboardTakesAGoalBackTheLedgerLetsGo()
    {
        var ledger = new GoalLedger(); var w = new PlayWindow();
        var one = Game(0, 1, goals: new[] { new GoalInfo("Kylian Mbappe", "13'", false, false, false) });
        ledger.FromPlays(Game(), w, new[] { MadridGoal() }, DateTime.UtcNow);
        var gone = Game();
        var diff = Football.Diff(one, gone);
        Assert.Contains(diff, c => c.Kind == "var");
        Assert.Contains(ledger.WithoutTold(diff, one, gone, DateTime.UtcNow.AddSeconds(30)), c => c.Kind == "var");   // announced, as it always was
        Assert.Null(ledger.Ahead(gone.Id));
    }

    // ------------------------------------------------------------------ the net and the keeper
    [Theory]
    [InlineData("Goal! X (Real Madrid) right footed shot from the left side of the box to the top right corner. Assisted by Y.", "top right corner")]
    [InlineData("Goal! X (Z) right footed shot from very close range to the centre of the goal. Assisted by Y.", "centre of the goal")]
    [InlineData("Goal! X (Z) header from the centre of the box to the bottom right corner. Assisted by Y with a cross following a corner.", "bottom right corner")]
    [InlineData("Goal! X (Z) left footed shot from outside the box to the high centre of the goal.", "high centre of the goal")]
    [InlineData("Goal! X (Z) scores.", "")]
    public void TheZoneIsTakenFromTheCommentary(string text, string zone) => Assert.Equal(zone, GoalMoves.ZoneOf(text));

    [Fact]
    public void TheFeedsHeightNumberPlacesTheBallInsideTheZoneItsWordsName()
    {
        Assert.InRange(GoalMoves.NetFraction(NetHeight.Low, 1.3), 0.07, 0.12);       // along the grass
        Assert.InRange(GoalMoves.NetFraction(NetHeight.Low, 17.7), 0.22, 0.30);      // a "bottom corner" header, still low
        Assert.InRange(GoalMoves.NetFraction(NetHeight.High, 20.9), 0.70, 0.76);     // the top corner
        Assert.InRange(GoalMoves.NetFraction(NetHeight.High, 30), 0.86, 0.92);
        Assert.InRange(GoalMoves.NetFraction(NetHeight.Mid, 3.8), 0.18, 0.26);       // "centre of the goal" at knee height
        Assert.Equal(0.82, GoalMoves.NetFraction(NetHeight.High, null), 6);          // no number: the zone's middle
    }

    [Fact]
    public void AParsedGoalCarriesItsPlaceInTheNetAndTheKeeperGoesTheSameWay()
    {
        var plays = new List<JsonElement> { MadridGoal("1", 0, 1) };
        var move = GoalMoves.Parse(plays, Game(), new GoalInfo("Kylian Mbappe", "13'", false, false, false))!;
        Assert.Equal("top right corner", move.Zone);
        Assert.Equal("Top right corner", GoalMoves.ZoneLabel(move));
        Assert.InRange(move.NetFrac, 0.70, 0.76);
        Assert.Equal(NetHeight.High, move.Height);
        Assert.Equal(1, GoalMoves.Keeper(move).Side);                                // Y 48.1 is the right third seen from behind the shooter
        Assert.InRange(GoalMoves.Across(move.GoalY), 0.67, 0.69);
        Assert.Equal(GoalStage.NetMetres(move), 0.15 + move.NetFrac * 2.15, 6);
    }

    [Theory]
    [InlineData(46.4, -0, 1)]      // Ueda: Y 46.4, the right third
    [InlineData(52.4, -0, -1)]     // the left third
    [InlineData(51.7, 0, 0)]       // Odegaard: down the middle: he stays on his feet
    public void TheKeeperDivesTowardTheSideTheBallWent(double y, int _, int side)
    {
        var move = new GoalMove(new[] { new MoveStep(MoveKind.Goal, 90, 50, 100, y, "A B") }, y, NetHeight.Low, 0, "A B", "", false, false);
        Assert.Equal(side, GoalMoves.Keeper(move).Side);
    }

    [Fact]
    public void FromTheSpotAKeeperPicksASideAndTheSameOneEveryTime()
    {
        var pen = new GoalMove(new[] { new MoveStep(MoveKind.Goal, 88.5, 50, 100, 50, "Pen Taker") }, 50, NetHeight.Mid, 0, "Pen Taker", "", true, false);
        var first = GoalMoves.Keeper(pen);
        Assert.NotEqual(0, first.Side);
        Assert.Equal(first, GoalMoves.Keeper(pen));
    }

    [Fact]
    public void WithoutNumbersOrWordsTheZoneIsWorkedOutFromWhereTheBallCrossed()
    {
        var corner = new GoalMove(new[] { new MoveStep(MoveKind.Goal, 90, 50, 100, 45, "A") }, 45, NetHeight.High, 0, "A", "", false, false);
        Assert.Equal("Top right corner", GoalMoves.ZoneLabel(corner));
        var low = new GoalMove(new[] { new MoveStep(MoveKind.Goal, 90, 50, 100, 54.5, "A") }, 54.5, NetHeight.Low, 0, "A", "", false, false);
        Assert.Equal("Bottom left corner", GoalMoves.ZoneLabel(low));
        var middle = new GoalMove(new[] { new MoveStep(MoveKind.Goal, 90, 50, 100, 50, "A") }, 50, NetHeight.Mid, 0, "A", "", false, false);
        Assert.Equal("Centre of the goal", GoalMoves.ZoneLabel(middle));
        Assert.Equal(GoalStage.NetMetres(NetHeight.Mid), GoalStage.NetMetres(middle), 6);        // no number: the old three heights still hold
    }
}
