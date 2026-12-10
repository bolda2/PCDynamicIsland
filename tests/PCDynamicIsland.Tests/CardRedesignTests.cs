using System.Collections.Generic;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

// The battery, network and message cards redrawn: the warning mark, the small line of recent speeds, the app tag on a message.

public class CardRedesignTests
{
    [Fact]
    public void ACriticalBatteryWarnsAndSaysWhatToDo()
    {
        var c = WidgetCards.Battery(new BatterySnapshot(true, 9, false, false, null), "critical");
        Assert.True(c.Warn);
        Assert.Equal("9% · Plug in your charger", c.Subtitle);
    }

    [Fact]
    public void OnlyACriticalChargeThatIsNotBeingChargedWarns()
    {
        Assert.False(WidgetCards.Battery(new BatterySnapshot(true, 64, true, true, null), "plugged").Warn);
        Assert.False(WidgetCards.Battery(new BatterySnapshot(true, 15, false, false, null), "low").Warn);          // low is orange, not critical
        Assert.False(WidgetCards.Battery(new BatterySnapshot(true, 8, true, true, null), "update").Warn);          // plugged in: nothing to worry about
    }

    [Fact]
    public void TheNetworkCardCarriesItsTrailOnlyWhenThereIsOne()
    {
        var s = new NetworkSpeed(2048, 512, true, "Home", "Wi-Fi");
        Assert.Null(WidgetCards.NetSpeed(s).Spark);
        Assert.Null(WidgetCards.NetSpeed(s, new double[] { 1, 2 }).Spark);
        Assert.Equal(new[] { 1.0, 5, 3, 8 }, WidgetCards.NetSpeed(s, new List<double> { 1, 5, 3, 8 }).Spark);
    }

    [Fact]
    public void TheNetworkCardWithItsTrailIsWiderThanWithoutIt()
    {
        string line = "Wi-Fi · Home Wi-Fi · 206 Mbps";
        Assert.True(IslandLayout.WidgetWidth("", line, "", "", true, true) > IslandLayout.WidgetWidth("", line, "", "", true));
    }

    [Fact]
    public void AMessageCanNameItsApp()
    {
        var plain = new IslandRequest(IslandKind.Notification, 2, "n:x", 4, "Omar", "hi");
        Assert.Equal("", plain.Chip);
        Assert.Equal("Telegram", (plain with { Chip = "Telegram" }).Chip);
    }
}
