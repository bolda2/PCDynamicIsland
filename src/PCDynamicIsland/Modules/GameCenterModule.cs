using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

public sealed record GameStarted(string Game, bool Boosted);
public sealed record GameTick(GameStats Stats);
public sealed record GameEnded(GameStats Stats, bool Boosted);
public sealed record GameHot(string Part, double Temp);

/// <summary>
/// Gaming center: notices a game running (by its process, checked every 5 s), switches Windows to the High performance power plan
/// while it runs (and back to your plan afterwards, also if the island closes), and measures ping (1.1.1.1), CPU / GPU temperatures
/// (Argus Monitor's data, when enabled) and GPU load every 5 s for the after-game report. FPS needs administrator rights and is not
/// measured. Closing heavy apps only ever happens on your click (<see cref="CloseApps"/>).
/// </summary>
public sealed class GameCenterModule : IIslandModule
{
    public string Name => "Gaming center";
    private IslandContext _ctx = null!;
    private Timer? _timer;
    private readonly ThermalModule _thermal;
    private readonly GpuStatsModule _gpu;
    private GameStats? _stats;
    private string? _process, _priorScheme;
    private bool _boosted, _warned;
    private int _busy;

    public GameStats? Current => _stats;
    public bool Boosted => _boosted;
    /// <summary>Process name of the game running now ("" = none).</summary>
    public string CurrentProcess => _process ?? "";

    public GameCenterModule(ThermalModule thermal, GpuStatsModule gpu) { _thermal = thermal; _gpu = gpu; }

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        _timer = new Timer(_ => _ = TickAsync(), null, 4000, 5000);
    }

    private async Task TickAsync()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            if (!_ctx.Settings.GameCenter) { if (_stats != null) End(); return; }
            string[] names;
            try { names = Process.GetProcesses().Select(p => { try { return p.ProcessName; } catch { return ""; } finally { p.Dispose(); } }).ToArray(); }
            catch { return; }
            var game = GameCenter.RunningGame(names);
            if (game != null && _stats == null) Begin(game);
            else if (game == null && _stats != null) { End(); return; }
            if (_stats == null) return;

            // measurements
            _stats.AddPing(await PingAsync());
            var t = _thermal.Latest;
            _stats.AddTemps(t?.CpuTemp, t?.GpuTemp);
            _stats.AddGpuLoad(t?.GpuLoad ?? _gpu.Fresh?.LoadPercent);
            _ctx.Bus.Publish(new GameTick(_stats));
            if (!_warned && GameCenter.TooHot(t?.CpuTemp, t?.GpuTemp))
            {
                _warned = true;
                bool gpuHot = t?.GpuTemp >= 85;
                _ctx.Bus.Publish(new GameHot(gpuHot ? "GPU" : "CPU", (gpuHot ? t?.GpuTemp : t?.CpuTemp) ?? 0));
            }
        }
        catch (Exception ex) { Logger.Error("Game center tick failed", ex); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    private void Begin(string process)
    {
        _process = process; _warned = false;
        _stats = new GameStats(GameCenter.Name(process), DateTime.UtcNow);
        _gpu.KeepSampling(true);
        if (_ctx.Settings.GameBoost) Boost(true);
        Logger.Info($"Game started: {_stats.Game}{(_boosted ? " (boost on)" : "")}");
        _ctx.Bus.Publish(new GameStarted(_stats.Game, _boosted));
    }

    private void End()
    {
        var s = _stats; if (s == null) return;
        bool boosted = _boosted;
        Boost(false);
        _gpu.KeepSampling(false);
        _stats = null; _process = null;
        Logger.Info($"Game ended: {s.Game}");
        _ctx.Bus.Publish(new GameEnded(s, boosted));
    }

    private static async Task<double?> PingAsync()
    {
        try
        {
            using var p = new Ping();
            var r = await p.SendPingAsync("1.1.1.1", 1500);
            return r.Status == IPStatus.Success ? r.RoundtripTime : null;
        }
        catch { return null; }
    }

    // ------------------------------------------------------------------ boost
    /// <summary>High performance power plan on (remembering yours) or back to yours.</summary>
    public void Boost(bool on)
    {
        try
        {
            if (on && !_boosted)
            {
                _priorScheme = GameCenter.ParseScheme(PowerCfg("/getactivescheme"));
                if (_priorScheme == GameCenter.HighPerformance) { _priorScheme = null; return; }
                PowerCfg("/setactive " + GameCenter.HighPerformance);
                _boosted = GameCenter.ParseScheme(PowerCfg("/getactivescheme")) == GameCenter.HighPerformance;
                if (!_boosted) Logger.Info("Boost: the High performance plan isn't available on this PC");
            }
            else if (!on && _boosted)
            {
                if (_priorScheme != null) PowerCfg("/setactive " + _priorScheme);
                _boosted = false; _priorScheme = null;
            }
        }
        catch (Exception ex) { Logger.Error("Power plan switch failed", ex); }
    }

    private static string PowerCfg(string args)
    {
        var psi = new ProcessStartInfo("powercfg", args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
        using var p = Process.Start(psi)!;
        string o = p.StandardOutput.ReadToEnd();
        p.WaitForExit(4000);
        return o;
    }

    /// <summary>The heavy apps that could be closed for the game right now.</summary>
    public static List<(string Name, long Bytes)> HeavyApps()
    {
        var list = new List<(string, long)>();
        foreach (var p in Process.GetProcesses())
        {
            try { list.Add((p.ProcessName, p.WorkingSet64)); } catch { }
            finally { p.Dispose(); }
        }
        return GameCenter.HeavyApps(list);
    }

    /// <summary>Closes these apps the friendly way (like clicking their X: they can ask to save). Only called from your click.</summary>
    public static int CloseApps(IEnumerable<string> names)
    {
        int n = 0;
        var set = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try { if (set.Contains(AppThemes.Normalize(p.ProcessName)) && p.MainWindowHandle != IntPtr.Zero && p.CloseMainWindow()) n++; }
            catch { }
            finally { p.Dispose(); }
        }
        return n;
    }

    public void Dispose()
    {
        _timer?.Dispose();
        Boost(false);           // never leave the PC on the gaming plan
    }
}
