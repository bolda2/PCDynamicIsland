using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>One day's temperatures: under real load (what dust shows up in), the hottest reading, and the weather outside.</summary>
public sealed class ThermalDay
{
    public string Day { get; set; } = "";                // yyyy-MM-dd
    public double CpuLoadSum { get; set; }
    public int CpuLoadCount { get; set; }
    public double GpuLoadSum { get; set; }
    public int GpuLoadCount { get; set; }
    public double CpuIdleSum { get; set; }
    public int CpuIdleCount { get; set; }
    public double GpuIdleSum { get; set; }
    public int GpuIdleCount { get; set; }
    public double Max { get; set; }
    public double OutdoorSum { get; set; }
    public int OutdoorCount { get; set; }

    public double? CpuLoad => CpuLoadCount >= 5 ? CpuLoadSum / CpuLoadCount : null;
    public double? GpuLoad => GpuLoadCount >= 5 ? GpuLoadSum / GpuLoadCount : null;
    public double? CpuIdle => CpuIdleCount >= 5 ? CpuIdleSum / CpuIdleCount : null;
    public double? GpuIdle => GpuIdleCount >= 5 ? GpuIdleSum / GpuIdleCount : null;
    public double? Outdoor => OutdoorCount > 0 ? OutdoorSum / OutdoorCount : null;

    /// <summary>Adds a reading: load (percent) says whether it counts as under load (60+) or at rest (under 25).</summary>
    public void Add(double? cpuTemp, double? cpuLoad, double? gpuTemp, double? gpuLoad, double? outdoor)
    {
        if (cpuTemp is > 0 and < 130)
        {
            Max = Math.Max(Max, cpuTemp.Value);
            if (cpuLoad >= 60) { CpuLoadSum += cpuTemp.Value; CpuLoadCount++; }
            else if (cpuLoad < 25) { CpuIdleSum += cpuTemp.Value; CpuIdleCount++; }
        }
        if (gpuTemp is > 0 and < 130)
        {
            Max = Math.Max(Max, gpuTemp.Value);
            if (gpuLoad >= 60) { GpuLoadSum += gpuTemp.Value; GpuLoadCount++; }
            else if (gpuLoad < 25) { GpuIdleSum += gpuTemp.Value; GpuIdleCount++; }
        }
        if (outdoor is { } o) { OutdoorSum += o; OutdoorCount++; }
    }
}

public enum DustLevel { Collecting, Fine, Warming, Dusty }

/// <summary>The answer to "is the dust starting to show?": the level, how many degrees hotter (after allowing for the weather), which
/// part, and how many days of readings there are.</summary>
public sealed record DustCheck(DustLevel Level, double Rise, string Part, int Days);

public static class ThermalTrend
{
    /// <summary>The last two weeks against the first two weeks on record (at least a month apart), under the same kind of load; when
    /// there isn't enough load, at rest. The room follows the weather, so half the change outdoors is taken off.</summary>
    public static DustCheck Check(IReadOnlyList<ThermalDay> days)
    {
        var ordered = days.OrderBy(d => d.Day, StringComparer.Ordinal).ToList();
        if (ordered.Count < 30) return new DustCheck(DustLevel.Collecting, 0, "", ordered.Count);
        var first = ordered.Take(14).ToList();
        var last = ordered.Skip(ordered.Count - 14).ToList();
        double outdoor = Avg(last, d => d.Outdoor) is { } a && Avg(first, d => d.Outdoor) is { } b ? (a - b) * 0.5 : 0;
        var parts = new (string Name, Func<ThermalDay, double?> Load, Func<ThermalDay, double?> Idle)[]
        {
            ("المعالج", d => d.CpuLoad, d => d.CpuIdle), ("كارت الشاشة", d => d.GpuLoad, d => d.GpuIdle),
        };
        double worst = double.MinValue; string part = "";
        foreach (var (name, load, idle) in parts)
        {
            double? rise = Avg(last, load) is { } l1 && Avg(first, load) is { } l0 ? l1 - l0 : Avg(last, idle) is { } i1 && Avg(first, idle) is { } i0 ? i1 - i0 : null;
            if (rise is { } r && r - outdoor > worst) { worst = r - outdoor; part = name; }
        }
        if (part.Length == 0) return new DustCheck(DustLevel.Collecting, 0, "", ordered.Count);
        return new DustCheck(worst >= 7 ? DustLevel.Dusty : worst >= 3.5 ? DustLevel.Warming : DustLevel.Fine, worst, part, ordered.Count);
    }

    private static double? Avg(IEnumerable<ThermalDay> days, Func<ThermalDay, double?> pick)
    {
        var v = days.Select(pick).Where(x => x != null).Select(x => x!.Value).ToList();
        return v.Count >= 3 ? v.Average() : null;
    }

    public static string Line(DustCheck c) => c.Level switch
    {
        DustLevel.Collecting => $"فحص التراب: بجمّع قراءات الحرارة (عندي {PcText.Days(Math.Max(1, c.Days))}، محتاج حوالي شهر).",
        DustLevel.Fine => "فحص التراب: الحرارة زي ما كانت من شهر. التبريد شغال كويس.",
        DustLevel.Warming => $"فحص التراب: {c.Part} بقى أسخن {c.Rise:0} درجات عن الأول. خلّي بالك من الفلاتر.",
        _ => $"التراب غالباً بدأ يأثر: {c.Part} بقى أسخن {c.Rise:0} درجات تحت نفس الضغط. نضّف الكيسة.",
    };
}
