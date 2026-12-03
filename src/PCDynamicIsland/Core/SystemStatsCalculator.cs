using System;

namespace PCDynamicIsland.Core;

/// <summary>Raw counters from GetSystemTimes (100 ns units). Kernel time INCLUDES idle time.</summary>
public sealed record CpuTimes(ulong Idle, ulong Kernel, ulong User);

/// <summary>Pure maths for the System widget (CPU load between two samples, RAM percentage). No Windows APIs.</summary>
public sealed class SystemStatsCalculator
{
    private CpuTimes? _prev;

    public void Reset() => _prev = null;

    /// <summary>CPU busy percent (0..100) since the previous call; null for the very first sample.</summary>
    public double? Update(CpuTimes cur)
    {
        var prev = _prev;
        _prev = cur;
        return prev == null ? null : CpuPercent(prev, cur);
    }

    private static ulong Delta(ulong now, ulong before) => now >= before ? now - before : 0;

    public static double CpuPercent(CpuTimes prev, CpuTimes cur)
    {
        ulong idle = Delta(cur.Idle, prev.Idle);
        ulong total = Delta(cur.Kernel, prev.Kernel) + Delta(cur.User, prev.User);   // kernel already contains idle
        if (total == 0) return 0;
        ulong busy = total > idle ? total - idle : 0;
        return Math.Clamp(busy * 100.0 / total, 0, 100);
    }

    public static double RamPercent(ulong used, ulong total) =>
        total == 0 ? 0 : Math.Clamp(used * 100.0 / total, 0, 100);
}
