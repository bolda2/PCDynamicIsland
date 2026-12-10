using System;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

/// <summary>Budging out of the way: when it steps aside, when it comes back, and that it remembers the place.</summary>
public class SidestepTests
{
    private static readonly DateTime T0 = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
    private static Sidestep.Step Look(Sidestep s, double sec, bool rest = true, bool over = true, bool down = false, bool typing = false, long win = 1) =>
        s.Tick(T0.AddSeconds(sec), rest, over, down, typing, win);

    [Fact]
    public void AClickThroughTheRestingIslandTucksItAway()
    {
        var s = new Sidestep();
        Assert.Equal(Sidestep.Step.None, Look(s, 0));
        Assert.Equal(Sidestep.Step.Tuck, Look(s, 1, down: true));
        Assert.True(s.Tucked); Assert.False(s.Latched);
    }

    [Theory]
    [InlineData(false, true)]      // a card is open: not at rest
    [InlineData(true, false)]      // the mouse is somewhere else
    public void ItStaysPutWhenTheClickIsNotUnderTheRestingIsland(bool rest, bool over)
    {
        var s = new Sidestep();
        Assert.Equal(Sidestep.Step.None, Look(s, 1, rest: rest, over: over, down: true));
        Assert.False(s.Tucked);
    }

    [Fact]
    public void AButtonAlreadyDownWhenTheMouseArrivesIsADragNotAClick()
    {
        var s = new Sidestep();
        Look(s, 0, over: false, down: true);                          // held down somewhere else
        Assert.Equal(Sidestep.Step.None, Look(s, 0.2, over: true, down: true));
        Assert.False(s.Tucked);
    }

    [Fact]
    public void ItComesBackFourSecondsAfterTheLastClick()
    {
        var s = new Sidestep();
        Look(s, 0, down: true); Look(s, 0.1);
        Assert.Equal(Sidestep.Step.None, Look(s, 3.5));
        Assert.Equal(Sidestep.Step.Return, Look(s, 4.2));
        Assert.False(s.Tucked);
    }

    [Fact]
    public void ClickingAndTypingKeepItAway()
    {
        var s = new Sidestep();
        Look(s, 0, down: true); Look(s, 0.1);
        Look(s, 3, typing: true);                                      // typing at second 3 pushes the return to second 7
        Assert.Equal(Sidestep.Step.None, Look(s, 6.5));
        Look(s, 8, down: true); Look(s, 8.1);                          // another click
        Assert.Equal(Sidestep.Step.None, Look(s, 11.5));
        Assert.Equal(Sidestep.Step.Return, Look(s, 12.2));
    }

    [Fact]
    public void ASecondClickInTheSameWindowRemembersThePlaceAndItStaysAway()
    {
        var s = new Sidestep();
        Look(s, 0, down: true); Look(s, 0.1);
        Assert.Equal(Sidestep.Step.Return, Look(s, 5));
        Assert.Equal(Sidestep.Step.Tuck, Look(s, 20, down: true)); Look(s, 20.1);
        Assert.True(s.Latched);
        Assert.Equal(Sidestep.Step.None, Look(s, 40));                 // far longer than four seconds: still away
        Assert.Equal(Sidestep.Step.None, Look(s, 100));
    }

    [Fact]
    public void ALatchedIslandComesBackWhenTheWindowChangesOrWhenTheWorkStops()
    {
        var s = new Sidestep();
        Look(s, 0, down: true); Look(s, 0.1); Look(s, 5);
        Look(s, 10, down: true); Look(s, 10.1);
        Assert.Equal(Sidestep.Step.Return, Look(s, 12, win: 2));      // another window in front
        var t = new Sidestep();
        Look(t, 0, down: true); Look(t, 0.1); Look(t, 5);
        Look(t, 10, down: true); Look(t, 10.1);
        Assert.Equal(Sidestep.Step.None, Look(t, 99));
        Assert.Equal(Sidestep.Step.Return, Look(t, 101));             // 90 quiet seconds
    }

    [Fact]
    public void AClickInAnotherWindowOrLongAfterDoesNotLatch()
    {
        var s = new Sidestep();
        Look(s, 0, down: true); Look(s, 0.1); Look(s, 5);
        Look(s, 20, down: true, win: 2);
        Assert.False(s.Latched);                                       // another window
        var t = new Sidestep();
        Look(t, 0, down: true); Look(t, 0.1); Look(t, 5);
        Look(t, 300, down: true);
        Assert.False(t.Latched);                                       // five minutes later
    }
}
