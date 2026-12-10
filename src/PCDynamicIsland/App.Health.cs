using System;
using System.Diagnostics;
using System.Windows.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland;

public partial class App
{
    private DispatcherTimer? _health;
    private TimeSpan _healthCpu;
    private DateTime _healthAt;
    private (long Down, long Up) _healthNet;

    /// <summary>
    /// The island's own cost, written to the log every half hour (processor time, memory, network use), and the memory it isn't using is given
    /// back when you are away or a game runs: Task Manager shows what the island really needs instead of what it touched once.
    /// </summary>
    private void InitHealth()
    {
        NetUsage.Start();
        using (var p = Process.GetCurrentProcess()) _healthCpu = p.TotalProcessorTime;
        _healthAt = DateTime.UtcNow;
        _health = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(30) };
        _health.Tick += (_, _) => HealthTick();
        _health.Start();
        After(90, () => TrimMemory("after start-up"));
    }

    private void HealthTick()
    {
        try
        {
            using var p = Process.GetCurrentProcess();
            var now = DateTime.UtcNow; var cpu = p.TotalProcessorTime; var net = NetUsage.Total;
            double secs = Math.Max(1, (now - _healthAt).TotalSeconds);
            double pct = (cpu - _healthCpu).TotalSeconds / secs * 100 / Environment.ProcessorCount;
            Logger.Info($"Health, last {secs / 60:0} min: processor {pct:0.00} % of this PC, memory {p.WorkingSet64 >> 20} MB (private {p.PrivateMemorySize64 >> 20} MB), " +
                        $"network down {NetUsage.Size(net.Down - _healthNet.Down)} up {NetUsage.Size(net.Up - _healthNet.Up)}{(_gameLite ? ", game mode on" : "")}");
            _healthCpu = cpu; _healthAt = now; _healthNet = net;
        }
        catch (Exception ex) { Logger.Error("Health line failed", ex); }
        if (_gameLite || NativeMethods.IdleSeconds() >= 60) TrimMemory("while idle");
    }

    /// <summary>A collection and a trim of the working set: what the island hasn't touched lately goes back to Windows and comes back on demand.</summary>
    private static void TrimMemory(string why)
    {
        try
        {
            using var p = Process.GetCurrentProcess();
            long before = p.WorkingSet64 >> 20;
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: true);
            SetProcessWorkingSetSize(p.Handle, -1, -1);
            p.Refresh();
            Logger.Info($"Memory given back ({why}): {before} -> {p.WorkingSet64 >> 20} MB in use");
        }
        catch (Exception ex) { Logger.Error("Memory trim failed", ex); }
    }
}
