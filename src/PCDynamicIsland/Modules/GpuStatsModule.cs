using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// GPU load + VRAM for the GPU widget, from the same performance counters Task Manager uses ("GPU Engine" utilisation, "GPU Adapter Memory"
/// dedicated usage) through PDH P/Invoke (no NuGet package, no admin). Samples once per second ONLY while the card is on screen. Temperature,
/// clocks and fan speed are not available from these counters and are not shown. VRAM total / name come from the display-class registry key
/// with the largest HardwareInformation.qwMemorySize (the discrete GPU on hybrid systems). NEVER run on Windows yet; PDH struct layout is x64-only.
/// </summary>
public sealed class GpuStatsModule : IIslandModule
{
    public string Name => "GPU stats";
    private IslandContext _ctx = null!;
    private IDisposable? _sub;
    private Timer? _timer;
    private readonly object _gate = new();
    private bool _disposed;
    private IntPtr _query, _engine, _mem;
    private string _gpuName = "GPU"; private ulong? _vram;
    private GpuStatsChanged? _latest; private DateTime _latestUtc;
    public GpuStatsChanged? Fresh => _latest != null && (DateTime.UtcNow - _latestUtc).TotalSeconds < 3 ? _latest : null;
    /// <summary>True when the counters could not be opened (shown honestly on the card).</summary>
    public bool Unavailable { get; private set; }

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        _sub = ctx.Bus.Subscribe<WidgetVisibility>(v => { _widget = v.Kind == IslandKind.GpuStats; SetSampling(_widget || _forced); });
        ctx.Settings.Changed += OnSettings;
    }

    private bool _widget, _forced;
    private readonly System.Collections.Generic.HashSet<string> _keepers = new();

    /// <summary>Keep the counters running (a game is on: the gaming center reads the GPU load).</summary>
    public void KeepSampling(bool on, string who = "game")
    {
        lock (_keepers) { if (on) _keepers.Add(who); else _keepers.Remove(who); _forced = _keepers.Count > 0; }
        SetSampling(_widget || _forced);
    }

    private void OnSettings() { if (!_ctx.Settings.GpuWidget) SetSampling(false); }

    private void SetSampling(bool on)
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (on && (_ctx.Settings.GpuWidget || _forced) && _timer == null)
            {
                if (!OpenCounters()) { Unavailable = true; return; }
                _timer = new Timer(_ => Sample(), null, 1000, 1000);
            }
            else if (!on && _timer != null) { _timer.Dispose(); _timer = null; CloseCounters(); }
        }
    }

    private bool OpenCounters()
    {
        if (_query != IntPtr.Zero) return true;
        try
        {
            if (Pdh.PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0) { _query = IntPtr.Zero; return false; }
            if (Pdh.PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _engine) != 0) { CloseCounters(); return false; }
            Pdh.PdhAddEnglishCounterW(_query, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out _mem);   // optional
            Pdh.PdhCollectQueryData(_query);                                                                      // baseline for rate counters
            ReadRegistry();
            Unavailable = false;
            return true;
        }
        catch (Exception ex) { Logger.Error("GPU counters open failed", ex); CloseCounters(); return false; }
    }

    private void CloseCounters()
    {
        if (_query != IntPtr.Zero) { try { Pdh.PdhCloseQuery(_query); } catch { } }
        _query = _engine = _mem = IntPtr.Zero;
    }

    private void ReadRegistry()
    {
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11cd-bfc1-08002be10318}");
            if (cls == null) return;
            ulong best = 0;
            foreach (var n in cls.GetSubKeyNames())
            {
                using var k = cls.OpenSubKey(n);
                var size = GpuStatsLogic.ParseVramBytes(k?.GetValue("HardwareInformation.qwMemorySize"));
                if (size is { } s && s > best) { best = s; _vram = s; _gpuName = k?.GetValue("DriverDesc") as string ?? "GPU"; }
            }
        }
        catch (Exception ex) { Logger.Info("GPU registry read failed: " + ex.GetType().Name); }
    }

    private void Sample()
    {
        lock (_gate)
        {
            if (_disposed || _query == IntPtr.Zero) return;
            try
            {
                if (Pdh.PdhCollectQueryData(_query) != 0) return;
                var loads = GpuStatsLogic.AggregateLoad(Pdh.ReadArray(_engine));
                var mems = _mem != IntPtr.Zero ? GpuStatsLogic.AggregateMemory(Pdh.ReadArray(_mem)) : new List<GpuStatsLogic.AdapterMemory>();
                string? luid = GpuStatsLogic.PickAdapter(loads, mems);
                double? load = null; ulong? used = null;
                foreach (var l in loads) if (l.Luid == luid) load = l.LoadPercent;
                foreach (var m in mems) if (m.Luid == luid) used = m.DedicatedUsedBytes;
                var snap = new GpuStatsChanged(_gpuName, load, used, _vram);
                _latest = snap; _latestUtc = DateTime.UtcNow;
                _ctx.Bus.Publish(snap);
            }
            catch (Exception ex) { Logger.Error("GPU sample failed", ex); }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        if (_ctx != null) _ctx.Settings.Changed -= OnSettings;
        _sub?.Dispose();
        lock (_gate) { _timer?.Dispose(); _timer = null; CloseCounters(); }
    }

    private static class Pdh
    {
        private const uint PDH_FMT_DOUBLE = 0x200, PDH_MORE_DATA = 0x800007D2;
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] public static extern uint PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] public static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")] public static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")] public static extern uint PdhCloseQuery(IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);

        /// <summary>(instance name, value) for every instance. PDH_FMT_COUNTERVALUE_ITEM_W on x64 = name ptr (8), CStatus (4 + 4 pad), double (8) = 24 bytes.</summary>
        public static List<(string, double)> ReadArray(IntPtr counter)
        {
            var list = new List<(string, double)>();
            uint size = 0, count;
            if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref size, out count, IntPtr.Zero) != PDH_MORE_DATA || size == 0) return list;
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref size, out count, buf) != 0) return list;
                int stride = IntPtr.Size + 16;
                for (int i = 0; i < count; i++)
                {
                    IntPtr item = IntPtr.Add(buf, i * stride);
                    string? name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item));
                    uint status = (uint)Marshal.ReadInt32(item, IntPtr.Size);
                    if (name == null || (status != 0 && status != 1)) continue;   // PDH_CSTATUS_VALID_DATA / NEW_DATA
                    double v = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, IntPtr.Size + 8));
                    list.Add((name, v));
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            return list;
        }
    }
}
