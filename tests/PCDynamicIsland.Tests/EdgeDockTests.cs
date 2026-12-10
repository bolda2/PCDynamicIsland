using System;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

/// <summary>The right-edge dock: the window is flush with the right edge of the work area, the island's middle sits at its share of the height,
/// and nothing leaves the work area.</summary>
public class EdgeDockTests
{
    // a 2560 x 1380 work area; a window 528 x 451 px whose island is centred 225 px below its top
    private static (int X, int Y) Dock(double frac = IslandPlacement.DockFrac, double offY = 0, int wL = 0, int wR = 2560) =>
        IslandPlacement.PlaceDock(wL, 0, wR, 1380, 528, 451, 225, frac, offY);

    [Fact]
    public void TheWindowIsFlushWithTheRightEdgeOfTheWorkArea()
    {
        Assert.Equal(2560 - 528, Dock().X);
        Assert.Equal(2480 - 528, Dock(wR: 2480).X);                  // a taskbar on the right shrinks the work area: the dock stays beside it
    }

    [Fact]
    public void ItWorksOnAMonitorThatDoesNotStartAtZero()
    {
        var (x, _) = IslandPlacement.PlaceDock(2560, 0, 5120, 1380, 528, 451, 225, 0.38, 0);
        Assert.Equal(5120 - 528, x);
    }

    [Fact]
    public void TheIslandsMiddleSitsAtItsShareOfTheHeight()
    {
        var (_, y) = Dock();
        Assert.Equal(Math.Round(1380 * IslandPlacement.DockFrac - 225), y);
    }

    [Fact]
    public void ADraggedOffsetMovesItUpOrDown()
    {
        int y0 = Dock().Y;
        Assert.Equal(y0 + 120, Dock(offY: 120).Y);
        Assert.Equal(y0 - 120, Dock(offY: -120).Y);
    }

    [Fact]
    public void ItNeverLeavesTheWorkArea()
    {
        Assert.Equal(0, Dock(offY: -5000).Y);                        // dragged far above: stops at the top
        Assert.Equal(1380 - 451, Dock(offY: 5000).Y);                // far below: the whole window still fits
        Assert.Equal(0, Dock(frac: -1).Y);
    }

    [Theory]
    [InlineData(IslandPosition.BottomRight, 2560 - 528, 1380 - 451)]
    [InlineData(IslandPosition.BottomLeft, 0, 1380 - 451)]
    [InlineData(IslandPosition.TopRight, 2560 - 528, 0)]
    [InlineData(IslandPosition.TopLeft, 0, 0)]
    public void TheCornerLightWindowIsFlushInTheCorner(IslandPosition p, int x, int y)
    {
        Assert.True(IslandPlacement.IsCorner(p));
        Assert.Equal((x, y), IslandPlacement.PlaceCorner(p, 0, 0, 2560, 1380, 528, 451));
    }

    [Fact]
    public void OnlyTheFourCornersCount()
    {
        Assert.False(IslandPlacement.IsCorner(IslandPosition.BottomCenter));
        Assert.False(IslandPlacement.IsCorner(IslandPosition.TopCenter));
    }

    [Fact]
    public void TheDockBehavesLikeATopRightIslandForTheWindowsThatOpenBesideIt()
    {
        var s = new AppSettings { Position = IslandPosition.BottomLeft, EdgeDock = true };
        Assert.Equal(IslandPosition.TopRight, s.EffectivePosition);
        s.EdgeDock = false;
        Assert.Equal(IslandPosition.BottomLeft, s.EffectivePosition);
    }
}
