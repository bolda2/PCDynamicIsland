using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

// Pure-logic tests only (no WPF/WinRT/HID access), so this file is also compiled by tools/logic-check on Linux.
// Byte layouts and JSON shapes below are SYNTHETIC samples written from the documented formats, not captures from real hardware.

public class DeviceBatteryRegistryTests
{
    private static DeviceBatteryReading Mouse(string id, string name, int? pct, string src = "HID++", bool conn = true, bool? chg = null) =>
        new(id, name, DeviceKind.Mouse, conn, pct, chg, Source: src);
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void SameDeviceMatchesByNormalizedNameContainment()
    {
        Assert.True(DeviceBatteryRegistry.SameDevice("G305", "G305 LIGHTSPEED Wireless Gaming Mouse"));
        Assert.True(DeviceBatteryRegistry.SameDevice("G-305", "g305"));
        Assert.False(DeviceBatteryRegistry.SameDevice("G305", "MX Master 3"));
        Assert.False(DeviceBatteryRegistry.SameDevice("", ""));
        Assert.False(DeviceBatteryRegistry.SameDevice("ab", "abc"));
    }

    [Fact]
    public void DuplicateDescriptionsFromTwoProvidersBecomeOneDeviceWithBestSource()
    {
        var reg = new DeviceBatteryRegistry();
        var list = reg.Apply(new[] { Mouse("ghub:1", "G305 LIGHTSPEED Wireless Gaming Mouse", 80, "G HUB"), Mouse("hid:1", "G305", 82, "HID++") }, T0);
        var one = Assert.Single(list);
        Assert.Equal(82, one.Percent);
        Assert.Equal("HID++", one.Source);
    }

    [Fact]
    public void MissingLevelIsFilledFromAnotherSourceButNeverInvented()
    {
        var merged = DeviceBatteryRegistry.Merge(new[] { Mouse("hid:1", "G305", null, "HID++"), Mouse("ghub:1", "G305", 64, "G HUB") });
        var one = Assert.Single(merged);
        Assert.Equal(64, one.Percent);
        var none = DeviceBatteryRegistry.Merge(new[] { Mouse("hid:1", "G305", null, "HID++") });
        Assert.Null(Assert.Single(none).Percent);
    }

    [Fact]
    public void MissingDeviceBecomesDisconnectedWithoutAPercentThenIsForgotten()
    {
        var reg = new DeviceBatteryRegistry(TimeSpan.FromMinutes(10));
        reg.Apply(new[] { Mouse("m1", "G305", 55) }, T0);
        var gone = Assert.Single(reg.Apply(Array.Empty<DeviceBatteryReading>(), T0.AddMinutes(1)));
        Assert.False(gone.Connected);
        Assert.Null(gone.Percent);
        Assert.False(gone.Available);
        Assert.Empty(reg.Apply(Array.Empty<DeviceBatteryReading>(), T0.AddMinutes(12)));
    }

    [Fact]
    public void ReconnectKeepsTheOriginalIdEvenIfAnotherProviderAnswers()
    {
        var reg = new DeviceBatteryRegistry();
        reg.Apply(new[] { Mouse("hid:7", "G305", 40) }, T0);
        reg.Apply(Array.Empty<DeviceBatteryReading>(), T0.AddMinutes(1));
        var back = Assert.Single(reg.Apply(new[] { Mouse("ghub:9", "G305 LIGHTSPEED", 38, "G HUB") }, T0.AddMinutes(2)));
        Assert.Equal("hid:7", back.Id);
        Assert.True(back.Connected);
        Assert.Equal(38, back.Percent);
    }

    [Fact]
    public void ConnectedDevicesSortFirst()
    {
        var reg = new DeviceBatteryRegistry();
        reg.Apply(new[] { Mouse("a", "Aaa mouse", 10), Mouse("b", "Bbb mouse", 20) }, T0);
        var list = reg.Apply(new[] { Mouse("b", "Bbb mouse", 20) }, T0.AddMinutes(1));
        Assert.Equal("Bbb mouse", list[0].Name);
        Assert.False(list[1].Connected);
    }

