using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

/// <summary>The island's small windows (quick note, prediction picker) open on the island's open side and stay on the screen, wherever it sits.</summary>
public class PopupPlacementTests
{
    // a 2560 x 1380 work area; the island pill is 120 x 30
    private static (double Left, double Top) At(IslandPosition p, double w = 320, double h = 60, double gap = 4, double outset = 0)
    {
        bool bottom = IslandPlacement.IsBottom(p);
        int hz = IslandPlacement.Horizontal(p);
        double pl = hz < 0 ? 16 : hz > 0 ? 2560 - 16 - 120 : 1280 - 60, pt = bottom ? 1380 - 14 - 30 : 6;
        return IslandPlacement.Popup(pl, pt, pl + 120, pt + 30, w, h, 0, 0, 2560, 1380, bottom, hz, gap, outset);
    }

    [Fact]
    public void ABottomIslandGetsItsWindowAboveAndATopIslandBelow()
    {
        Assert.True(At(IslandPosition.BottomRight).Top < 1380 - 14 - 30);
        Assert.True(At(IslandPosition.BottomCenter).Top < 1380 - 14 - 30);
        Assert.True(At(IslandPosition.TopCenter).Top >= 6 + 30);
        Assert.True(At(IslandPosition.TopLeft).Top >= 6 + 30);
    }

    [Fact]
    public void TheWindowLinesUpWithTheIslandsEdgeOrItsMiddle()
    {
        var right = At(IslandPosition.BottomRight);                              // right edges line up: 2544 - 320
        Assert.Equal(2560 - 16 - 320, right.Left, 3);
        var left = At(IslandPosition.BottomLeft);                                // left edges line up
        Assert.Equal(16, left.Left, 3);
        var mid = At(IslandPosition.TopCenter);                                  // centred on the pill: 1280 - 160
        Assert.Equal(1280 - 160, mid.Left, 3);
    }

    [Fact]
    public void ItNeverLeavesTheWorkArea()
    {
        // a wide window next to the left edge, centred on a pill that sits at the edge
        var (l, _) = IslandPlacement.Popup(0, 6, 90, 36, 500, 60, 0, 0, 2560, 1380, false, 0, 4);
        Assert.True(l >= 4);
        var (r, _) = IslandPlacement.Popup(2480, 6, 2560, 36, 500, 60, 0, 0, 2560, 1380, false, 0, 4);
        Assert.True(r + 500 <= 2560 - 4 + 0.001);
        // a work area to the left of the main one (negative coordinates)
        var (x, y) = IslandPlacement.Popup(-1900, 1000, -1800, 1030, 320, 60, -1920, 0, 0, 1040, true, -1, 4);
        Assert.InRange(x, -1920 + 4, -320 - 4);
        Assert.InRange(y, 4, 1040 - 60 - 4);
    }

    [Fact]
    public void WithNoRoomOnItsOpenSideItOpensOnTheOther()
    {
        // a bottom island with a very tall window and only 40 pixels above it
        var (_, top) = IslandPlacement.Popup(1000, 40, 1120, 70, 320, 200, 0, 0, 2560, 1380, true, 0, 4);
        Assert.True(top >= 70);
        // a top island with no room below
        var (_, top2) = IslandPlacement.Popup(1000, 1300, 1120, 1330, 320, 200, 0, 0, 2560, 1380, false, 0, 4);
        Assert.True(top2 + 200 <= 1300 + 0.001);
    }

    [Fact]
    public void WithoutAWorkAreaItJustPlacesBesideTheIsland()
    {
        var (l, t) = IslandPlacement.Popup(100, 500, 220, 530, 300, 60, 0, 0, 0, 0, true, 1, -6, 10);
        Assert.Equal(220 - 300 + 10, l, 3);
        Assert.Equal(500 - 60 + 6, t, 3);
    }
}
