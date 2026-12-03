using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

public enum DeviceKind { Mouse, Headset }

/// <summary>
/// One battery reading for one wireless device. Every level is nullable: null means "the source did not report it" and is
/// NEVER replaced by an estimate. <see cref="Source"/> names the provider (HID++, G HUB, Windows Bluetooth).
/// </summary>
public sealed record DeviceBatteryReading(
    string Id, string Name, DeviceKind Kind, bool Connected, int? Percent, bool? Charging,
    int? LeftPercent = null, int? RightPercent = null, int? CasePercent = null,
    string Source = "", string Detail = "")
{
    public bool HasLevel => Percent.HasValue || LeftPercent.HasValue || RightPercent.HasValue || CasePercent.HasValue;

    /// <summary>True when the device is connected AND a real level is known.</summary>
    public bool Available => Connected && HasLevel;

    /// <summary>The level that decides "low": the headline percent, else the weakest earbud (the case does not count).</summary>
    public int? WarningLevel
    {
        get
        {
            if (Percent.HasValue) return Percent;
            if (LeftPercent.HasValue && RightPercent.HasValue) return Math.Min(LeftPercent.Value, RightPercent.Value);
            return LeftPercent ?? RightPercent;
        }
    }
}

/// <summary>Merges readings from several providers into one list of devices (no duplicates) and remembers disconnected devices briefly.</summary>
public sealed class DeviceBatteryRegistry
{
    /// <summary>Provider preference when two providers describe the same device (lower = better).</summary>
    public static int SourceRank(string source) => source switch
    {
        "HID++" => 0,
        "G HUB" => 1,
        "Windows" => 2,
        _ => 3
    };

    private sealed class Entry { public DeviceBatteryReading Reading = null!; public DateTime LastSeenUtc; }
    private readonly Dictionary<string, Entry> _devices = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeSpan _forgetAfter;

    public DeviceBatteryRegistry(TimeSpan? forgetAfter = null) => _forgetAfter = forgetAfter ?? TimeSpan.FromMinutes(10);

    /// <summary>Lower-case letters/digits only, so "Logitech G305" and "G305 LIGHTSPEED" can be compared.</summary>
    public static string Normalize(string name) =>
        new string((name ?? "").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>Do two display names plausibly describe the same physical device? (equal, or one contains the other, min 3 chars)</summary>
    public static bool SameDevice(string a, string b)
    {
        string x = Normalize(a), y = Normalize(b);
        if (x.Length < 3 || y.Length < 3) return x == y && x.Length > 0;
        return x == y || x.Contains(y, StringComparison.Ordinal) || y.Contains(x, StringComparison.Ordinal);
    }

    /// <summary>
    /// Apply the combined result of one full scan (all providers). Devices that were present before but are missing now become
    /// disconnected (no level shown). Returns the current device list (connected first, then by name).
    /// </summary>
    public IReadOnlyList<DeviceBatteryReading> Apply(IEnumerable<DeviceBatteryReading> scan, DateTime nowUtc)
    {
        var merged = Merge(scan);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in merged)
        {
            // Keep the id the device was first seen with, so a provider change (HID++ -> Bluetooth) does not look like a new device.
            string id = FindKey(m) ?? m.Id;
            var r = m with { Id = id };
            _devices[id] = new Entry { Reading = r, LastSeenUtc = nowUtc };
            seen.Add(id);
        }
        foreach (var kv in _devices.ToList())
        {
            if (seen.Contains(kv.Key)) continue;
            if (nowUtc - kv.Value.LastSeenUtc > _forgetAfter) { _devices.Remove(kv.Key); continue; }
            if (kv.Value.Reading.Connected)
                kv.Value.Reading = kv.Value.Reading with
                {
                    Connected = false, Percent = null, Charging = null, LeftPercent = null, RightPercent = null, CasePercent = null,
                    Detail = "Disconnected"
                };
        }
        return Snapshot();
    }

    public IReadOnlyList<DeviceBatteryReading> Snapshot() =>
        _devices.Values.Select(e => e.Reading).OrderByDescending(r => r.Connected).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();

    private string? FindKey(DeviceBatteryReading r) =>
        _devices.Keys.FirstOrDefault(k => k.Equals(r.Id, StringComparison.OrdinalIgnoreCase))
        ?? _devices.Values.Where(e => e.Reading.Kind == r.Kind && SameDevice(e.Reading.Name, r.Name)).Select(e => e.Reading.Id).FirstOrDefault();

    /// <summary>Collapse duplicate descriptions of the same device: the best source wins, but a missing level is filled from another source.</summary>
    public static List<DeviceBatteryReading> Merge(IEnumerable<DeviceBatteryReading> scan)
    {
        var result = new List<DeviceBatteryReading>();
        foreach (var r in scan.OrderBy(x => SourceRank(x.Source)).ThenByDescending(x => x.HasLevel))
        {
            int i = result.FindIndex(x => x.Kind == r.Kind && (x.Id.Equals(r.Id, StringComparison.OrdinalIgnoreCase) || SameDevice(x.Name, r.Name)));
            if (i < 0) { result.Add(r); continue; }
            var keep = result[i];
            if (!keep.HasLevel && r.HasLevel) result[i] = r with { Name = keep.Name.Length >= r.Name.Length ? keep.Name : r.Name };
            else if (keep.HasLevel && keep.Charging == null && r.Charging != null && r.Percent == keep.Percent) result[i] = keep with { Charging = r.Charging };
        }
        return result;
    }
}

public enum DeviceAlertType { Low, Connected, Disconnected }

public sealed record DeviceBatteryAlert(DeviceAlertType Type, DeviceBatteryReading Device);

/// <summary>
/// Decides which devices deserve a notification: low battery fires ONCE per discharge (re-armed when the level rises above
/// threshold + 5 or the device charges), connect/disconnect events fire only for devices that were seen before (so start-up is silent).
/// </summary>
public sealed class DeviceBatteryTracker
{
    private sealed class State { public bool Connected; public bool LowFired; }
    private readonly Dictionary<string, State> _state = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<DeviceBatteryAlert> Update(IReadOnlyList<DeviceBatteryReading> devices, int lowPercent, bool notifyConnection = true)
    {
        lowPercent = Math.Clamp(lowPercent, 5, 50);
        var alerts = new List<DeviceBatteryAlert>();
        foreach (var d in devices)
        {
            bool first = !_state.TryGetValue(d.Id, out var st);
            st ??= _state[d.Id] = new State();
            if (!first && notifyConnection && d.Connected != st.Connected)
                alerts.Add(new DeviceBatteryAlert(d.Connected ? DeviceAlertType.Connected : DeviceAlertType.Disconnected, d));
            st.Connected = d.Connected;
            if (!d.Connected) continue;

            int? level = d.WarningLevel;
            if (level is null) continue;
            bool charging = d.Charging == true;
            if (charging || level.Value > lowPercent + 5) { st.LowFired = false; continue; }
            if (level.Value <= lowPercent && !st.LowFired)
            {
                st.LowFired = true;
                alerts.Add(new DeviceBatteryAlert(DeviceAlertType.Low, d));
            }
        }
        return alerts;
    }

    public void Reset() => _state.Clear();
}
