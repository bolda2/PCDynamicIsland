using System.Drawing;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

public class TrayIconTests
{
    private static TrayMotion Settled()
    {
        var m = new TrayMotion();
        for (long t = 0; t <= 2000; t += TrayMotion.ShimmerStepMs) m.At(t, TrayState.Normal, -1);   // the hello spark is over
        return m;
    }

    [Fact]
    public void RestsThenTheSparkRunsOnceRoundTheRim()
    {
        var m = Settled();
        var still = m.At(2100, TrayState.Normal, -1);
        Assert.Equal(TrayMood.Rest, still.Mood);
        Assert.InRange(still.WaitMs, 1, TrayMotion.ShimmerEveryMs);
        var spark = m.At(2100 + still.WaitMs + 10, TrayState.Normal, -1);
        Assert.Equal(TrayMood.Shimmer, spark.Mood);
        Assert.Equal(0, spark.Frame);
        Assert.Equal(TrayMotion.ShimmerStepMs, spark.WaitMs);
    }

    [Fact]
    public void AGoalBeatsANotificationAndTheMusic()
    {
        var m = Settled();
        m.Ping(3000);
        m.Goal(3000);
        m.Ping(3100);   // arrives during the goal
        Assert.Equal(TrayMood.Goal, m.At(3200, TrayState.Playing, 0.8).Mood);
        Assert.Equal(TrayMood.Music, m.At(3000 + TrayMotion.GoalMs + 50, TrayState.Playing, 0.8).Mood);
        m.Ping(20000);
        Assert.Equal(TrayMood.Ping, m.At(20100, TrayState.Playing, 0.8).Mood);
    }

    [Fact]
    public void AGameOrTheSettingStopsEverything()
    {
        var m = Settled();
        m.Game = true;
        m.Goal(3000);
        var shot = m.At(3050, TrayState.Playing, 1);
        Assert.Equal(TrayMood.Rest, shot.Mood);
        Assert.Equal(0, shot.WaitMs);
        m.Game = false;
        m.Animate = false;
        m.Ping(4000);
        Assert.Equal(TrayMood.Rest, m.At(4010, TrayState.Normal, -1).Mood);
    }

    [Fact]
    public void ReducedEffectsKeepTheEventsButNotTheAmbientMotion()
    {
        var m = Settled();
        m.Calm = true;
        Assert.Equal(TrayMood.Rest, m.At(30000, TrayState.Playing, 1).Mood);
        m.Goal(31000);
        Assert.Equal(TrayMood.Goal, m.At(31010, TrayState.Normal, -1).Mood);
    }

    [Fact]
    public void LouderBassMakesTallerBars()
    {
        static int Sum(int packed) => (packed & 7) + ((packed >> 3) & 7) + ((packed >> 6) & 7) + ((packed >> 9) & 7);
        var loud = new TrayMotion();
        var quiet = new TrayMotion();
        int a = 0, b = 0;
        for (long t = 0; t < 3000; t += 110) { a += Sum(loud.At(t, TrayState.Playing, 1).Levels); b += Sum(quiet.At(t, TrayState.Playing, 0.05).Levels); }
        Assert.True(a > b * 1.5, $"{a} vs {b}");
    }

    [Fact]
    public void ACriticalBatteryBreathes()
    {
        var m = Settled();
        Assert.NotEqual(m.At(7000, TrayState.Critical, -1).Dimmed, m.At(7700, TrayState.Critical, -1).Dimmed);
    }

    [Fact]
    public void EveryStyleDrawsAtTheRequestedSize()
    {
        foreach (var style in new[] { TrayStyle.Island, TrayStyle.Gem, TrayStyle.Ring })
            foreach (var mood in new[] { TrayMood.Rest, TrayMood.Shimmer, TrayMood.Music, TrayMood.Goal, TrayMood.Ping })
            {
                using Bitmap b = TrayArt.Draw(20, style, mood, 0, TrayArt.Pack(1, 2, 3, 4), Color.Gold, Color.Red);
                Assert.Equal(20, b.Width);
                Assert.True(b.GetPixel(10, 10).A > 0, $"{style} {mood} drew nothing in the middle");
            }
    }
}
