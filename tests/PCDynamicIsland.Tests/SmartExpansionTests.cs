using System.Linq;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

public class SmartExpansionTests
{
    [Fact]
    public void HigherPriorityIsShownAndLowerPriorityIsQueuedNotShownOver()
    {
        Sta.Run(() =>
        {
            var p = new FakePresenter(); var m = new SmartExpansionManager(T.Settings(), p);
            m.Submit(T.Req(IslandKind.Volume, 3, "vol:1"));
            m.Submit(T.Req(IslandKind.Notification, 2, "n:1"));
            Assert.Single(p.Presented);
            Assert.Equal("vol:1", p.Presented[0].Key);
            Assert.Equal(1, m.QueuedCount);                  // the notification waits its turn
        });
    }

    [Fact]
    public void QueuedNotificationIsShownWhenActiveOneFinishes()
    {
        Sta.Run(() =>
        {
            var p = new FakePresenter(); var m = new SmartExpansionManager(T.Settings(), p);
            m.Submit(T.Req(IslandKind.Volume, 3, "vol:1"));
            m.Submit(T.Req(IslandKind.Notification, 2, "n:1"));
            m.OnAutoTimerElapsed();
            Assert.Equal(new[] { "vol:1", "n:1" }, p.Presented.Select(r => r.Key).ToArray());
            Assert.Equal(0, p.CollapseCalls);
            m.OnAutoTimerElapsed();
            Assert.Equal(1, p.CollapseCalls);                // nothing left -> back to compact
        });
    }

    [Fact]
    public void HigherPriorityInterruptsLowerPriority()
    {
        Sta.Run(() =>
        {
            var p = new FakePresenter(); var m = new SmartExpansionManager(T.Settings(), p);
            m.Submit(T.Req(IslandKind.Track, 1, "track:a"));
            m.Submit(T.Req(IslandKind.Volume, 3, "vol:1"));
            Assert.Equal(new[] { "track:a", "vol:1" }, p.Presented.Select(r => r.Key).ToArray());
        });
    }

    [Fact]
    public void VolumeChangesReplaceEachOtherImmediately()
    {
        Sta.Run(() =>
        {
            var p = new FakePresenter(); var m = new SmartExpansionManager(T.Settings(), p);
            m.Submit(T.Req(IslandKind.Volume, 3, "vol:10"));
            m.Submit(T.Req(IslandKind.Volume, 3, "vol:11"));
            Assert.Equal(2, p.Presented.Count);
            Assert.Equal(0, m.QueuedCount);
        });
    }

    [Fact]
    public void DuplicateKeysWithinWindowAreDropped()
    {
        Sta.Run(() =>
        {
            var p = new FakePresenter(); var m = new SmartExpansionManager(T.Settings(), p);
            m.Submit(T.Req(IslandKind.Notification, 2, "n:same"));
            m.Submit(T.Req(IslandKind.Notification, 2, "n:same"));
            m.Submit(T.Req(IslandKind.Notification, 2, "n:same"));
            Assert.Single(p.Presented);
            Assert.Equal(0, m.QueuedCount);
        });
    }

    [Fact]
    public void PinnedIslandSuppressesAutomaticEvents()
    {
        Sta.Run(() =>
        {
            var p = new FakePresenter(); var m = new SmartExpansionManager(T.Settings(), p);
            m.ClickToggle();
            Assert.True(m.IsPinned);
            m.Submit(T.Req(IslandKind.Notification, 2, "n:1"));
            Assert.Empty(p.Presented);
            m.ClickToggle();
            Assert.False(m.IsPinned);
        });
    }

    [Fact]
    public void DisabledSettingsAreRespected()
    {
        Sta.Run(() =>
        {
            var s = T.Settings(); s.VolumeNotifications = false; s.DeviceNotifications = false;
            var p = new FakePresenter(); var m = new SmartExpansionManager(s, p);
            m.Submit(T.Req(IslandKind.Volume, 3, "v")); m.Submit(T.Req(IslandKind.Device, 2, "d"));
            Assert.Empty(p.Presented);
            s.SmartExpansion = false;
            m.Submit(T.Req(IslandKind.Notification, 2, "n"));
            Assert.Empty(p.Presented);
        });
    }

    [Fact]
    public void ShowBypassesSettingsAndPinsWhenAsked()
    {
        Sta.Run(() =>
        {
            var s = T.Settings(); s.SmartExpansion = false;
            var p = new FakePresenter(); var m = new SmartExpansionManager(s, p);
            m.Show(T.Req(IslandKind.Battery, 2, "bat"), false);
            Assert.Single(p.Presented);
            m.Show(null, true);
            Assert.Equal(1, p.MediaCalls); Assert.True(m.IsPinned);
        });
    }
}
