using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Reads the battery of a Logitech mouse (e.g. G305 on its LIGHTSPEED receiver) by speaking HID++ 2.0 to the receiver's vendor interface.
/// Steps: find Logitech vendor-page interfaces with 20-byte reports -> ping receiver slots 1-6 and the direct index 0xFF -> read the device name
/// and type (feature 0x0005) -> find a battery feature (0x1004, 0x1000, 0x1001) -> read it. The route is cached so later polls send ONE request.
/// A mouse that sleeps does not answer: the last real reading is kept (labelled with its age) for a while instead of being shown as disconnected;
/// only a missing receiver counts as disconnected. NEVER compiled or run on Windows or against a G305 yet.
/// </summary>
internal sealed class HidppMouseProvider
{
    private sealed record Route(HidNative.HidInfo Hid, byte DeviceIndex, byte FeatureIndex, ushort Feature, bool SocSupported, string Name);
    private sealed record Good(DeviceBatteryReading Reading, DateTime AtUtc);

    private readonly List<Route> _routes = new();
    private readonly Dictionary<string, Good> _lastGood = new();
    private DateTime _lastProbeUtc = DateTime.MinValue;
    private static readonly TimeSpan KeepStale = TimeSpan.FromMinutes(30), ProbeEvery = TimeSpan.FromSeconds(45);

    public Task<List<DeviceBatteryReading>> ScanAsync() => Task.Run(Scan);

    private static string Key(Route r) => $"hid:{r.Hid.Path}|{r.DeviceIndex}";

    private List<DeviceBatteryReading> Scan()
    {
        var result = new List<DeviceBatteryReading>();
        var now = DateTime.UtcNow;
        bool probe = _routes.Count == 0 && now - _lastProbeUtc > ProbeEvery;

        foreach (var route in _routes.ToList())
        {
            var outcome = ReadRoute(route, out var reading);
            string key = Key(route);
            if (outcome == Outcome.Ok && reading != null) { _lastGood[key] = new Good(reading, now); result.Add(reading); }
            else if (outcome == Outcome.NoAnswer && _lastGood.TryGetValue(key, out var g) && now - g.AtUtc < KeepStale)
                result.Add(g.Reading with { Detail = $"no answer (asleep / out of range) \u00B7 last read {Age(now - g.AtUtc)} ago" });
            else { _routes.Remove(route); _lastGood.Remove(key); probe = true; }     // receiver gone or never answers -> forget, probe again
        }

        if (probe)
        {
            _lastProbeUtc = now;
            foreach (var route in Probe())
            {
                if (_routes.Any(r => Key(r) == Key(route))) continue;
                _routes.Add(route);
                if (ReadRoute(route, out var reading) == Outcome.Ok && reading != null) { _lastGood[Key(route)] = new Good(reading, now); result.Add(reading); }
            }
        }
        return result;
    }

    private static string Age(TimeSpan t) => t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min" : "<1 min";

    private enum Outcome { Ok, NoAnswer, Gone }

    // ------------------------------------------------------------------ discovery
    private static List<Route> Probe()
    {
        var routes = new List<Route>();
        try
        {
            var candidates = HidNative.Enumerate().Where(h => h.Vid == LogitechIds.VendorId && h.UsagePage == LogitechIds.VendorUsagePage
                                                              && h.OutputLen == HidppProtocol.LongReportLength && h.InputLen == HidppProtocol.LongReportLength).ToList();
            foreach (var hid in candidates)
            {
                using var dev = HidNative.Device.Open(hid);
                if (dev == null) continue;
                var indices = LogitechIds.ReceiverSlots.Concat(new[] { LogitechIds.DirectDeviceIndex });
                foreach (byte idx in indices)
                {
                    if (!Ping(dev, idx)) continue;
                    string name = ""; int type = -1;
                    if (FeatureIndex(dev, idx, 0x0005) is { } nameFeature) { name = ReadName(dev, idx, nameFeature); type = ReadType(dev, idx, nameFeature); }
                    if (type >= 0 && type != 3 && type != 5) continue;                  // 3 = mouse, 5 = trackball; keyboards etc. are not for this widget
                    foreach (ushort feat in new ushort[] { HidppProtocol.FeatureUnifiedBattery, HidppProtocol.FeatureBatteryStatus, HidppProtocol.FeatureBatteryVoltage })
                    {
                        if (FeatureIndex(dev, idx, feat) is not { } fi) continue;
                        bool soc = feat == HidppProtocol.FeatureUnifiedBattery && Call(dev, idx, fi, 0) is { } caps && HidppProtocol.UnifiedSupportsStateOfCharge(caps);
                        routes.Add(new Route(hid, idx, fi, feat, soc, name.Length > 0 ? name : "Logitech mouse"));
                        break;
                    }
                }
            }
        }
        catch (Exception ex) { Logger.Error("HID++ probe failed", ex); }
        return routes;
    }

