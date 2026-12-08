using System;
using System.Linq;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

public class GoalDrawingTests
{
    private static readonly FootballMatch Match = new("1", "eng.1", "Home Town", "HOM", 0xFF0044AA, 1, "Away City", "AWY", 0xFFFFFFFF, 1,
        "in", "STATUS_IN_PROGRESS", "22'", "", DateTime.UtcNow, Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), "368", "370");

    private static readonly GoalMove Move = new(new[]
    {
        new MoveStep(MoveKind.Pass, 50, 20, 70, 40, "Aa One"),
        new MoveStep(MoveKind.Pass, 70, 40, 88, 52, "Bb Two"),
        new MoveStep(MoveKind.Goal, 88, 52, 100, 48, "Cc Three"),
    }, 48, NetHeight.Low, 2, "Cc Three", "Bb Two", false, false);

    private static IslandRequest Goal() => MoreCards.Goal(Match, new GoalInfo("Cc Three", "22'", false, false, false));

    [Fact]
    public void TheGoalCardMakesRoomForTheDrawingAndStaysLongEnoughToWatchIt()
    {
        var card = MoreCards.WithMove(Goal(), Move);
        Assert.Same(Move, card.Match!.Move);
        Assert.Equal(128 + MatchViewLayout.MovePanelH, MatchViewLayout.Size(card.Match, false).H);
        Assert.True(card.Seconds >= GoalMoves.Seconds(Move) + 8);
        Assert.Equal(Goal().Key, card.Key);                                       // the same card, not a second one
        var other = new IslandRequest(IslandKind.Notification, 2, "n:x", 5, "t", "s");
        Assert.Same(other, MoreCards.WithMove(other, Move));                      // only a goal card is drawn on
    }

    [Fact]
    public void AReplayIsAQuietSecondLookNotAnotherGoal()
    {
        var replay = MoreCards.GoalReplay(Goal(), Move);
        Assert.StartsWith("replay:", replay.Key);
        Assert.True(replay.Priority < Goal().Priority);
        Assert.Contains("replay", replay.Title);
        Assert.Equal("replay", replay.Match!.Tag);
        Assert.Equal(OpenEffect.Burst, OpenEffects.For(Goal()));
        Assert.Equal(OpenEffect.None, OpenEffects.For(replay));                   // no second celebration
        var away = new AwayDigest();
        away.Add(replay);
        Assert.False(away.Any);
        away.Add(Goal());
        Assert.True(away.Any);
    }

    [Fact]
    public void TheShotMapIsItsOwnCardAndTheLiveStatsCardCanOpenIt()
    {
        var shots = new[] { new ShotDot(true, ShotOutcome.Goal, 90, 50, 12, "Zz"), new ShotDot(false, ShotOutcome.Saved, 80, 40, 20, "Yy") };
        var map = MoreCards.ShotMap(Match, shots);
        Assert.Equal(MatchViewKind.ShotMap, map.Match!.Kind);
        Assert.Equal(2, map.Match.Shots!.Count);
        Assert.Equal(MatchViewLayout.ShotMapH, MatchViewLayout.Size(map.Match, false).H);
        bool opened = false;
        var stats = new[] { new MatchStat("Possession", 55, 45, true) };
        var with = MoreCards.LiveStats(Match, stats, () => opened = true);
        Assert.Equal("Shot map", with.Action1);
        with.OnAction1!();
        Assert.True(opened);
        Assert.Equal("", MoreCards.LiveStats(Match, stats).Action1);
    }

    [Fact]
    public void TheCaptionSaysHowTheGoalCameAbout()
    {
        Assert.Equal("2 passes · assist " + Lineup.ShortName("Bb Two"), GoalMoves.Caption(Move));
        Assert.Equal("Penalty", GoalMoves.Caption(Move with { Penalty = true }));
        var corner = Move with { Steps = new[] { new MoveStep(MoveKind.Cross, 99.5, 99.5, 95, 50, "Aa"), Move.Steps[^1] }, Passes = 1, Assist = "" };
        Assert.Equal("From a corner", GoalMoves.Caption(corner));
        Assert.Equal(GoalStage.Intro + Move.Steps.Sum(s => GoalStage.StepSeconds(s.Kind)) + GoalStage.Impact + GoalStage.CutIn + GoalStage.Outro, GoalMoves.Seconds(Move), 6);
    }

    [Fact]
    public void TheDrawingIsOnByDefault() => Assert.True(new AppSettings().GoalDrawing);

    [Fact]
    public void ADrawingThatArrivesKeepsTheCardOpenAndAWaitingCardTakesIt()
    {
        Sta.Run(() =>
        {
            var p = new FakePresenter(); var m = new SmartExpansionManager(T.Settings(), p);
            var goal = Goal();
            Assert.False(m.KeepOpen(goal, 20));                                   // nothing on show yet
            m.Submit(goal);
            Assert.True(m.KeepOpen(MoreCards.WithMove(goal, Move), 20));
            var busy = T.Req(IslandKind.Notification, 3, "n:busy");
            Assert.False(m.UpdateWaiting(busy));
            m.Submit(busy);                                                        // equal priority: waits its turn
            var newer = busy with { Title = "newer" };
            Assert.True(m.UpdateWaiting(newer));
            m.OnAutoTimerElapsed();
            Assert.Equal("newer", p.Presented[^1].Title);
        });
    }
}
