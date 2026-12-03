using System;
using System.Runtime.InteropServices;
using System.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// CPU load and RAM use for the System widget. Samples once per second ONLY while that widget is on screen
/// (the island publishes WidgetVisibility), so it costs nothing otherwise. Uses GetSystemTimes / GlobalMemoryStatusEx
/// (no performance-counter package, no admin rights). Only totals are read - no process or file information.
/// </summary>
public sealed class SystemStatsModule : IIslandModule
{
    public string Name => "System stats";
    private IslandContext _ctx = null!;
    private IDisposable? _sub;
    private Timer? _timer;
    private readonly SystemStatsCalculator _calc = new();
    private readonly object _gate = new();
    private bool _disposed;
    private SystemStatsChanged? _latest;
    private DateTime _latestUtc;

    /// <summary>Last sample if it is fresh (under 3 s old), otherwise null.</summary>
    public SystemStatsChanged? Fresh => _latest != null && (DateTime.UtcNow - _latestUtc).TotalSeconds < 3 ? _latest : null;

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        _sub = ctx.Bus.Subscribe<WidgetVisibility>(v => SetSampling(v.Kind == IslandKind.SystemStats));
        ctx.Settings.Changed += OnSettings;
    }

    private void OnSettings() { if (!_ctx.Settings.SystemWidget) SetSampling(false); }

    private void SetSampling(bool on)
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (on && _ctx.Settings.SystemWidget && _timer == null)
            {
                _calc.Reset();
                _timer = new Timer(_ => Sample(), null, 0, 1000);
            }
            else if (!on && _timer != null) { _timer.Dispose(); _timer = null; }
        }
    }

    private void Sample()
    {
        if (_disposed) return;
        try
        {
            if (!NativeMethods.GetSystemTimes(out ulong idle, out ulong kernel, out ulong user)) return;
            double? cpu = _calc.Update(new CpuTimes(idle, kernel, user));
            var m = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
            if (!NativeMethods.GlobalMemoryStatusEx(ref m)) return;
            ulong total = m.ullTotalPhys;
            ulong used = total > m.ullAvailPhys ? total - m.ullAvailPhys : 0;
            var snap = new SystemStatsChanged(cpu, SystemStatsCalculator.RamPercent(used, total), used, total);
            _latest = snap; _latestUtc = DateTime.UtcNow;
            _ctx.Bus.Publish(snap);
        }
        catch (Exception ex) { Logger.Error("System stats sample failed", ex); }
    }

    public void Dispose()
    {
        _disposed = true;
        if (_ctx != null) _ctx.Settings.Changed -= OnSettings;
        _sub?.Dispose();
        lock (_gate) { _timer?.Dispose(); _timer = null; }
    }
}
