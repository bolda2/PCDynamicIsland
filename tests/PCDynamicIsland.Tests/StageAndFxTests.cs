using System;
using System.Linq;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

public class StageAndFxTests
{
    private static readonly GoalMove Move = new(new[]
    {
        new MoveStep(MoveKind.Pass, 40, 20, 60, 40, "Aa One"),
        new MoveStep(MoveKind.Cross, 70, 90, 92, 50, "Bb Two"),
        new MoveStep(MoveKind.Goal, 92, 50, 100, 48, "Cc Three"),
    }, 48, NetHeight.High, 2, "Cc Three", "Bb Two", false, false, 12);

    [Fact]
    public void TheReplayGoesFromTheFirstTouchIntoTheNetAndEndsOnTheWholePicture()
    {
        Assert.True(GoalStage.Intro < GoalStage.HitAt(Move));
        Assert.True(GoalStage.HitAt(Move) < GoalStage.CutInAt(Move));
        Assert.True(GoalStage.CutInAt(Move) < GoalStage.OverviewAt(Move));
        Assert.Equal(GoalStage.Seconds(Move), GoalMoves.Seconds(Move));
        var start = GoalStage.BallAt(Move, 0);
        Assert.Equal((40.0, 20.0), (start.X, start.Y));
        var end = GoalStage.BallAt(Move, GoalStage.HitAt(Move));
        Assert.Equal(101.7, end.X, 6);                                   // in the net, past the line
        Assert.Equal(48, end.Y, 6);
        Assert.Equal(GoalStage.NetMetres(NetHeight.High), end.H, 6);
        var crossing = GoalStage.BallAt(Move, GoalStage.StartOf(Move, 1) + GoalStage.StepSeconds(MoveKind.Cross) / 2);
        Assert.True(crossing.H > 2);                                     // a cross is in the air
        var wide = GoalStage.CameraAt(Move, GoalStage.Seconds(Move) + 1);
        Assert.Equal(GoalStage.Overview(Move).Zoom, wide.Zoom, 6);
        Assert.Equal(GoalStage.Overview(Move).X, wide.X, 6);
        Assert.True(GoalStage.CameraAt(Move, GoalStage.HitAt(Move)).Zoom > wide.Zoom);   // closest at the finish
    }

    [Fact]
    public void TheCameraPutsWhatItLooksAtInTheMiddleWithTheGoalToTheRight()
    {
        var lens = new StageLens(new StageCamera(10, 0, 1), 0, 0, 400, 200);
        var mid = lens.Project(10, 0, 0);
        Assert.Equal(200, mid.X, 6);
        Assert.True(mid.Depth > 20);
        Assert.True(lens.Project(20, 0, 0).X > mid.X);                    // toward the goal = right
        Assert.True(lens.Project(10, 0, 10).Y < mid.Y);                   // further away = higher up
        Assert.True(lens.Project(10, 2, 0).Y < mid.Y);                    // higher = higher up
        Assert.True(lens.Scale(mid.Depth) > lens.Scale(lens.Project(10, 0, 30).Depth));
    }

    [Fact]
    public void TheChanceFollowsWhereTheShotWasTaken()
    {
        GoalMove From(double x, double y, bool header = false) => Move with { Steps = new[] { new MoveStep(MoveKind.Goal, x, y, 100, 50, "x") }, Header = header };
        double close = GoalMoves.Chance(From(94, 50))!.Value, spot = GoalMoves.Chance(From(89, 50))!.Value, far = GoalMoves.Chance(From(75, 50))!.Value, tight = GoalMoves.Chance(From(94, 20))!.Value;
        Assert.True(close > spot && spot > far);
        Assert.True(tight < spot);
        Assert.True(GoalMoves.Chance(From(94, 50, header: true)) < close);
        Assert.Equal(0.76, GoalMoves.Chance(Move with { Penalty = true }));
        Assert.Null(GoalMoves.Chance(Move with { OwnGoal = true }));
        Assert.InRange(GoalMoves.Meters(Move), 60, 90);
    }