    [Fact]
    public void WarningLevelUsesWeakestEarbudAndIgnoresTheCase()
    {
        var d = new DeviceBatteryReading("h", "Buds", DeviceKind.Headset, true, null, null, LeftPercent: 40, RightPercent: 15, CasePercent: 5);
        Assert.Equal(15, d.WarningLevel);
        var only = d with { RightPercent = null };
        Assert.Equal(40, only.WarningLevel);
        var caseOnly = new DeviceBatteryReading("h", "Buds", DeviceKind.Headset, true, null, null, CasePercent: 5);
        Assert.True(caseOnly.HasLevel);
        Assert.Null(caseOnly.WarningLevel);
    }
}

public class DeviceBatteryTrackerTests
{
    private static DeviceBatteryReading Dev(string id, int? pct, bool conn = true, bool? chg = null, DeviceKind k = DeviceKind.Mouse) =>
        new(id, "Dev " + id, k, conn, pct, chg);

    [Fact]
    public void LowFiresOncePerDischargeAndRearmsAboveThresholdPlusFive()
    {
        var t = new DeviceBatteryTracker();
        Assert.Empty(t.Update(new[] { Dev("m", 50) }, 15));
        Assert.Equal(DeviceAlertType.Low, Assert.Single(t.Update(new[] { Dev("m", 14) }, 15)).Type);
        Assert.Empty(t.Update(new[] { Dev("m", 13) }, 15));
        Assert.Empty(t.Update(new[] { Dev("m", 18) }, 15));      // 18 <= 20: still inside the hysteresis band
        Assert.Empty(t.Update(new[] { Dev("m", 14) }, 15));      // so no second warning
        Assert.Empty(t.Update(new[] { Dev("m", 30) }, 15));      // rises above 20 -> re-armed
        Assert.Equal(DeviceAlertType.Low, Assert.Single(t.Update(new[] { Dev("m", 15) }, 15)).Type);
    }

    [Fact]
    public void LowAtStartupIsReportedOnceButChargingDeviceIsNot()
    {
        var t = new DeviceBatteryTracker();
        Assert.Single(t.Update(new[] { Dev("m", 9) }, 15));
        var t2 = new DeviceBatteryTracker();
        Assert.Empty(t2.Update(new[] { Dev("m", 9, chg: true) }, 15));
    }

    [Fact]
    public void ConnectionEventsOnlyAfterTheDeviceHasBeenSeen()
    {
        var t = new DeviceBatteryTracker();
        Assert.Empty(t.Update(new[] { Dev("h", 70, k: DeviceKind.Headset) }, 20));                       // startup: silent
        Assert.Equal(DeviceAlertType.Disconnected, Assert.Single(t.Update(new[] { Dev("h", null, false, k: DeviceKind.Headset) }, 20)).Type);
        Assert.Empty(t.Update(new[] { Dev("h", null, false, k: DeviceKind.Headset) }, 20));              // no repeat
        Assert.Equal(DeviceAlertType.Connected, Assert.Single(t.Update(new[] { Dev("h", 69, true, k: DeviceKind.Headset) }, 20)).Type);
    }

    [Fact]
    public void ReconnectingLowDeviceDoesNotReWarnUntilItRecovers()
    {
        var t = new DeviceBatteryTracker();
        t.Update(new[] { Dev("m", 10) }, 15);                                        // warned
        t.Update(new[] { Dev("m", null, false) }, 15);                               // disconnected
        var back = t.Update(new[] { Dev("m", 9) }, 15);                              // reconnected, still low
        Assert.Equal(DeviceAlertType.Connected, Assert.Single(back).Type);           // only the connect event, not a second "low"
    }

