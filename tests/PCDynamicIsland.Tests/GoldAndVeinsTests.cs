using System;
using System.Windows.Media;
using PCDynamicIsland.Core;
using PCDynamicIsland.Views;
using Xunit;

namespace PCDynamicIsland.Tests;

public class GoldAndVeinsTests
{
    [Fact]
    public void EveryPulseStartsAndEndsDarkAndNeverOvershoots()
    {
        foreach (var k in Enum.GetValues<VeinPulse>())
        {
            var kf = VeinGlowPlan.Keyframes(k);
            Assert.Equal(0.0, kf[0].Opacity);
            Assert.Equal(0.0, kf[^1].Opacity);
            Assert.All(kf, f => Assert.InRange(f.Opacity, 0.0, 1.0));
            for (int i = 1; i < kf.Count; i++) Assert.True(kf[i].Ms > kf[i - 1].Ms);
            Assert.Equal(kf[^1].Ms, VeinGlowPlan.Duration(k));
        }
    }

    [Fact]
    public void ThePulsesHaveTheirOwnCharacter()
    {
        Assert.True(VeinGlowPlan.Duration(VeinPulse.Flash) < VeinGlowPlan.Duration(VeinPulse.Goal));   // a goal glows the longest
        Assert.Equal(5100.0, VeinGlowPlan.Duration(VeinPulse.Breathe));                                // three breaths of 1.7 s
        Assert.Contains(VeinGlowPlan.Keyframes(VeinPulse.Breathe), f => f.Opacity == 0.9);
        Assert.Contains(VeinGlowPlan.Keyframes(VeinPulse.Sweep), f => f.Opacity == 1.0 && f.Ms >= 1000);  // lit for the whole run of the light
    }

    [Fact]
    public void AGoalLightsTheVeinsInTheTeamColourWithOddKitsFixed()
    {
        Assert.Equal(0xFFC8102Eu, VeinGlowPlan.GoalArgb(0xFFC8102E));                 // red stays red
        Assert.Equal(0xFFF2CE6Bu, VeinGlowPlan.GoalArgb(0xFFF5F5F5));                 // an all-white kit: gold, white light would vanish among the veins
        uint lifted = VeinGlowPlan.GoalArgb(0xFF0A0A0A);                              // a near-black kit is lifted so it shows on the stone
        Assert.True(StatLook.Luma(lifted) > StatLook.Luma(0xFF0A0A0A) + 0.1);
        Assert.Equal(0xFFu, VeinGlowPlan.GoalArgb(0x00C8102E) >> 24);                 // always an opaque colour
    }

    [Fact]
    public void OnlyNeutralTextTurnsGold()
    {
        Assert.True(StatLook.IsNeutral(0xFFFFFFFF));
        Assert.True(StatLook.IsNeutral(0xFFE6D5B0));                                  // champagne
        Assert.True(StatLook.IsNeutral(0xB3FFFFFF));                                  // a dimmed white line
        Assert.True(StatLook.IsNeutral(0xFF9A9AA5));
        Assert.False(StatLook.IsNeutral(0xFF34D399));                                 // a green battery
        Assert.False(StatLook.IsNeutral(0xFFFF9F0A));
        Assert.False(StatLook.IsNeutral(0xFFFF375F));                                 // a live red minute
        Assert.False(StatLook.IsNeutral(0xFF5AC8FA));
        Assert.Same(StatFormat.GoldBrush, StatFormat.NumberBrushOver(0xFFFFFFFF, true));
        Assert.Same(StatFormat.GoldUnit, StatFormat.UnitBrushOver(0xFFE6D5B0, true));
        Assert.Null(StatFormat.NumberBrushOver(0xFF34D399, true));                    // it keeps its green
        Assert.Null(StatFormat.NumberBrushOver(0xFFFFFFFF, false));                   // gold numbers switched off
    }

    [Fact]
    public void TheGoldFoilIsLighterAtTheTopAndFrozen()
    {
        var g = Assert.IsType<LinearGradientBrush>(StatFormat.GoldBrush);
        Assert.True(g.IsFrozen);
        Assert.Equal(3, g.GradientStops.Count);
        static double L(Color c) => StatLook.Luma(0xFF000000u | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B);
        Assert.True(L(g.GradientStops[0].Color) > L(g.GradientStops[2].Color));
        Assert.True(g.EndPoint.Y > g.StartPoint.Y);                                   // top to bottom
        Assert.True(Math.Abs(g.EndPoint.X - g.StartPoint.X) < 1e-6);
    }

    [Fact]
    public void TheLitVeinsAreDrawnOncePerColourAndKept()
    {
        var a = MarbleFinish.VeinLight(0xFFC8102E);
        Assert.Same(a, MarbleFinish.VeinLight(0xFFC8102E));
        Assert.Same(a, MarbleFinish.VeinLight(0x00C8102E));                           // the alpha is ignored: the light is always opaque
        Assert.NotSame(a, MarbleFinish.VeinLight(0xFF25D366));
        Assert.True(a.IsFrozen);
    }

    [Fact]
    public void BothAreOnByDefault()
    {
        var s = new AppSettings();
        Assert.True(s.GoldNumbers);
        Assert.True(s.VeinGlow);
    }
}
