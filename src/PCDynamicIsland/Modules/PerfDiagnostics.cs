using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Opt-in measurement session (tray "Run performance diagnostics", Settings button, CLI --perf). NOTHING runs unless started: no counters, no
/// Rendering handler. During a session it (1) subscribes to CompositionTarget.Rendering and records the time between rendered frames while the
/// caller's scripted animation scenario runs, (2) probes UI-dispatcher responsiveness with input-priority round trips, (3) samples process CPU,
/// working set and GC activity, then (4) watches an idle phase to prove nothing renders or burns CPU when nothing changes. Numbers are measured
/// facts, formatted by <see cref="PerfMath.Format"/>. Never run on Windows yet.
/// </summary>
public static class PerfDiagnostics
{
    public static bool Running { get; private set; }

    /// <param name="scenario">Runs on the UI thread; must start/drive animations for about <paramref name="animationSeconds"/> and return when done.</param>
    public static async Task<(PerfSession Session, string Report)> RunAsync(Dispatcher ui, Func<Task> scenario, string scenarioName, double animationSeconds = 10, double idleSeconds = 5)
    {
        if (Running) throw new InvalidOperationException("A diagnostics session is already running");
        Running = true;
        try
        {
            var proc = Process.GetCurrentProcess();
            int cores = Environment.ProcessorCount;
            double wsStart = proc.WorkingSet64 / 1048576.0;
            long alloc0 = GC.GetTotalAllocatedBytes(false);
            int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);

            // ---- animation phase
            var frames = new List<double>(1024);
            TimeSpan last = TimeSpan.MinValue;
            void OnRender(object? s, EventArgs e)
            {
                if (e is not RenderingEventArgs r) return;
                if (r.RenderingTime == last) return;                         // WPF may report the same frame twice
                if (last != TimeSpan.MinValue) frames.Add((r.RenderingTime - last).TotalMilliseconds);
                last = r.RenderingTime;
            }
            await ui.InvokeAsync(() => CompositionTarget.Rendering += OnRender);

            var latencies = new List<double>(256);
            var cpu0 = proc.TotalProcessorTime; var sw = Stopwatch.StartNew();
            using var stop = new System.Threading.CancellationTokenSource();
            var probe = Task.Run(async () =>
            {
                var t = new Stopwatch();
                while (!stop.IsCancellationRequested)
                {
                    t.Restart();
                    await ui.InvokeAsync(() => { }, DispatcherPriority.Input);
                    lock (latencies) latencies.Add(t.Elapsed.TotalMilliseconds);
                    try { await Task.Delay(50, stop.Token); } catch (TaskCanceledException) { }
                }
            });
            await ui.InvokeAsync(scenario).Task.Unwrap();
            double animWall = sw.Elapsed.TotalSeconds;
            proc.Refresh();
            double animCpu = (proc.TotalProcessorTime - cpu0).TotalSeconds;
            stop.Cancel(); await probe;

            // ---- idle phase: detach nothing yet, count frames that still arrive
            int framesBeforeIdle = frames.Count;
            var cpu1 = proc.TotalProcessorTime; sw.Restart();
            await Task.Delay(TimeSpan.FromSeconds(idleSeconds));
            double idleWall = sw.Elapsed.TotalSeconds;
            proc.Refresh();
            double idleCpu = (proc.TotalProcessorTime - cpu1).TotalSeconds;
            await ui.InvokeAsync(() => CompositionTarget.Rendering -= OnRender);
            int idleFrames = frames.Count - framesBeforeIdle;     // read after detaching: no race with the UI thread

            proc.Refresh();
            var animFrames = frames.GetRange(0, framesBeforeIdle);
            double desired = 0;
            try { desired = System.Windows.Media.Animation.Timeline.DesiredFrameRateProperty.GetMetadata(typeof(System.Windows.Media.Animation.Timeline)).DefaultValue is int d ? d : 0; } catch { }
            int tier = System.Windows.Media.RenderCapability.Tier >> 16;
            var session = new PerfSession(scenarioName, tier, animWall, animFrames, idleWall, idleFrames, latencies.ToArray(),
                PerfMath.CpuPercent(animCpu, animWall, cores), PerfMath.CpuPercent(idleCpu, idleWall, cores), wsStart, proc.WorkingSet64 / 1048576.0,
                GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2, (GC.GetTotalAllocatedBytes(false) - alloc0) / 1048576.0, desired, cores);
            return (session, PerfMath.Format(session));
        }
        finally { Running = false; }
    }
}