    [Fact]
    public void DeviceWithoutLevelNeverWarns()
    {
        var t = new DeviceBatteryTracker();
        Assert.Empty(t.Update(new[] { Dev("m", null) }, 15));
        Assert.Empty(t.Update(new[] { Dev("m", null) }, 15));
    }

    [Fact]
    public void ThresholdIsClampedToSaneRange()
    {
        var t = new DeviceBatteryTracker();
        Assert.Empty(t.Update(new[] { Dev("m", 6) }, 1));    // 1 -> 5, 6 > 5
        Assert.Single(t.Update(new[] { Dev("m", 5) }, 1));
    }

    [Fact]
    public void EarbudLowUsesTheWeakerSide()
    {
        var t = new DeviceBatteryTracker();
        var buds = new DeviceBatteryReading("b", "Buds", DeviceKind.Headset, true, null, null, LeftPercent: 80, RightPercent: 12, CasePercent: 100);
        Assert.Equal(DeviceAlertType.Low, Assert.Single(t.Update(new[] { buds }, 20)).Type);
    }
}

public class HidppProtocolTests
{
    [Fact]
    public void RequestFrameLayoutIsLongReportWithSoftwareId()
    {
        var f = HidppProtocol.BuildGetFeature(1, 0x1004);
        Assert.Equal(20, f.Length);
        Assert.Equal((byte)0x11, f[0]);
        Assert.Equal((byte)1, f[1]);
        Assert.Equal((byte)0x00, f[2]);
        Assert.Equal((byte)0x0A, f[3]);          // function 0, software id 0xA
        Assert.Equal((byte)0x10, f[4]);
        Assert.Equal((byte)0x04, f[5]);
        var ping = HidppProtocol.BuildPing(0xFF);
        Assert.Equal((byte)0x1A, ping[3]);        // function 1
        Assert.Equal((byte)0x5A, ping[6]);
    }

    [Fact]
    public void ResponseAndErrorMatching()
    {
        var resp = new byte[20]; resp[0] = 0x11; resp[1] = 2; resp[2] = 9; resp[3] = 0x1A;
        Assert.True(HidppProtocol.IsResponseTo(resp, 2, 9, 1));
        Assert.False(HidppProtocol.IsResponseTo(resp, 2, 9, 0));
        Assert.False(HidppProtocol.IsResponseTo(resp, 3, 9, 1));
        var err = new byte[20]; err[0] = 0x11; err[1] = 2; err[2] = 0xFF; err[3] = 9; err[4] = 0x1A; err[5] = 5;
        Assert.True(HidppProtocol.IsError(err, 2, 9, 1));
        Assert.False(HidppProtocol.IsError(err, 2, 8, 1));
    }

    [Fact]
    public void FeatureIndexZeroMeansUnsupported()
    {
        var r = new byte[20]; r[0] = 0x11; r[4] = 0;
        Assert.Null(HidppProtocol.ParseFeatureIndex(r));
        r[4] = 6;
        Assert.Equal((byte)6, HidppProtocol.ParseFeatureIndex(r) ?? 0);
    }

    [Fact]
    public void BatteryStatusFeatureGivesPercentAndChargingState()
    {
        var r = new byte[20]; r[4] = 73; r[5] = 50; r[6] = 0;
        var b = HidppProtocol.ParseBatteryStatus(r)!;
        Assert.Equal(73, b.Percent ?? -1);
        Assert.Equal(false, b.Charging);
        r[6] = 1;
        Assert.Equal(true, HidppProtocol.ParseBatteryStatus(r)!.Charging);
        r[4] = 200;
        Assert.Null(HidppProtocol.ParseBatteryStatus(r));
    }

    [Fact]
    public void VoltageFeatureNeverProducesAPercentage()
    {
        var r = new byte[20]; r[4] = 0x0F; r[5] = 0x5A;     // 3930 mV
        var b = HidppProtocol.ParseBatteryVoltage(r)!;
        Assert.Null(b.Percent);
        Assert.Equal(3930, b.Millivolts ?? 0);
        Assert.Contains("3.93 V", HidppProtocol.DescribeWithoutPercent(b));
        r[4] = 0x00; r[5] = 0x10;                            // 16 mV: implausible
        Assert.Null(HidppProtocol.ParseBatteryVoltage(r));
    }

