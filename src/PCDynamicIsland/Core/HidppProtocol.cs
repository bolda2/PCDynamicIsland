using System;
using System.Collections.Generic;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>Result of decoding one HID++ battery response. Percent is null when the feature does not report a percentage.</summary>
public sealed record HidppBattery(int? Percent, bool? Charging, int? Millivolts, string Level, string Feature);

/// <summary>
/// HID++ 2.0 (Logitech) long-report framing and the three battery features. Pure byte logic, no I/O.
/// Layout of a long report (20 bytes): [0]=0x11 report id, [1]=device index, [2]=feature index, [3]=(function &lt;&lt; 4)|softwareId, [4..19]=params.
/// Feature ids: 0x1000 BATTERY_STATUS (percent), 0x1001 BATTERY_VOLTAGE (millivolts only), 0x1004 UNIFIED_BATTERY (percent or coarse level).
/// Layouts are written from the publicly documented HID++ 2.0 feature descriptions as remembered; they have NOT been checked against a real G305.
/// </summary>
public static class HidppProtocol
{
    public const byte LongReportId = 0x11;
    public const int LongReportLength = 20;
    public const ushort FeatureRoot = 0x0000, FeatureBatteryStatus = 0x1000, FeatureBatteryVoltage = 0x1001, FeatureUnifiedBattery = 0x1004;
    public const byte SoftwareId = 0x0A;
    public const byte ErrorFeatureIndex = 0xFF;

    public static byte[] BuildRequest(byte deviceIndex, byte featureIndex, byte function, params byte[] parameters)
    {
        var f = new byte[LongReportLength];
        f[0] = LongReportId; f[1] = deviceIndex; f[2] = featureIndex;
        f[3] = (byte)(((function & 0x0F) << 4) | (SoftwareId & 0x0F));
        for (int i = 0; i < parameters.Length && i < LongReportLength - 4; i++) f[4 + i] = parameters[i];
        return f;
    }

    /// <summary>IRoot.GetFeature(featureId): asks which index a feature has on this device.</summary>
    public static byte[] BuildGetFeature(byte deviceIndex, ushort featureId) =>
        BuildRequest(deviceIndex, 0x00, 0, (byte)(featureId >> 8), (byte)(featureId & 0xFF));

    /// <summary>IRoot ping (function 1) - any HID++ 2.0 device answers with its protocol version.</summary>
    public static byte[] BuildPing(byte deviceIndex, byte pingData = 0x5A) => BuildRequest(deviceIndex, 0x00, 1, 0, 0, pingData);

    public static bool IsResponseTo(byte[] frame, byte deviceIndex, byte featureIndex, byte function) =>
        frame.Length >= 4 && frame[0] == LongReportId && frame[1] == deviceIndex && frame[2] == featureIndex
        && frame[3] == (byte)(((function & 0x0F) << 4) | (SoftwareId & 0x0F));

    /// <summary>HID++ 2.0 error frame: feature index 0xFF, then the failing feature index and function byte.</summary>
    public static bool IsError(byte[] frame, byte deviceIndex, byte featureIndex, byte function) =>
        frame.Length >= 6 && frame[0] == LongReportId && frame[1] == deviceIndex && frame[2] == ErrorFeatureIndex
        && frame[3] == featureIndex && frame[4] == (byte)(((function & 0x0F) << 4) | (SoftwareId & 0x0F));

    /// <summary>Decodes the reply to IRoot.GetFeature. Index 0 means "feature not supported".</summary>
    public static byte? ParseFeatureIndex(byte[] frame)
    {
        if (frame.Length < 5 || frame[0] != LongReportId) return null;
        byte idx = frame[4];
        return idx == 0 ? null : idx;
    }

    public static bool IsPingReply(byte[] frame, byte deviceIndex, byte pingData = 0x5A) =>
        IsResponseTo(frame, deviceIndex, 0x00, 1) && frame.Length >= 7 && frame[6] == pingData;

    /// <summary>Feature 0x1000, function 0: [4]=discharge level %, [5]=next level, [6]=status (1,2,3 = charging / final stage / complete).</summary>
    public static HidppBattery? ParseBatteryStatus(byte[] frame)
    {
        if (frame.Length < 7) return null;
        int pct = frame[4];
        if (pct > 100) return null;
        byte status = frame[6];
        bool? charging = status switch { 0 => false, 1 or 2 or 3 or 4 => true, _ => null };
        return new HidppBattery(pct, charging, null, "", "BATTERY_STATUS");
    }

    /// <summary>
    /// Feature 0x1001, function 0: [4..5]=voltage in mV (big endian). This feature has no percentage; converting voltage to a percent
    /// needs a per-device discharge curve, which would be an estimate - so Percent stays null and the voltage is shown as-is.
    /// </summary>
    public static HidppBattery? ParseBatteryVoltage(byte[] frame)
    {
        if (frame.Length < 7) return null;
        int mv = (frame[4] << 8) | frame[5];
        if (mv < 2000 || mv > 5000) return null;     // not a plausible single-cell voltage
        return new HidppBattery(null, null, mv, "", "BATTERY_VOLTAGE");
    }

