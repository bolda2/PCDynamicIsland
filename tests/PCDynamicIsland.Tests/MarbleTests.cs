using System;
using System.Linq;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

public class MarbleTests
{
    [Fact]
    public void TheSlabIsTheSameStoneEveryTime()
    {
        var a = Marble.Slab(); var b = Marble.Slab();
        Assert.Equal(a.Count, b.Count);
        Assert.Equal(a[0].Core[10], b[0].Core[10]);
        Assert.NotEqual(Marble.Slab(3)[0].Core[10], a[0].Core[10]);      // another seed, another stone
        Assert.True(new AppSettings().MarbleFinish);                       // on by default
    }

    [Fact]
    public void GoldVeinsBranchAndTheWhiteHairlinesStayFaint()
    {
        var s = Marble.Slab();
        Assert.True(s.Count(v => v.Gold) >= 6);                            // three veins and their branches
        Assert.Equal(5, s.Count(v => !v.Gold));
        Assert.All(s.Where(v => !v.Gold), v => Assert.True(v.Alpha < 0.15));
        Assert.All(s, v => Assert.True(v.Core.All(p => double.IsFinite(p.X) && double.IsFinite(p.Y))));
        Assert.All(s, v => Assert.Equal(v.Core.Length, v.Bleed.Length));
    }

    [Fact]
    public void TheRestingPillShowsAGoldVein()
    {
        // the resting pill (84 x 26) is the strip at the top centre of the slab
        double x0 = Marble.Width / 2 - 42, x1 = Marble.Width / 2 + 42;
        Assert.Contains(Marble.Slab(), v => v.Gold && v.Alpha >= 0.6 && v.Core.Any(p => p.X > x0 && p.X < x1 && p.Y > 2 && p.Y < 24));
    }

    [Fact]
    public void DimmingDarkensTheIslandAndNeverMakesItSeeThrough()
    {
        Assert.Equal(1.0, IslandDim.Calm(true, true, false));               // playing: full strength
        Assert.Equal(0.85, IslandDim.Calm(true, false, false));             // paused
        Assert.Equal(0.62, IslandDim.Calm(false, false, false));            // idle
        Assert.Equal(0.0, IslandDim.Veil(1, 1));                            // daytime, playing: no veil
        Assert.Equal(0.15, IslandDim.Veil(1, AdaptivePolicy.NightDim), 3);  // night: a little darker
        Assert.True(IslandDim.Veil(0.62, AdaptivePolicy.NightDim) < 0.55);  // idle at night stays readable
        Assert.Equal(0.7, IslandDim.Veil(0, 0.3));                          // never more than 70% darker
    }

    [Fact]
    public void VeinsTaperToHairThinEnds()
    {
        var v = Marble.Slab()[0];
        int n = v.Core.Length / 2;
        double Across(int i) { var a = v.Core[i]; var b = v.Core[2 * n - 1 - i]; return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)); }
        Assert.True(Across(0) < 0.2);
        Assert.True(Across(n / 2) > 0.7);
    }
}