    [Fact]
    public void UnifiedBatteryUsesPercentOnlyWhenTheDeviceSupportsIt()
    {
        var caps = new byte[20]; caps[5] = 0x02;
        Assert.True(HidppProtocol.UnifiedSupportsStateOfCharge(caps));
        Assert.False(HidppProtocol.UnifiedSupportsStateOfCharge(new byte[20]));
        var r = new byte[20]; r[4] = 91; r[5] = 0x04; r[6] = 1;
        var withSoc = HidppProtocol.ParseUnifiedBattery(r, true)!;
        Assert.Equal(91, withSoc.Percent ?? -1);
        Assert.Equal(true, withSoc.Charging);
        var coarse = HidppProtocol.ParseUnifiedBattery(r, false)!;
        Assert.Null(coarse.Percent);
        Assert.Equal("Good", coarse.Level);
        Assert.Contains("Good", HidppProtocol.DescribeWithoutPercent(coarse));
    }
}

public class GHubParserTests
{
    [Fact]
    public void RequestFrameIsValidJsonWithIdVerbAndPath()
    {
        using var doc = JsonDocument.Parse(GHubParser.BuildRequest("m1", "/devices/list"));
        Assert.Equal("m1", doc.RootElement.GetProperty("msgId").GetString());
        Assert.Equal("GET", doc.RootElement.GetProperty("verb").GetString());
        Assert.Equal("/devices/list", doc.RootElement.GetProperty("path").GetString());
    }

    [Fact]
    public void ResponseMatchingUsesMsgIdThenPathAndIgnoresGarbage()
    {
        Assert.True(GHubParser.IsResponseTo("{\"msgId\":\"m1\",\"path\":\"/x\"}", "m1", "/devices/list"));
        Assert.False(GHubParser.IsResponseTo("{\"msgId\":\"other\",\"path\":\"/devices/list\"}", "m1", "/devices/list"));
        Assert.True(GHubParser.IsResponseTo("{\"path\":\"/DEVICES/list\"}", "m1", "/devices/list"));
        Assert.False(GHubParser.IsResponseTo("{\"verb\":\"BROADCAST\"}", "m1", "/devices/list"));
        Assert.False(GHubParser.IsResponseTo("not json", "m1", "/devices/list"));
    }

    [Fact]
    public void DeviceListIsParsedAndMiceAreRecognised()
    {
        const string json = "{\"msgId\":\"1\",\"result\":\"SUCCESS\",\"payload\":{\"deviceInfos\":[{\"id\":\"dev00000001\",\"displayName\":\"G305\",\"deviceType\":\"MOUSE\"},{\"id\":\"dev00000002\",\"deviceModel\":\"g733\",\"deviceType\":\"HEADSET\"},{\"displayName\":\"no id\"}]}}";
        var list = GHubParser.ParseDeviceList(json);
        Assert.Equal(2, list.Count);
        Assert.True(GHubParser.IsMouse(list[0]));
        Assert.False(GHubParser.IsMouse(list[1]));
        Assert.Equal("g733", list[1].Name);
        Assert.Empty(GHubParser.ParseDeviceList("not json"));
    }

