using System;
using System.Collections.Generic;

namespace PCDynamicIsland.Core;

/// <summary>One program (all its processes together): memory, share of the processor and how many processes.</summary>
public sealed record ProcUse(string Name, long Bytes, double Cpu, int Count);
public sealed record DriveUse(string Name, long Free, long Total)
{
    public double FreeShare => Total > 0 ? (double)Free / Total : 1;
}
/// <summary>Something that starts with Windows; <paramref name="Enabled"/> false when switched off in Task Manager.</summary>
public sealed record StartupApp(string Name, bool Enabled);

/// <summary>A reading of the PC at one moment: what "Ask your PC" and the weekly doctor talk about. Stays on this PC.</summary>
public sealed record PcSnapshot(
    double Cpu, long RamUsed, long RamTotal, IReadOnlyList<ProcUse> TopRam, IReadOnlyList<ProcUse> TopCpu, IReadOnlyList<DriveUse> Drives,
    TimeSpan Uptime, IReadOnlyList<StartupApp> Startup, double? CpuTemp, double? GpuTemp, double? Ping, long TempFiles, long OldDownloads,
    bool RestartPending)
{
    public double RamShare => RamTotal > 0 ? (double)RamUsed / RamTotal : 0;
}

/// <summary>An answer: a headline, lines under it, and buttons that open the right Windows page (label, what to open).</summary>
public sealed record PcAnswer(string Title, IReadOnlyList<string> Lines, IReadOnlyList<(string Label, string Open)> Actions, CheckCard? Card = null, IReadOnlyList<MemoryHit>? Hits = null);

/// <summary>One thing found in the memory: a title, when and from where, what Open opens (a link or a file, "" = nothing) and what Copy copies.</summary>
public sealed record MemoryHit(string Title, string Detail, string Open, string Copy);

public static class PcText
{
    /// <summary>Latin text kept in its own left-to-right order inside an Arabic sentence ("28.8 GB", not "GB 28.8"): left-to-right
    /// marks around it (WPF follows these, not the embedding controls).</summary>
    public static string Ltr(string s) => "\u200E" + s + "\u200E";

    /// <summary>"13.2 GB", "850 MB".</summary>
    public static string Size(long bytes) => Ltr(bytes >= 1L << 30 ? (bytes / (double)(1L << 30)).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " GB"
        : Math.Max(1, bytes >> 20) + " MB");

    public static string Percent(double share) => Ltr(Math.Round(share * 100).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%");

    public static string Degrees(double c) => Ltr(c.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "°");

    /// <summary>Without the direction marks (for a value drawn on its own).</summary>
    public static string Plain(string s) => s.Trim('\u200E');

    /// <summary>"3 أيام و4 ساعات", "5 ساعات", "12 دقيقة".</summary>
    public static string Span(TimeSpan t) => t.TotalDays >= 1 ? $"{Days((int)t.TotalDays)}{(t.Hours > 0 ? " و" + Hours(t.Hours) : "")}"
        : t.TotalHours >= 1 ? Hours((int)t.TotalHours) : $"{Math.Max(1, (int)t.TotalMinutes)} دقيقة";

    public static string Days(int n) => n == 1 ? "يوم" : n == 2 ? "يومين" : n <= 10 ? $"{n} أيام" : $"{n} يوم";
    public static string Hours(int n) => n == 1 ? "ساعة" : n == 2 ? "ساعتين" : n <= 10 ? $"{n} ساعات" : $"{n} ساعة";
}