    [Fact]
    public void TheReplaysSoundIsAWavAsLongAsTheReplay()
    {
        var wav = SoundCues.MoveTrack(Move, 0.5);
        Assert.Equal((byte)'R', wav[0]);
        double seconds = (wav.Length - 44) / 2.0 / SoundCues.Rate;
        Assert.InRange(seconds, GoalStage.CutInAt(Move) + 1, GoalStage.OverviewAt(Move) + 0.5);
    }

    [Fact]
    public void OnlyAnUntouchedPcLetsGoalsPlayInFull()
    {
        AdaptiveInputs In(bool saver, double idleMinutes) => new(true, null, 30, true, saver, true, 5, TimeSpan.FromMinutes(idleMinutes), false, 23, 7, DateTime.Now);
        Assert.True(AdaptivePolicy.Evaluate(In(false, 9)).IdleOnly);
        Assert.False(AdaptivePolicy.Evaluate(In(true, 9)).IdleOnly);
        Assert.False(AdaptivePolicy.Evaluate(In(false, 1)).IdleOnly);
    }

    [Fact]
    public void TheScreenVeinsGrowOutOfTheIsland()
    {
        var veins = ScreenVeins.Grow(1920, 1080, 860, 0, 200, 40, 5);
        Assert.True(veins.Count >= 6);
        Assert.All(veins, v => Assert.Equal(v.Points.Length, v.Dist.Length));
        Assert.All(veins, v => Assert.True(v.Dist.Zip(v.Dist.Skip(1)).All(p => p.Second > p.First)));
        Assert.Contains(veins, v => v.Dist[0] == 0 && Math.Abs(v.Points[0].X - 864) < 1);
        Assert.True(ScreenVeins.Reach(veins) > 600);
        Assert.Equal(veins.Count, ScreenVeins.Grow(1920, 1080, 860, 0, 200, 40, 5).Count);
    }

    [Fact]
    public void GoldDustLeavesTheIslandAndFades()
    {
        var specks = GoldDust.Burst(100, 0, 200, 40, 50, 3);
        Assert.Equal(50, specks.Count);
        Assert.All(specks, s => Assert.Equal(0, GoldDust.At(s, 0).Alpha));
        Assert.All(specks, s => Assert.Equal(0, GoldDust.At(s, GoldDust.Life + 0.5).Alpha));
        Assert.Contains(specks, s => GoldDust.At(s, 0.8).Alpha > 0.3);
    }

    [Fact]
    public void TheNightSkyIsFromMidnightToDawnWithStarsOnTheVeins()
    {
        Assert.True(Galaxy.IsNight(new DateTime(2026, 12, 9, 0, 5, 0)));
        Assert.True(Galaxy.IsNight(new DateTime(2026, 12, 9, 5, 29, 0)));
        Assert.False(Galaxy.IsNight(new DateTime(2026, 12, 9, 5, 31, 0)));
        Assert.False(Galaxy.IsNight(new DateTime(2026, 12, 9, 23, 59, 0)));
        var sky = Galaxy.Sky(Marble.Slab());
        Assert.True(sky.Count > 450);
        Assert.Contains(sky, s => s.Bright);
    }

    [Fact]
    public void GoldDustIsForThingsThatFinished()
    {
        IslandRequest K(string key) => new(IslandKind.Notification, 2, key, 5, "t");
        Assert.True(App.FinishedSomething(K("dl:C:\\x.zip")));
        Assert.True(App.FinishedSomething(K("n:timer|Time's up|")));
        Assert.True(App.FinishedSomething(K("n:focus|Focus session complete|Take a 5 min break")));
        Assert.False(App.FinishedSomething(K("n:focus|Break over|")));
        Assert.False(App.FinishedSomething(K("n:WhatsApp|hi|")));
    }

    [Fact]
    public void TheNewEffectsAreOnByDefault()
    {
        var s = new AppSettings();
        Assert.True(s.VeinDance && s.ScreenVeins && s.GoldDust && s.ShapeShift && s.GalaxyNights && s.GoalSounds);
    }
}