    [Fact]
    public void BatteryPayloadVariantsAreHandledAndBadOnesRejected()
    {
        var a = GHubParser.ParseBattery("{\"result\":\"SUCCESS\",\"payload\":{\"percentage\":64,\"charging\":false}}")!;
        Assert.Equal(64, a.Percent ?? -1);
        Assert.Equal(false, a.Charging);
        var b = GHubParser.ParseBattery("{\"payload\":{\"percent\":12,\"state\":\"CHARGING\"}}")!;
        Assert.Equal(true, b.Charging);
        var c = GHubParser.ParseBattery("{\"payload\":{\"percent\":12,\"state\":\"DISCHARGING\"}}")!;
        Assert.Equal(false, c.Charging);
        Assert.Null(GHubParser.ParseBattery("{\"result\":\"NOT_FOUND\",\"payload\":{\"percentage\":50}}"));
        Assert.Null(GHubParser.ParseBattery("{\"payload\":{\"percentage\":500}}"));
        Assert.Null(GHubParser.ParseBattery("garbage"));
    }
}

public class BluetoothClassifierTests
{
    [Fact]
    public void ClassOfDeviceSeparatesMiceFromKeyboardsAndHeadsets()
    {
        // Peripheral (major 5): minor bits 6-7 = 10 -> pointing device (mouse) => CoD 0x002580
        Assert.Equal(DeviceKind.Mouse, BluetoothClassifier.FromClassOfDevice(0x002580));
        Assert.Equal(DeviceKind.Mouse, BluetoothClassifier.FromClassOfDevice(0x0025C0));   // combo keyboard + pointing
        Assert.Null(BluetoothClassifier.FromClassOfDevice(0x002540));                      // keyboard only
        // Audio/Video (major 4): headphones minor 6 => 0x240418; hands-free minor 2 => 0x240408
        Assert.Equal(DeviceKind.Headset, BluetoothClassifier.FromClassOfDevice(0x240418));
        Assert.Equal(DeviceKind.Headset, BluetoothClassifier.FromClassOfDevice(0x240408));
        Assert.Null(BluetoothClassifier.FromClassOfDevice(0x240414));                      // loudspeaker (minor 5)
        Assert.Null(BluetoothClassifier.FromClassOfDevice(0x5A020C));                      // phone
    }

    [Fact]
    public void LeAppearanceMapsMouseAndWearableAudio()
    {
        Assert.Equal(DeviceKind.Mouse, BluetoothClassifier.FromAppearance(0x03C2));        // HID, sub 2
        Assert.Null(BluetoothClassifier.FromAppearance(0x03C1));                           // HID keyboard
        Assert.Equal(DeviceKind.Headset, BluetoothClassifier.FromAppearance(0x0841));      // wearable audio, earbud
        Assert.Equal(DeviceKind.Headset, BluetoothClassifier.FromAppearance(0x0843));      // headphones
        Assert.Null(BluetoothClassifier.FromAppearance(0x0040));                           // phone
    }

    [Fact]
    public void ValidPercentRejectsOutOfRangeAndWrongTypes()
    {
        Assert.Equal(85, BluetoothClassifier.ValidPercent((byte)85) ?? -1);
        Assert.Equal(100, BluetoothClassifier.ValidPercent(100) ?? -1);
        Assert.Null(BluetoothClassifier.ValidPercent(101));
        Assert.Null(BluetoothClassifier.ValidPercent(-1));
        Assert.Null(BluetoothClassifier.ValidPercent("85"));
        Assert.Null(BluetoothClassifier.ValidPercent(null));
    }
}

public class DeviceCardTests
{
    [Fact]
    public void EmptyListSaysNothingWasFoundAndInventsNoLevel()
    {
        var c = DeviceCards.Card(DeviceKind.Mouse, Array.Empty<DeviceBatteryReading>(), 15);
        Assert.Equal(IslandKind.MouseBattery, c.Kind);
        Assert.True(c.Progress < 0);
        Assert.Contains("No wireless mouse", c.Title);
    }

    [Fact]
    public void SingleMouseShowsPercentChargingAndProgress()
    {
        var m = new DeviceBatteryReading("m", "G305", DeviceKind.Mouse, true, 72, true, Source: "HID++");
        var c = DeviceCards.Card(DeviceKind.Mouse, new[] { m }, 15);
        Assert.Contains("72%", c.Title);
        Assert.Contains("Charging", c.Subtitle);
        Assert.Equal(0.72, c.Progress, 3);
        Assert.Equal(WidgetCards.BatteryGlyph(72, true), c.Glyph);
    }

