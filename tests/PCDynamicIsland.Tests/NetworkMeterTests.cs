using System;
using System.Linq;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;
using Xunit;

namespace PCDynamicIsland.Tests;

/// <summary>The network speed: worked out from per-adapter 64-bit counters over a short window of real time, shown to three digits.</summary>
public class NetworkMeterTests
{
    private static (string, long, long)[] C(params (string, long, long)[] a) => a;

    [Fact]
    public void ASteadyDownloadReadsItsRateAndAnUploadItsOwn()
    {
        var m = new LiveSpeedMeter();
        double t = 100; long rx = 5_000_000_000, tx = 100;
        m.Update(C(("a", rx, tx)), t);
        (double d, double u) r = (0, 0);
        for (int i = 0; i < 12; i++) { t += 0.25; rx += 2_500_000; tx += 25_000; r = m.Update(C(("a", rx, tx)), t); }       // 10 MB/s down, 100 KB/s up
        Assert.InRange(r.d, 9_900_000, 10_100_000);
        Assert.InRange(r.u, 99_000, 101_000);
    }

    [Fact]
    public void ItFollowsADownloadStartingAndStoppingWithinAWindow()
    {
        var m = new LiveSpeedMeter();
        double t = 0; long rx = 0;
        m.Update(C(("a", rx, 0)), t);
        for (int i = 0; i < 8; i++) { t += 0.25; m.Update(C(("a", rx, 0)), t); }                    // two quiet seconds
        t += 0.25; rx += 2_500_000; var first = m.Update(C(("a", rx, 0)), t);                          // a quarter of a second into a 10 MB/s download
        Assert.InRange(first.Down, 2_000_000, 3_500_000);                                              // not zero, not yet the full speed
        for (int i = 0; i < 4; i++) { t += 0.25; rx += 2_500_000; first = m.Update(C(("a", rx, 0)), t); }
        Assert.InRange(first.Down, 9_800_000, 10_200_000);                                             // a second in: the full speed
        for (int i = 0; i < 5; i++) { t += 0.25; first = m.Update(C(("a", rx, 0)), t); }               // it stops
        Assert.Equal(0, first.Down);
    }

    [Fact]
    public void ACardThatOnlyRefreshesItsCountersOnceASecondStillReadsSteady()
    {
        var m = new LiveSpeedMeter();
        double t = 0; long rx = 0;
        m.Update(C(("a", rx, 0)), t);
        var seen = new System.Collections.Generic.List<double>();
        for (int i = 1; i <= 24; i++)
        {
            t += 0.25;
            if (i % 4 == 0) rx += 4_000_000;                                                            // 4 MB/s, counted in one step every second
            var r = m.Update(C(("a", rx, 0)), t);
            if (i > 8) seen.Add(r.Down);
        }
        Assert.All(seen, v => Assert.InRange(v, 3_000_000, 5_000_000));                                 // never the 0 / 16 MB/s a raw difference would show
    }

    [Fact]
    public void AnAdapterThatAppearsOrGoesNeverMakesASpike()
    {
        var m = new LiveSpeedMeter();
        double t = 0;
        m.Update(C(("eth", 1_000_000, 0)), t);
        for (int i = 0; i < 4; i++) { t += 0.25; m.Update(C(("eth", 1_000_000 + (i + 1) * 250_000L, 0)), t); }       // 1 MB/s
        t += 0.25; var withNew = m.Update(C(("eth", 2_250_000, 0), ("vpn", 40_000_000_000, 5_000_000_000)), t);      // a VPN comes up carrying 40 GB of history
        Assert.InRange(withNew.Down, 0, 1_500_000);
        t += 0.25; var gone = m.Update(C(("eth", 2_500_000, 0)), t);                                                 // and goes again
        Assert.InRange(gone.Down, 0, 1_500_000);
    }

