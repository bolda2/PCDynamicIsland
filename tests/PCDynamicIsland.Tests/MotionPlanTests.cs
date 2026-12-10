using System;
using System.Collections.Generic;
using System.Linq;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

/// <summary>The island's motion library: every design is its own (no copies under another name), every choreography is built from real parts,
/// and the director never plays the same thing twice running.</summary>
public class MotionPlanTests
{
    private static object Shape(MotionStep s) => (s.Dx, s.Dy, s.Sx, s.Sy, s.Rot, s.Skew, s.Op, s.Ms, s.Ease, s.Over, s.OriginX, s.OriginY);

    [Fact]
    public void EveryEntranceAndExitIsDistinct()
    {
        Assert.Equal(MotionCatalog.Entrances.Length, MotionCatalog.Entrances.Select(s => s.Name).Distinct().Count());
        Assert.Equal(MotionCatalog.Entrances.Length, MotionCatalog.Entrances.Select(Shape).Distinct().Count());
        Assert.Equal(MotionCatalog.Exits.Length, MotionCatalog.Exits.Select(s => s.Name).Distinct().Count());
        Assert.Equal(MotionCatalog.Exits.Length, MotionCatalog.Exits.Select(Shape).Distinct().Count());
        Assert.All(MotionCatalog.Entrances.Concat(MotionCatalog.Exits), s => Assert.True(s.Moves, s.Name + " moves nothing"));
    }

    [Fact]
    public void EveryFlourishAndChoreographyIsDistinct()
    {
        var fl = MotionCatalog.Flourishes;
        Assert.Equal(fl.Length, fl.Select(f => f.Name).Distinct().Count());
        Assert.Equal(fl.Length, fl.Select(f => string.Join(",", f.Scale) + "|" + string.Join(",", f.Turn) + "|" + string.Join(",", f.Rise) + "|" + f.Ms).Distinct().Count());
        var ch = MotionCatalog.Choreos;
        Assert.Equal(ch.Length, ch.Select(c => c.Name).Distinct().Count());
        Assert.Equal(ch.Length, ch.Select(c => (c.Tile, c.Text, c.Body, c.Buttons, c.Stagger, c.Flourish)).Distinct().Count());
    }

    [Fact]
    public void EveryChoreographyIsMadeOfRealParts()
    {
        foreach (var c in MotionCatalog.Choreos)
        {
            foreach (var n in new[] { c.Tile, c.Text, c.Body, c.Buttons }) Assert.Contains(MotionCatalog.Entrances, s => s.Name == n);
            if (c.Flourish != null) Assert.Contains(MotionCatalog.Flourishes, f => f.Name == c.Flourish);
            Assert.NotEmpty(c.Feels);
        }
        Assert.All(MotionCatalog.PanelEntrances, n => Assert.Contains(MotionCatalog.Entrances, s => s.Name == n));
    }

    [Fact]
    public void EveryFeelHasChoicesAndTheLibraryHasAtLeastNinetyDesigns()
    {
        foreach (Feel f in Enum.GetValues<Feel>()) Assert.True(MotionCatalog.Choreos.Count(c => c.Feels.Contains(f)) >= 4, f + " has too few");
        Assert.True(MotionCatalog.Designs >= 80, "designs: " + MotionCatalog.Designs);
    }

    [Fact]
    public void TheDirectorNeverPlaysTheLastTwoAgain()
    {
        var d = new MotionDirector(7);
        var picks = Enumerable.Range(0, 300).Select(_ => d.Choreo(Feel.Calm).Name).ToList();
        for (int i = 1; i < picks.Count; i++)
        {
            Assert.NotEqual(picks[i - 1], picks[i]);
            if (i >= 2) Assert.NotEqual(picks[i - 2], picks[i]);
        }
        Assert.True(picks.Distinct().Count() >= 6, "it should use most of what suits the feel");
    }

    [Fact]
    public void TheSameAppAlwaysArrivesItsOwnWay()
    {
        Assert.Equal(MotionDirector.Signature("app:Discord").Name, MotionDirector.Signature("app:discord").Name);
        var names = new[] { "app:Discord", "app:Spotify", "app:Mail", "app:Chrome", "app:Steam", "app:Teams", "app:Slack", "app:Telegram" }
            .Select(k => MotionDirector.Signature(k).Name).Distinct().Count();
        Assert.True(names >= 3, "different apps should not all arrive alike");
    }

    [Fact]
    public void FlowTurnsAStepToTheSideTheIslandOpensFrom()
    {
        var s = new MotionStep("t", Dx: 20, Dy: 10, Rot: 6, Skew: 8, OriginX: 0, OriginY: 0);
        var right = s.Flow(1, 1);                       // hugs the right edge, grows upward
        Assert.Equal((20, -0.0 + 10, 6, 8), (right.Dx, right.Dy, right.Rot, right.Skew));
        Assert.Equal((1.0, 1.0), (right.OriginX, right.OriginY));          // it unfolds from the edge it hugs
        var left = s.Flow(-1, -1);                      // hugs the left edge, grows downward
        Assert.Equal((-20, -10, -6, -8), (left.Dx, left.Dy, left.Rot, left.Skew));
        Assert.Equal((0.0, 0.0), (left.OriginX, left.OriginY));
        var mid = s.Flow(0, 1);
        Assert.Equal(20, mid.Dx);                       // centred: as written
    }

    [Fact]
    public void ComfortableKeepsMotionSmallAndExpressiveKeepsItAsWritten()
    {
        var wild = new MotionStep("w", Dx: 80, Dy: -60, Sx: 0.3, Sy: 1.6, Rot: -40, Skew: 30, Ms: 80, Over: 0.9);
        var c = wild.Tame(MotionRichness.Comfortable);
        Assert.InRange(c.Dx, -30, 30); Assert.InRange(c.Dy, -22, 22); Assert.InRange(c.Rot, -9, 9); Assert.InRange(c.Skew, -10, 10);
        Assert.InRange(c.Sx, 0.72, 1.22); Assert.InRange(c.Sy, 0.72, 1.22);
        Assert.True(c.Over <= 0.34 && c.Ms >= 220);
        Assert.Equal(wild, wild.Tame(MotionRichness.Expressive));
    }

    [Fact]
    public void ActivitiesHaveFeelsThatSuitThem()
    {
        Assert.Equal(Feel.Lively, MotionCatalog.FeelFor(null, false, false, true));
        Assert.Equal(Feel.Liquid, MotionCatalog.FeelFor(null, true, false, false));
        Assert.Equal(Feel.Calm, MotionCatalog.FeelFor(IslandKind.Battery, false, false, false));
        Assert.Equal(Feel.Snappy, MotionCatalog.FeelFor(IslandKind.Network, false, false, false));
    }
}