    [Fact]
    public void VoltageOnlyMouseShowsNoPercentAndNoBar()
    {
        var m = new DeviceBatteryReading("m", "G305", DeviceKind.Mouse, true, null, null, Source: "HID++", Detail: "Battery voltage 3.93 V (this feature reports no percentage)");
        var c = DeviceCards.Card(DeviceKind.Mouse, new[] { m }, 15);
        Assert.False(c.Title.Contains("%"));
        Assert.True(c.Progress < 0);
        Assert.Contains("3.93 V", c.Subtitle);
    }

    [Fact]
    public void DisconnectedDeviceShowsNoLevel()
    {
        var m = new DeviceBatteryReading("h", "Buds", DeviceKind.Headset, false, null, null);
        var c = DeviceCards.Card(DeviceKind.Headset, new[] { m }, 20);
        Assert.Equal("Disconnected", c.Subtitle);
        Assert.True(c.Progress < 0);
    }

    [Fact]
    public void EarbudsShowLeftRightAndCaseSeparately()
    {
        var b = new DeviceBatteryReading("b", "Buds", DeviceKind.Headset, true, null, null, LeftPercent: 80, RightPercent: 76, CasePercent: 90, Source: "Windows");
        var c = DeviceCards.Card(DeviceKind.Headset, new[] { b }, 20);
        Assert.Contains("L 80%", c.Subtitle);
        Assert.Contains("R 76%", c.Subtitle);
        Assert.Contains("Case 90%", c.Subtitle);
        Assert.Equal(0.76, c.Progress, 3);
    }

    [Fact]
    public void LowestDeviceIsTheHeadlineAndAllAreListed()
    {
        var a = new DeviceBatteryReading("a", "Mouse A", DeviceKind.Mouse, true, 80, false);
        var b = new DeviceBatteryReading("b", "Mouse B", DeviceKind.Mouse, true, 11, false);
        var x = new DeviceBatteryReading("c", "Mouse C", DeviceKind.Mouse, false, null, null);
        var c = DeviceCards.Card(DeviceKind.Mouse, new[] { a, b, x }, 15);
        Assert.Contains("Mouse B", c.Title);
        Assert.Contains("Mouse A", c.Body);
        Assert.Contains("Mouse C", c.Body);
        Assert.Contains("disconnected", c.Body);
        Assert.True(c.Expandable);
    }

    [Fact]
    public void AlertsCarryTheRightTextAndStableKeys()
    {
        var m = new DeviceBatteryReading("m", "G305", DeviceKind.Mouse, true, 9, false);
        var low = DeviceCards.Alert(new DeviceBatteryAlert(DeviceAlertType.Low, m));
        Assert.Contains("battery low", low.Title);
        Assert.Equal(3, low.Priority);
        Assert.Equal(low.Key, DeviceCards.Alert(new DeviceBatteryAlert(DeviceAlertType.Low, m)).Key);
        var gone = DeviceCards.Alert(new DeviceBatteryAlert(DeviceAlertType.Disconnected, m with { Connected = false, Percent = null }));
        Assert.Contains("disconnected", gone.Title);
        Assert.Equal(IslandKind.MouseBattery, gone.Kind);
    }

    [Fact]
    public void TintFollowsLevels()
    {
        Assert.Equal(DeviceCards.Tint(5, 15), DeviceCards.Tint(10, 15));
        Assert.False(DeviceCards.Tint(50, 15).Equals(DeviceCards.Tint(5, 15)));
        Assert.False(DeviceCards.Tint(14, 15).Equals(DeviceCards.Tint(50, 15)));
    }
}