    // ------------------------------------------------------------------ reading
    private static Outcome ReadRoute(Route r, out DeviceBatteryReading? reading)
    {
        reading = null;
        try
        {
            using var dev = HidNative.Device.Open(r.Hid);
            if (dev == null) return Outcome.Gone;                                       // receiver unplugged
            byte function = r.Feature == HidppProtocol.FeatureUnifiedBattery ? (byte)1 : (byte)0;
            var frame = Call(dev, r.DeviceIndex, r.FeatureIndex, function);
            if (frame == null) return Outcome.NoAnswer;
            HidppBattery? b = r.Feature switch
            {
                HidppProtocol.FeatureBatteryStatus => HidppProtocol.ParseBatteryStatus(frame),
                HidppProtocol.FeatureBatteryVoltage => HidppProtocol.ParseBatteryVoltage(frame),
                _ => HidppProtocol.ParseUnifiedBattery(frame, r.SocSupported)
            };
            if (b == null) return Outcome.NoAnswer;
            reading = new DeviceBatteryReading($"hid:{r.Hid.Path}|{r.DeviceIndex}", r.Name, DeviceKind.Mouse, true, b.Percent, b.Charging,
                Source: "HID++", Detail: b.Percent == null ? HidppProtocol.DescribeWithoutPercent(b) : "");
            return Outcome.Ok;
        }
        catch (Exception ex) { Logger.Error("HID++ read failed", ex); return Outcome.NoAnswer; }
    }

    // ------------------------------------------------------------------ transport helpers
    private static bool Ping(HidNative.Device dev, byte idx)
    {
        if (!dev.Write(HidppProtocol.BuildPing(idx))) return false;
        var end = DateTime.UtcNow.AddMilliseconds(450);
        while (DateTime.UtcNow < end)
        {
            var f = dev.Read(150);
            if (f == null) continue;
            if (HidppProtocol.IsPingReply(f, idx)) return true;
            if (HidppProtocol.IsError(f, idx, 0x00, 1)) return false;          // not a HID++ 2.0 device (or empty slot)
        }
        return false;
    }

    /// <summary>Sends one request and waits (max ~1.2 s) for the matching reply; null = timeout or HID++ error.</summary>
    private static byte[]? Call(HidNative.Device dev, byte idx, byte featureIndex, byte function, params byte[] parameters)
    {
        if (!dev.Write(HidppProtocol.BuildRequest(idx, featureIndex, function, parameters))) return null;
        var end = DateTime.UtcNow.AddMilliseconds(1200);
        while (DateTime.UtcNow < end)
        {
            var f = dev.Read(300);
            if (f == null) continue;
            if (HidppProtocol.IsResponseTo(f, idx, featureIndex, function)) return f;
            if (HidppProtocol.IsError(f, idx, featureIndex, function)) return null;
        }
        return null;
    }

    private static byte? FeatureIndex(HidNative.Device dev, byte idx, ushort feature)
    {
        if (!dev.Write(HidppProtocol.BuildGetFeature(idx, feature))) return null;
        var end = DateTime.UtcNow.AddMilliseconds(800);
        while (DateTime.UtcNow < end)
        {
            var f = dev.Read(250);
            if (f == null) continue;
            if (HidppProtocol.IsResponseTo(f, idx, 0x00, 0)) return HidppProtocol.ParseFeatureIndex(f);
            if (HidppProtocol.IsError(f, idx, 0x00, 0)) return null;
        }
        return null;
    }

    /// <summary>Feature 0x0005 (device name &amp; type): function 0 = name length, function 1(offset) = up to 16 name characters.</summary>
    private static string ReadName(HidNative.Device dev, byte idx, byte feat)
    {
        var lenFrame = Call(dev, idx, feat, 0);
        if (lenFrame == null) return "";
        int len = Math.Clamp((int)lenFrame[4], 0, 60);
        var sb = new StringBuilder();
        while (sb.Length < len)
        {
            var part = Call(dev, idx, feat, 1, (byte)sb.Length);
            if (part == null) break;
            int take = Math.Min(16, len - sb.Length);
            sb.Append(Encoding.ASCII.GetString(part, 4, take).TrimEnd('\0'));
            if (take <= 0) break;
        }
        return new string(sb.ToString().Where(c => !char.IsControl(c)).ToArray()).Trim();
    }

    private static int ReadType(HidNative.Device dev, byte idx, byte feat) => Call(dev, idx, feat, 2) is { } f ? f[4] : -1;
}
