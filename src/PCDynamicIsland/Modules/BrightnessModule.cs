using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Screen brightness of EXTERNAL monitors through DDC/CI (dxva2 high-level monitor API). Reads/writes only on request (card shown or button
/// pressed), on a background thread, with a 200 ms debounce so repeated clicks send ONE command. Monitors without DDC/CI (and laptop
/// internal panels, which need WMI) report "not supported" - nothing is faked. The first monitor that answers is used.
/// NEVER run on Windows yet (P/Invoke layouts: PHYSICAL_MONITOR is packed, 8-byte handle + 128 UTF-16 chars).
/// </summary>
public sealed class BrightnessModule : IIslandModule
{
    public string Name => "Brightness";
    private IslandContext _ctx = null!;
    private Timer? _debounce;
    private int _pendingDelta;
    private readonly object _gate = new();
    private bool _disposed;
    public int? LastPercent { get; private set; }
    public bool Unsupported { get; private set; }

    public void Start(IslandContext ctx) => _ctx = ctx;

    /// <summary>Read the current brightness in the background and publish <see cref="BrightnessChanged"/>.</summary>
    public void Refresh() => Task.Run(() => Publish(Run(0)));

    /// <summary>Queue a relative change in percent points; several calls within 200 ms are summed into one command.</summary>
    public void Adjust(int deltaPercent)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _pendingDelta += deltaPercent;
            _debounce?.Dispose();
            _debounce = new Timer(_ => { int d; lock (_gate) { d = _pendingDelta; _pendingDelta = 0; } Publish(Run(d)); }, null, 200, Timeout.Infinite);
        }
    }

    private int? _pendingAbs;

    /// <summary>Sets brightness to an absolute percent (debounced while a slider is dragged).</summary>
    public void SetPercent(int percent)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _pendingAbs = Math.Clamp(percent, 0, 100); _pendingDelta = 0;
            LastPercent = _pendingAbs;
            _debounce?.Dispose();
            _debounce = new Timer(_ => { int? a; lock (_gate) { a = _pendingAbs; _pendingAbs = null; } if (a is { } v) Publish(Run(0, v)); }, null, 120, Timeout.Infinite);
        }
    }

    private void Publish((int? pct, string name, bool ok) r)
    {
        LastPercent = r.pct; Unsupported = !r.ok;
        _ctx.Bus.Publish(new BrightnessChanged(r.pct, r.name));
    }

    /// <summary>delta 0 = read only. Returns (percent after the operation, monitor description, supported).</summary>
    private (int?, string, bool) Run(int delta, int? absolute = null)
    {
        try
        {
            int step = Math.Clamp(_ctx.Settings.BrightnessStep, 1, 50);
            var handles = new List<IntPtr>();
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr dc, ref Native.RECT r, IntPtr d) => { handles.Add(h); return true; }, IntPtr.Zero);
            foreach (var hMon in handles)
            {
                if (!Native.GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint n) || n == 0) continue;
                var arr = new Native.PHYSICAL_MONITOR[n];
                if (!Native.GetPhysicalMonitorsFromHMONITOR(hMon, n, arr)) continue;
                try
                {
                    foreach (var pm in arr)
                    {
                        if (!Native.GetMonitorBrightness(pm.hPhysicalMonitor, out uint min, out uint cur, out uint max) || max <= min) continue;
                        int pct = BrightnessLogic.ToPercent(cur, min, max);
                        if (absolute is { } abs)
                        {
                            if (Native.SetMonitorBrightness(pm.hPhysicalMonitor, BrightnessLogic.FromPercent(abs, min, max))) pct = abs;
                        }
                        else if (delta != 0)
                        {
                            int target = BrightnessLogic.Step(pct, delta > 0 ? step : -step, step) ;
                            // several clicks were summed: apply the remaining multiples of the step
                            int extra = Math.Abs(delta) / step - 1;
                            for (int i = 0; i < extra; i++) target = BrightnessLogic.Step(target, delta > 0 ? step : -step, step);
                            if (Native.SetMonitorBrightness(pm.hPhysicalMonitor, BrightnessLogic.FromPercent(target, min, max))) pct = target;
                        }
                        return (pct, string.IsNullOrWhiteSpace(pm.szPhysicalMonitorDescription) ? "Monitor" : pm.szPhysicalMonitorDescription, true);
                    }
                }
                finally { Native.DestroyPhysicalMonitors(n, arr); }
            }
        }
        catch (Exception ex) { Logger.Error("Brightness (DDC/CI) failed", ex); }
        return (null, "", false);
    }

    public void Dispose() { lock (_gate) { _disposed = true; _debounce?.Dispose(); _debounce = null; } }

    private static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Unicode)]
        public struct PHYSICAL_MONITOR
        {
            public IntPtr hPhysicalMonitor;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
        }
        public delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data);
        [DllImport("user32.dll")] public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
        [DllImport("dxva2.dll")] public static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);
        [DllImport("dxva2.dll")] public static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count, [Out] PHYSICAL_MONITOR[] monitors);
        [DllImport("dxva2.dll")] public static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max);
        [DllImport("dxva2.dll")] public static extern bool SetMonitorBrightness(IntPtr h, uint value);
        [DllImport("dxva2.dll")] public static extern bool DestroyPhysicalMonitors(uint count, [In] PHYSICAL_MONITOR[] monitors);
    }
}