    [Fact]
    public void ACounterThatWentBackIsRebasedNotCounted()
    {
        var m = new LiveSpeedMeter();
        double t = 0;
        m.Update(C(("a", 3_000_000_000, 0)), t);
        for (int i = 0; i < 4; i++) { t += 0.25; m.Update(C(("a", 3_000_000_000 + (i + 1) * 250_000L, 0)), t); }     // 1 MB/s
        t += 0.25; var reset = m.Update(C(("a", 1_000, 0)), t);                                                      // the driver reloaded
        Assert.InRange(reset.Down, 0, 1_100_000);
        for (int i = 0; i < 5; i++) { t += 0.25; reset = m.Update(C(("a", 1_000 + (i + 1) * 250_000L, 0)), t); }
        Assert.InRange(reset.Down, 900_000, 1_100_000);
    }

    [Fact]
    public void ReadingsCloserThanFortyMillisecondsLoseNoBytes()
    {
        var m = new LiveSpeedMeter();
        m.Update(C(("a", 0, 0)), 10.0);
        m.Update(C(("a", 1_000, 0)), 10.01);                                                                         // too soon: the bytes wait for the next reading
        var r = m.Update(C(("a", 3_000, 0)), 10.30);
        Assert.InRange(r.Down, 9_900, 10_100);                                                                       // 3,000 bytes over 0.3 s
    }

    [Fact]
    public void SpeedsAreShownToThreeDigits()
    {
        Assert.Equal("512 B/s", Formatters.SpeedExact(512));
        Assert.Equal(("1.50", "KB/s"), Formatters.SpeedPartsExact(1536));
        Assert.Equal("34.5 KB/s", Formatters.SpeedExact(34.5 * 1024));
        Assert.Equal("340 KB/s", Formatters.SpeedExact(340 * 1024));
        Assert.Equal("1.23 MB/s", Formatters.SpeedExact(1.23 * 1024 * 1024));
        Assert.Equal("12.3 MB/s", Formatters.SpeedExact(12.34 * 1024 * 1024));
        Assert.Equal("123 MB/s", Formatters.SpeedExact(123.4 * 1024 * 1024));
        Assert.Equal("1.00 KB/s", Formatters.SpeedExact(1023.8));                                                    // not "1024 B/s"
        Assert.Equal("1.00 MB/s", Formatters.SpeedExact(1023.7 * 1024));
        Assert.Equal("0 B/s", Formatters.SpeedExact(double.NaN));
        Assert.Equal("0", Formatters.SpeedShortExact(0));
        Assert.Equal("900B", Formatters.SpeedShortExact(900));
        Assert.Equal("340K", Formatters.SpeedShortExact(340 * 1024));
        Assert.Equal("1.23M", Formatters.SpeedShortExact(1.23 * 1024 * 1024));
        Assert.Equal("12.3M", Formatters.SpeedShortExact(12.3 * 1024 * 1024));
        Assert.Equal("123M", Formatters.SpeedShortExact(123.4 * 1024 * 1024));
    }

    [Fact]
    public void TheLineSpeedIsQuotedInBitsLikeAnInternetPlan()
    {
        Assert.Equal("100 Mbps", Formatters.LineSpeed(12_500_000));
        Assert.Equal("12.0 Mbps", Formatters.LineSpeed(1_500_000));
        Assert.Equal("1.00 Mbps", Formatters.LineSpeed(125_000));
        Assert.Equal("100 kbps", Formatters.LineSpeed(12_500));
        Assert.Equal("1.00 Gbps", Formatters.LineSpeed(125_000_000));
    }

    [Theory]
    [InlineData("vEthernet (Default Switch)", "Hyper-V Virtual Ethernet Adapter", true)]
    [InlineData("Local Area Connection", "TAP-Windows Adapter V9", true)]
    [InlineData("Wi-Fi 2", "Microsoft Wi-Fi Direct Virtual Adapter #2", true)]
    [InlineData("Bluetooth Network Connection", "Bluetooth Device (Personal Area Network)", true)]
    [InlineData("WireGuard", "WireGuard Tunnel", true)]
    [InlineData("Ethernet 2", "Realtek PCIe GbE Family Controller #2", false)]
    [InlineData("Wi-Fi", "Intel(R) Wi-Fi 6 AX201 160MHz", false)]
    [InlineData("Ethernet 3", "Remote NDIS based Internet Sharing Device", false)]
    public void SoftwareAdaptersAreNotCountedTwice(string name, string description, bool virtualAdapter) =>
        Assert.Equal(virtualAdapter, NetworkModule.LooksVirtual(name, description));
}
