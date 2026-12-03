using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace PCDynamicIsland.Core;

/// <summary>Frame-time statistics of a measured animation phase. All numbers come from real frame timestamps; nothing is estimated.</summary>
public sealed record FrameStats(int Frames, double AvgFps, double AvgMs, double P50Ms, double P95Ms, double P99Ms, double MaxMs, int SlowFrames, double SlowPercent, int IdleGaps, double BudgetMs);

/// <summary>Everything one diagnostics session measured (see <see cref="PerfMath.Format"/>).</summary>
public sealed record PerfSession(
    string Scenario, int RenderTier, double AnimationSeconds, IReadOnlyList<double> FrameIntervalsMs, double IdleSeconds, int IdleFrames,
    IReadOnlyList<double> DispatcherLatencyMs, double CpuPercentAnimation, double CpuPercentIdle, double WorkingSetStartMb, double WorkingSetEndMb,
    int Gc0, int Gc1, int Gc2, double AllocatedMb, double DesiredFrameRate, int Cores);

/// <summary>
/// Pure maths + report text of the performance diagnostics. Frame intervals longer than <see cref="IdleGapMs"/> are idle gaps (nothing was animating)
/// and are counted separately instead of being averaged in. A frame is "slow" when it took more than 1.5x the budget (it missed at least one refresh).
/// </summary>
public static class PerfMath
{
    public const double IdleGapMs = 250, DefaultBudgetMs = 1000.0 / 60.0;

    public static double Percentile(IReadOnlyList<double> sortedAscending, double p)
    {
        if (sortedAscending.Count == 0) return 0;
        if (sortedAscending.Count == 1) return sortedAscending[0];
        double rank = Math.Clamp(p, 0, 100) / 100.0 * (sortedAscending.Count - 1);
        int lo = (int)Math.Floor(rank), hi = (int)Math.Ceiling(rank);
        return sortedAscending[lo] + (sortedAscending[hi] - sortedAscending[lo]) * (rank - lo);
    }

    public static FrameStats Frames(IEnumerable<double> intervalsMs, double budgetMs = DefaultBudgetMs)
    {
        var all = intervalsMs.Where(x => x > 0 && !double.IsNaN(x) && !double.IsInfinity(x)).ToList();
        int gaps = all.Count(x => x > IdleGapMs);
        var f = all.Where(x => x <= IdleGapMs).OrderBy(x => x).ToList();
        if (f.Count == 0) return new FrameStats(0, 0, 0, 0, 0, 0, 0, 0, 0, gaps, budgetMs);
        double avg = f.Average();
        int slow = f.Count(x => x > budgetMs * 1.5);
        return new FrameStats(f.Count, 1000.0 / avg, avg, Percentile(f, 50), Percentile(f, 95), Percentile(f, 99), f[^1], slow, 100.0 * slow / f.Count, gaps, budgetMs);
    }

    public static (double Avg, double P95, double Max) Latency(IReadOnlyList<double> ms)
    {
        if (ms.Count == 0) return (0, 0, 0);
        var s = ms.OrderBy(x => x).ToList();
        return (s.Average(), Percentile(s, 95), s[^1]);
    }

    /// <summary>CPU percent of the whole machine used by this process: CPU seconds / (wall seconds x cores).</summary>
    public static double CpuPercent(double cpuSeconds, double wallSeconds, int cores) =>
        wallSeconds <= 0 || cores <= 0 ? 0 : Math.Max(0, 100.0 * cpuSeconds / (wallSeconds * cores));

    private static string N(double v, string f = "0.0") => v.ToString(f, CultureInfo.InvariantCulture);

    public static string Format(PerfSession s, double budgetMs = DefaultBudgetMs)
    {
        var fs = Frames(s.FrameIntervalsMs, budgetMs);
        var lat = Latency(s.DispatcherLatencyMs);
        var sb = new StringBuilder();
        sb.AppendLine("PC Dynamic Island - performance diagnostics");
        sb.AppendLine($"Scenario: {s.Scenario}");
        sb.AppendLine($"Render tier (Windows, 2 = full GPU acceleration): {s.RenderTier}   [MEASURED]");
        sb.AppendLine($"WPF DesiredFrameRate: {(s.DesiredFrameRate > 0 ? N(s.DesiredFrameRate, "0") : "WPF default (60)")}   CPU cores: {s.Cores}");
        sb.AppendLine();
        sb.AppendLine($"== Animation phase ({N(s.AnimationSeconds)} s) ==");
        if (fs.Frames == 0) sb.AppendLine("No frames were rendered (nothing animated) - FPS NOT MEASURED.");
        else
        {
            sb.AppendLine($"Frames rendered: {fs.Frames}   [MEASURED]   idle gaps skipped: {fs.IdleGaps}");
            sb.AppendLine($"Average FPS while animating: {N(fs.AvgFps)}   [MEASURED from frame timestamps]");
            sb.AppendLine($"Frame time ms - avg {N(fs.AvgMs, "0.00")}, median {N(fs.P50Ms, "0.00")}, p95 {N(fs.P95Ms, "0.00")}, p99 {N(fs.P99Ms, "0.00")}, max {N(fs.MaxMs, "0.00")}");
            sb.AppendLine($"Frame budget {N(fs.BudgetMs, "0.00")} ms; slow frames (> 1.5x budget): {fs.SlowFrames} ({N(fs.SlowPercent)} %)");
            sb.AppendLine(fs.AvgFps >= 55 && fs.P95Ms <= budgetMs * 1.5 && fs.SlowPercent <= 5
                ? "Verdict: this run met a 60 FPS-class target (avg >= 55 FPS, p95 <= 1.5x budget, <= 5 % slow frames)."
                : "Verdict: this run did NOT meet the 60 FPS-class target (avg >= 55 FPS, p95 <= 1.5x budget, <= 5 % slow frames).");
        }
        sb.AppendLine($"UI Dispatcher input-priority latency ms - avg {N(lat.Avg, "0.00")}, p95 {N(lat.P95, "0.00")}, max {N(lat.Max, "0.00")} ({s.DispatcherLatencyMs.Count} probes)   [MEASURED]");
        sb.AppendLine($"Process CPU while animating: {N(s.CpuPercentAnimation)} % of the machine   [MEASURED]");
        sb.AppendLine();
        sb.AppendLine($"== Idle phase ({N(s.IdleSeconds)} s, nothing should animate) ==");
        sb.AppendLine($"Frames rendered while idle: {s.IdleFrames}   [MEASURED]   (a playing visualizer legitimately renders frames)");
        sb.AppendLine($"Process CPU while idle: {N(s.CpuPercentIdle, "0.00")} % of the machine   [MEASURED]");
        sb.AppendLine();
        sb.AppendLine("== Memory ==");
        sb.AppendLine($"Working set {N(s.WorkingSetStartMb)} MB -> {N(s.WorkingSetEndMb)} MB   GC collections gen0/1/2: {s.Gc0}/{s.Gc1}/{s.Gc2}   allocated: {N(s.AllocatedMb)} MB   [MEASURED]");
        sb.AppendLine();
        sb.AppendLine("Not measured by this tool: GPU time per frame, input-to-photon latency, behaviour on other machines. Results are for this PC, this moment, this scenario only.");
        return sb.ToString();
    }
}