public class BluetoothScanLogicTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid();
    private static IReadOnlyDictionary<Guid, object?> Bat(params (Guid, object?)[] x) => x.ToDictionary(t => t.Item1, t => t.Item2);

    [Fact]
    public void ConnectedClassifiedDevicesGetTheirRealBatteryValue()
    {
        var r = BluetoothScanLogic.Build(new[]
        {
            new BtPaired("0001", "WH-1000XM4", A, DeviceKind.Headset, true, false),
            new BtPaired("0002", "MX Anywhere", B, DeviceKind.Mouse, true, true),
        }, Bat((A, (byte)80), (B, (byte)55)));
        Assert.Equal(2, r.Count);
        Assert.Equal(80, r.Single(x => x.Kind == DeviceKind.Headset).Percent);
        Assert.Equal(55, r.Single(x => x.Kind == DeviceKind.Mouse).Percent);
        foreach (var x in r) { Assert.Equal("Windows", x.Source); Assert.Null(x.Charging); }
    }

    [Fact]
    public void DisconnectedOrUnclassifiedDevicesAreSkipped()
    {
        var r = BluetoothScanLogic.Build(new[]
        {
            new BtPaired("1", "Off headset", A, DeviceKind.Headset, false, false),
            new BtPaired("2", "Keyboard", B, null, true, false),
        }, Bat((A, (byte)50), (B, (byte)50)));
        Assert.Empty(r);
    }

    [Fact]
    public void MissingOrInvalidBatteryMeansNotReportedNeverEstimated()
    {
        var r = BluetoothScanLogic.Build(new[]
        {
            new BtPaired("1", "Buds", A, DeviceKind.Headset, true, false),
            new BtPaired("2", "Mouse", B, DeviceKind.Mouse, true, false),
            new BtPaired("3", "Other mouse", C, DeviceKind.Mouse, true, false),
        }, Bat((B, (byte)250)));
        foreach (var x in r) { Assert.Null(x.Percent); Assert.False(x.Available); Assert.True(x.Detail.Length > 0); }
    }

    [Fact]
    public void DualModeDeviceAppearsOnceAndKeepsTheClassicDescription()
    {
        var r = BluetoothScanLogic.Build(new[]
        {
            new BtPaired("LE", "Buds LE", A, DeviceKind.Headset, true, true),
            new BtPaired("CL", "Buds", A, DeviceKind.Headset, true, false),
        }, Bat((A, 42)));
        var only = Assert.Single(r);
        Assert.Equal("bt:CL", only.Id);
        Assert.Equal(42, only.Percent);
    }

    [Fact]
    public void EmptyNameGetsAGenericLabel()
    {
        var r = BluetoothScanLogic.Build(new[] { new BtPaired("9", " ", Guid.Empty, DeviceKind.Mouse, true, false) }, Bat());
        Assert.Equal("Bluetooth mouse", Assert.Single(r).Name);
    }
}


public class DeviceBatteryModuleBaseTests
{
    private sealed class Fake : PCDynamicIsland.Modules.DeviceBatteryModuleBase
    {
        public readonly Queue<List<DeviceBatteryReading>> Scans = new();
        public int ScanCount;
        public override string Name => "fake";
        protected override DeviceKind Kind => DeviceKind.Mouse;
        protected override bool WidgetOn(AppSettings s) => s.MouseBatteryWidget;
        protected override bool NotificationsOn(AppSettings s) => s.MouseBatteryNotifications;
        protected override int LowPercent(AppSettings s) => s.MouseLowPercent;
        protected override System.Threading.Tasks.Task<List<DeviceBatteryReading>> ScanProvidersAsync(AppSettings s)
        {
            ScanCount++;
            return System.Threading.Tasks.Task.FromResult(Scans.Count > 0 ? Scans.Dequeue() : new List<DeviceBatteryReading>());
        }
    }

    private static List<DeviceBatteryReading> One(int? pct, bool conn = true) =>
        new() { new DeviceBatteryReading("hid:1", "G305", DeviceKind.Mouse, conn, pct, null, Source: "HID++") };

