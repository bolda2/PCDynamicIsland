using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace PCDynamicIsland.Core;

/// <summary>Numbers collected while a game runs, turned into the after-game report. Pure logic.</summary>
public sealed class GameStats
{
    public string Game { get; }
    public DateTime StartUtc { get; }
    private readonly List<double> _ping = new(), _cpuT = new(), _gpuT = new(), _gpuLoad = new();
    public int Lost { get; private set; }

    public GameStats(string game, DateTime startUtc) { Game = game; StartUtc = startUtc; }

    public void AddPing(double? ms) { if (ms is { } v) _ping.Add(v); else Lost++; }
    public void AddTemps(double? cpu, double? gpu) { if (cpu is > 0 and < 130) _cpuT.Add(cpu.Value); if (gpu is > 0 and < 130) _gpuT.Add(gpu.Value); }
    public void AddGpuLoad(double? pct) { if (pct is >= 0 and <= 100) _gpuLoad.Add(pct.Value); }

    public double? PingAvg => _ping.Count > 0 ? _ping.Average() : null;
    public double? PingMax => _ping.Count > 0 ? _ping.Max() : null;
    public double? CpuMax => _cpuT.Count > 0 ? _cpuT.Max() : null;
    public double? GpuMax => _gpuT.Count > 0 ? _gpuT.Max() : null;
    public double? GpuLoadAvg => _gpuLoad.Count > 0 ? _gpuLoad.Average() : null;
    public double? LastPing => _ping.Count > 0 ? _ping[^1] : null;
    public double? LastHottest => _gpuT.Count > 0 || _cpuT.Count > 0 ? Math.Max(_gpuT.Count > 0 ? _gpuT[^1] : 0, _cpuT.Count > 0 ? _cpuT[^1] : 0) : null;

    /// <summary>The lines of the after-game card, only what was really measured.</summary>
    public List<string> Report(DateTime nowUtc, bool boosted)
    {
        var l = new List<string>();
        if (PingAvg is { } pa) l.Add($"📶 Ping {Math.Round(pa)} ms on average · worst {Math.Round(PingMax!.Value)} ms" + (Lost > 0 ? $" · {Lost} lost" : ""));
        if (CpuMax != null || GpuMax != null)
            l.Add("🌡 Hottest: " + string.Join(" · ", new[] { CpuMax is { } c ? $"CPU {Math.Round(c)}°" : "", GpuMax is { } g ? $"GPU {Math.Round(g)}°" : "" }.Where(s => s.Length > 0)));
        if (GpuLoadAvg is { } gl) l.Add($"🎮 GPU busy {Math.Round(gl)}% on average");
        if (boosted) l.Add("⚡ Boost was on; power plan restored");
        return l;
    }

    public string Headline(DateTime nowUtc) => $"{Game} · {Formatters.Duration(nowUtc - StartUtc)}";
}

/// <summary>Game detection, the compact chip, heat warnings, Windows power plans and which heavy apps may be closed. Pure logic.</summary>
public static class GameCenter
{
    public const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";

    /// <summary>Friendly names for the games the island knows.</summary>
    public static string Name(string process) => AppThemes.Normalize(process) switch
    {
        "valorant-win64-shipping" or "valorant" => "VALORANT",
        "cs2" => "Counter-Strike 2",
        "fc25" or "fc26" or "fc27" or "eafc25" or "eafc26" or "eafc27" => "EA SPORTS FC",
        "r5apex" or "r5apex_dx12" => "Apex Legends",
        "fortniteclient-win64-shipping" => "Fortnite",
        "leagueoflegends" or "league of legends" => "League of Legends",
        "rocketleague" => "Rocket League",
        "minecraft" or "javaw" => "Minecraft",
        "gta5" or "gtav" => "GTA V",
        "eldenring" => "Elden Ring",
        var p => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(p),
    };

    /// <summary>The first running game among the process names (null = none).</summary>
    public static string? RunningGame(IEnumerable<string> processes) => processes.FirstOrDefault(Awareness.IsGame);

    /// <summary>"🎮 1:12 · 64° · 24 ms" for the resting island (parts that are unknown are left out).</summary>
    public static string Chip(TimeSpan played, double? hottest, double? ping)
    {
        var parts = new List<string> { "🎮 " + (played.TotalHours >= 1 ? $"{(int)played.TotalHours}:{played.Minutes:00}h" : $"{Math.Max(1, (int)played.TotalMinutes)}m") };
        if (hottest is { } t) parts.Add($"{Math.Round(t)}°");
        if (ping is { } p) parts.Add($"{Math.Round(p)} ms");
        return string.Join(" · ", parts);
    }

    /// <summary>A part is too hot for gaming: CPU from 90°, GPU from 85° (warned once per session per part).</summary>
    public static bool TooHot(double? cpu, double? gpu) => cpu >= 90 || gpu >= 85;

    /// <summary>The GUID in "Power Scheme GUID: 381b4222-...  (Balanced)".</summary>
    public static string? ParseScheme(string powercfgOutput)
    {
        var m = Regex.Match(powercfgOutput, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
        return m.Success ? m.Value.ToLowerInvariant() : null;
    }

    private static readonly HashSet<string> Closable = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "brave", "opera", "firefox", "teams", "ms-teams", "slack", "code", "devenv", "postman", "whatsapp", "telegram",
        "onedrive", "notion", "figma", "photoshop", "premiere pro", "afterfx", "handbrake", "obs64", "iptvsmarterspro", "vlc",
    };

    /// <summary>Apps worth closing for a game: known non-essential apps using at least <paramref name="minBytes"/> (all their processes
    /// added up), the biggest first. Voice chat, launchers and the game itself are never suggested.</summary>
    public static List<(string Name, long Bytes)> HeavyApps(IEnumerable<(string Process, long Bytes)> processes, long minBytes = 500L << 20, int max = 3) =>
        processes.Where(p => Closable.Contains(AppThemes.Normalize(p.Process)))
            .GroupBy(p => AppThemes.Normalize(p.Process))
            .Select(g => (Name: g.Key, Bytes: g.Sum(x => x.Bytes)))
            .Where(x => x.Bytes >= minBytes)
            .OrderByDescending(x => x.Bytes).Take(max).ToList();

    public static string Size(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : $"{bytes >> 20} MB";
}
