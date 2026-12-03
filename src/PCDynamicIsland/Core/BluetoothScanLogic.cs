using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>One paired Bluetooth device as read from Windows (classic or LE). Kind is null when it is neither a mouse nor a headset.</summary>
public sealed record BtPaired(string Address, string Name, Guid ContainerId, DeviceKind? Kind, bool Connected, bool IsLe);

/// <summary>
/// Pure join of "paired devices" with "battery values per container id" into <see cref="DeviceBatteryReading"/>s.
/// Only CONNECTED, classified devices are returned (the registry turns missing ones into "disconnected"). A device without a valid
/// battery value is returned with Percent = null ("not reported"), never an estimate. Windows exposes ONE value per device, so
/// left/right/case and charging stay null.
/// </summary>
public static class BluetoothScanLogic
{
    public static List<DeviceBatteryReading> Build(IEnumerable<BtPaired> paired, IReadOnlyDictionary<Guid, object?> batteryByContainer)
    {
        var result = new List<DeviceBatteryReading>();
        var seenContainers = new HashSet<Guid>();
        // Classic before LE so a dual-mode device keeps its classic description.
        foreach (var p in paired.OrderBy(x => x.IsLe))
        {
            if (p.Kind is not DeviceKind kind || !p.Connected) continue;
            if (p.ContainerId != Guid.Empty && !seenContainers.Add(p.ContainerId)) continue;
            int? pct = null;
            if (p.ContainerId != Guid.Empty && batteryByContainer.TryGetValue(p.ContainerId, out var raw)) pct = BluetoothClassifier.ValidPercent(raw);
            string name = string.IsNullOrWhiteSpace(p.Name) ? (kind == DeviceKind.Mouse ? "Bluetooth mouse" : "Bluetooth headset") : p.Name.Trim();
            result.Add(new DeviceBatteryReading("bt:" + p.Address, name, kind, true, pct, null, Source: "Windows",
                Detail: pct == null ? "Windows reports no battery level for this device" : ""));
        }
        return result;
    }
}