    private static (Fake m, List<DeviceBatteriesChanged> changed, List<DeviceBatteryAlerted> alerts, AppSettings s) Make()
    {
        var bus = new EventBus();
        var s = new AppSettings();
        var m = new Fake();
        var changed = new List<DeviceBatteriesChanged>();
        var alerts = new List<DeviceBatteryAlerted>();
        bus.Subscribe<DeviceBatteriesChanged>(c => changed.Add(c));
        bus.Subscribe<DeviceBatteryAlerted>(a => alerts.Add(a));
        m.InitForTest(new IslandContext(bus, s, null!));
        return (m, changed, alerts, s);
    }

    [Fact]
    public void PublishesOnlyWhenTheDeviceListChanges()
    {
        var (m, changed, _, _) = Make();
        m.Scans.Enqueue(One(80)); m.Scans.Enqueue(One(80)); m.Scans.Enqueue(One(79));
        m.RunOnceForTest().GetAwaiter().GetResult();
        m.RunOnceForTest().GetAwaiter().GetResult();
        Assert.Equal(1, changed.Count);
        m.RunOnceForTest().GetAwaiter().GetResult();
        Assert.Equal(2, changed.Count);
        Assert.Equal(79, m.Latest[0].Percent);
        m.Dispose();
    }

    [Fact]
    public void LowBatteryAlertFiresOnceAndOnlyWithNotificationsOn()
    {
        var (m, _, alerts, s) = Make();
        m.Scans.Enqueue(One(14)); m.Scans.Enqueue(One(13));
        m.RunOnceForTest().GetAwaiter().GetResult();
        m.RunOnceForTest().GetAwaiter().GetResult();
        Assert.Equal(1, alerts.Count);
        Assert.Equal(DeviceAlertType.Low, alerts[0].Alert.Type);

        var (m2, _, alerts2, s2) = Make();
        s2.MouseBatteryNotifications = false;
        m2.Scans.Enqueue(One(5));
        m2.RunOnceForTest().GetAwaiter().GetResult();
        Assert.Equal(0, alerts2.Count);
        m.Dispose(); m2.Dispose();
    }

    [Fact]
    public void DeviceThatVanishesBecomesDisconnectedAndAlertsAndNeverKeepsAStaleLevel()
    {
        var (m, changed, alerts, _) = Make();
        m.Scans.Enqueue(One(60)); m.Scans.Enqueue(new List<DeviceBatteryReading>());
        m.RunOnceForTest().GetAwaiter().GetResult();
        m.RunOnceForTest().GetAwaiter().GetResult();
        Assert.False(m.Latest[0].Connected);
        Assert.Null(m.Latest[0].Percent);
        Assert.Equal(DeviceAlertType.Disconnected, alerts[alerts.Count - 1].Alert.Type);
        m.Scans.Enqueue(One(58));
        m.RunOnceForTest().GetAwaiter().GetResult();
        Assert.True(m.Latest[0].Connected);
        Assert.Equal(DeviceAlertType.Connected, alerts[alerts.Count - 1].Alert.Type);
        m.Dispose();
    }

    [Fact]
    public void WidgetOffMeansNoScanAtAll()
    {
        var (m, changed, _, s) = Make();
        s.MouseBatteryWidget = false;
        m.Scans.Enqueue(One(50));
        m.RunOnceForTest().GetAwaiter().GetResult();
        Assert.Equal(0, m.ScanCount);
        Assert.Equal(0, changed.Count);
        m.Dispose();
    }
}


public class DeviceCardsCheckingTests
{
    [Fact]
    public void CheckingCardNeverShowsALevel()
    {
        var c = DeviceCards.Checking(DeviceKind.Mouse);
        Assert.Equal(IslandKind.MouseBattery, c.Kind);
        Assert.True(c.Progress < 0);
        Assert.Equal(IslandKind.HeadsetBattery, DeviceCards.Checking(DeviceKind.Headset).Kind);
    }
}
