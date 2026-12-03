using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace PCDynamicIsland.Core;

/// <summary>
/// Aggregates Windows' "GPU Engine" / "GPU Adapter Memory" performance-counter instances (the data Task Manager shows) into one load % and
/// VRAM figure per adapter. Instance names look like "pid_1234_luid_0x00000000_0x0000F3D5_phys_0_eng_0_engtype_3D".
/// Temperature, clocks and fan speed are NOT available from these counters and are not shown.
/// </summary>
public static class GpuStatsLogic
{
    private static readonly Regex EngineRx = new(@"luid_(0x[0-9A-Fa-f]+_0x[0-9A-Fa-f]+).*?engtype_(\w+)", RegexOptions.Compiled);
    private static readonly Regex AdapterRx = new(@"luid_(0x[0-9A-Fa-f]+_0x[0-9A-Fa-f]+)", RegexOptions.Compiled);

    public sealed record AdapterLoad(string Luid, double LoadPercent);
    public sealed record AdapterMemory(string Luid, ulong DedicatedUsedBytes);

    /// <summary>Per adapter: sum utilisation per engine type across all processes, then take the busiest engine type (Task Manager's method). Clamped to 0..100.</summary>
    public static List<AdapterLoad> AggregateLoad(IEnumerable<(string Instance, double Value)> samples)
    {
        var perType = new Dictionary<(string Luid, string Type), double>();
        foreach (var (inst, val) in samples)
        {
            var m = EngineRx.Match(inst ?? "");
            if (!m.Success || double.IsNaN(val) || val < 0) continue;
            var key = (m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value.ToLowerInvariant());
            perType[key] = perType.GetValueOrDefault(key) + val;
        }
        return perType.GroupBy(k => k.Key.Luid)
            .Select(g => new AdapterLoad(g.Key, Math.Round(Math.Clamp(g.Max(x => x.Value), 0, 100), 1)))
            .OrderBy(a => a.Luid, StringComparer.Ordinal).ToList();
    }

    public static List<AdapterMemory> AggregateMemory(IEnumerable<(string Instance, double Value)> samples)
    {
        var map = new Dictionary<string, ulong>();
        foreach (var (inst, val) in samples)
        {
            var m = AdapterRx.Match(inst ?? "");
            if (!m.Success || double.IsNaN(val) || val < 0) continue;
            string luid = m.Groups[1].Value.ToLowerInvariant();
            map[luid] = (ulong)val;                  // one instance per adapter+phys; the last wins (single-adapter GPUs have exactly one)
        }
        return map.Select(kv => new AdapterMemory(kv.Key, kv.Value)).ToList();
    }

    /// <summary>The adapter the widget shows: the one using the most dedicated video memory (the discrete GPU on hybrid systems), else the busiest.</summary>
    public static string? PickAdapter(IReadOnlyList<AdapterLoad> loads, IReadOnlyList<AdapterMemory> mem)
    {
        var byMem = mem.OrderByDescending(m => m.DedicatedUsedBytes).FirstOrDefault();
        if (byMem != null && byMem.DedicatedUsedBytes > 0) return byMem.Luid;
        return loads.OrderByDescending(l => l.LoadPercent).Select(l => l.Luid).FirstOrDefault() ?? mem.Select(m => m.Luid).FirstOrDefault();
    }

    /// <summary>VRAM total from the display-class registry value (REG_QWORD or little-endian bytes). Null when absent/zero.</summary>
    public static ulong? ParseVramBytes(object? registryValue) => registryValue switch
    {
        long l when l > 0 => (ulong)l,
        ulong u when u > 0 => u,
        int i when i > 0 => (ulong)i,
        byte[] b when b.Length >= 8 && BitConverter.ToUInt64(b, 0) > 0 => BitConverter.ToUInt64(b, 0),
        byte[] b when b.Length >= 4 && b.Length < 8 && BitConverter.ToUInt32(b, 0) > 0 => BitConverter.ToUInt32(b, 0),
        _ => null
    };

    public static string Describe(GpuStatsChanged g)
    {
        string load = g.LoadPercent is { } l ? $"{Math.Round(l):0}%" : "--%";
        return $"GPU {load}";
    }
}