    /// <summary>
    /// Feature 0x1004 function 1 (GetStatus): [4]=state of charge %, [5]=level flags (1 critical, 2 low, 4 good, 8 full),
    /// [6]=charging status (0 discharging, 1 charging, 2 slow charging, 3 charge complete, 4 error), [7]=external power.
    /// <paramref name="stateOfChargeSupported"/> comes from GetCapabilities ([5] bit 1); when false the percent byte is not meaningful.
    /// </summary>
    public static HidppBattery? ParseUnifiedBattery(byte[] frame, bool stateOfChargeSupported)
    {
        if (frame.Length < 8) return null;
        int pct = frame[4];
        byte lvl = frame[5], chg = frame[6];
        bool? charging = chg switch { 0 => false, 1 or 2 or 3 => true, _ => null };
        string level = (lvl & 0x08) != 0 ? "Full" : (lvl & 0x04) != 0 ? "Good" : (lvl & 0x02) != 0 ? "Low" : (lvl & 0x01) != 0 ? "Critical" : "";
        if (stateOfChargeSupported && pct <= 100) return new HidppBattery(pct, charging, null, level, "UNIFIED_BATTERY");
        return level.Length > 0 || charging != null ? new HidppBattery(null, charging, null, level, "UNIFIED_BATTERY") : null;
    }

    public static bool UnifiedSupportsStateOfCharge(byte[] capabilitiesFrame) => capabilitiesFrame.Length > 5 && (capabilitiesFrame[5] & 0x02) != 0;

    /// <summary>Plain-language detail line for a reading that has no percentage.</summary>
    public static string DescribeWithoutPercent(HidppBattery b)
    {
        if (b.Millivolts is { } mv) return $"Battery voltage {mv / 1000.0:0.00} V (this feature reports no percentage)";
        return b.Level.Length > 0 ? $"Battery level: {b.Level} (no exact percentage reported)" : "";
    }
}

/// <summary>Known Logitech identifiers used to find the LIGHTSPEED receiver / device in the HID list.</summary>
public static class LogitechIds
{
    public const ushort VendorId = 0x046D;
    /// <summary>Receiver product ids of Lightspeed / Unifying-class dongles seen with G-series mice (remembered, not exhaustive).</summary>
    public static readonly HashSet<ushort> ReceiverProductIds = new() { 0xC539, 0xC53A, 0xC53D, 0xC53F, 0xC541, 0xC545, 0xC547, 0xC548, 0xC52B, 0xC532 };
    public const ushort VendorUsagePage = 0xFF00;
    public const byte DirectDeviceIndex = 0xFF;           // device talking to the host directly (wired / Bluetooth)
    public static readonly byte[] ReceiverSlots = { 1, 2, 3, 4, 5, 6 };
}

/// <summary>Tolerant parser for Logitech G HUB's local websocket JSON (format reconstructed from memory of other tools; not captured from a real G HUB).</summary>
public static class GHubParser
{
    public sealed record GHubDevice(string Id, string Name, string Type);
    public sealed record GHubBattery(int? Percent, bool? Charging);

    public static List<GHubDevice> ParseDeviceList(string json)
    {
        var list = new List<GHubDevice>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!TryGet(doc.RootElement, "payload", out var payload)) payload = doc.RootElement;
            if (!TryGet(payload, "deviceInfos", out var infos) && !TryGet(payload, "devices", out infos)) return list;
            if (infos.ValueKind != JsonValueKind.Array) return list;
            foreach (var d in infos.EnumerateArray())
            {
                string id = Str(d, "id");
                if (id.Length == 0) continue;
                string name = Str(d, "displayName");
                if (name.Length == 0) name = Str(d, "extendedDisplayName");
                if (name.Length == 0) name = Str(d, "deviceModel");
                list.Add(new GHubDevice(id, name.Length == 0 ? id : name, Str(d, "deviceType")));
            }
        }
        catch (JsonException) { }
        return list;
    }

    /// <summary>JSON request frame for G HUB's websocket (shape reconstructed from memory of public tools; unverified against a real G HUB).</summary>
    public static string BuildRequest(string msgId, string path) =>
        JsonSerializer.Serialize(new Dictionary<string, string> { ["msgId"] = msgId, ["verb"] = "GET", ["path"] = path });

    /// <summary>Is this incoming frame the answer to our request? Matches on msgId when the frame has one, else on the echoed path. Garbage = false.</summary>
    public static bool IsResponseTo(string json, string msgId, string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (TryGet(root, "msgId", out var m) && m.ValueKind == JsonValueKind.String && (m.GetString() ?? "").Length > 0)
                return string.Equals(m.GetString(), msgId, StringComparison.Ordinal);
            return TryGet(root, "path", out var p) && p.ValueKind == JsonValueKind.String
                   && string.Equals(p.GetString(), path, StringComparison.OrdinalIgnoreCase);
        }
        catch (JsonException) { return false; }
    }

    public static bool IsMouse(GHubDevice d) => d.Type.Contains("MOUSE", StringComparison.OrdinalIgnoreCase);

    public static GHubBattery? ParseBattery(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (TryGet(root, "result", out var res) && res.ValueKind == JsonValueKind.String
                && !res.GetString()!.Equals("SUCCESS", StringComparison.OrdinalIgnoreCase)) return null;
            if (!TryGet(root, "payload", out var p)) p = root;
            int? pct = null;
            foreach (var key in new[] { "percentage", "percent", "level", "batteryLevel" })
                if (TryGet(p, key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) && n is >= 0 and <= 100) { pct = n; break; }
            bool? charging = null;
            if (TryGet(p, "charging", out var c) && c.ValueKind is JsonValueKind.True or JsonValueKind.False) charging = c.GetBoolean();
            else if (TryGet(p, "state", out var st) && st.ValueKind == JsonValueKind.String)
                charging = st.GetString()!.Contains("CHARG", StringComparison.OrdinalIgnoreCase) && !st.GetString()!.Contains("DISCHARG", StringComparison.OrdinalIgnoreCase);
            return pct == null && charging == null ? null : new GHubBattery(pct, charging);
        }
        catch (JsonException) { return null; }
    }

    private static bool TryGet(JsonElement e, string name, out JsonElement v)
    {
        v = default;
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out v);
    }

    private static string Str(JsonElement e, string name) =>
        TryGet(e, name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
