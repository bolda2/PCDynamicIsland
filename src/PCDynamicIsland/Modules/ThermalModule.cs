using System;
using System.IO.MemoryMappedFiles;
using System.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>New temperatures (null reading = Argus Monitor's data API is not available).</summary>
public sealed record ThermalChanged(ThermalReading? Reading);
/// <summary>CPU or GPU stayed above the hot threshold for 15 seconds.</summary>
public sealed record ThermalAlert(string Part, double Temp);

/// <summary>
/// CPU / GPU temperatures from Argus Monitor (already running on many gaming PCs) through its documented shared-memory API: no admin
/// rights and no driver. Needs Argus Monitor > Settings > Data API enabled (version 6+); older versions without it are read from their CSV
/// measurement log instead (Settings > Logging). Reads every 2 s while the card is shown, every 5 s otherwise (one memory copy or the tail
/// of a small file, no polling of hardware). If Argus is not available it retries the Data API once a minute.
/// </summary>
public sealed class ThermalModule : IIslandModule
{
    public string Name => "Temperatures (Argus Monitor)";
    private IslandContext _ctx = null!;
    private Timer? _timer;
    private MemoryMappedFile? _mmf;
    private readonly byte[] _buf = new byte[ArgusData.Size];
    private IDisposable? _sub;
    private volatile bool _visible;
    private DateTime _nextOpen = DateTime.MinValue, _hotSince = DateTime.MaxValue, _lastAlert = DateTime.MinValue;

    public ThermalReading? Latest { get; private set; }

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        _sub = ctx.Bus.Subscribe<WidgetVisibility>(w => { _visible = w.Kind == IslandKind.Thermal; if (_visible) Tick(); });
        _timer = new Timer(_ => Tick(), null, 2000, 2000);
    }

    private int _skip;
    private void Tick()
    {
        try
        {
            if (!_visible && ++_skip % 3 != 0 && Latest != null) return;      // ~5 s while hidden
            var r = Read();
            bool changed = !Equals(r, Latest);
            Latest = r;
            if (changed) _ctx.Bus.Publish(new ThermalChanged(r));
            CheckHot(r);
        }
        catch (Exception ex) { Logger.Error("Thermal read failed", ex); }
    }

    /// <summary>The Data API first (Argus 6+); an older Argus without it still hands over its numbers through its CSV measurement log.</summary>
    private ThermalReading? Read() => ReadApi() ?? ArgusCsv.ReadLatest(ArgusCsv.DefaultPath, DateTime.UtcNow);

    private ThermalReading? ReadApi()
    {
        if (_mmf == null)
        {
            if (DateTime.UtcNow < _nextOpen) return null;
            try { _mmf = MemoryMappedFile.OpenExisting(ArgusData.MappingName, MemoryMappedFileRights.Read); }
            catch { _nextOpen = DateTime.UtcNow.AddMinutes(1); return null; }
        }
        try
        {
            Mutex? m = null;
            try { Mutex.TryOpenExisting(ArgusData.MutexName, out m); } catch { }
            bool held = false;
            try
            {
                if (m != null) try { held = m.WaitOne(50); } catch (AbandonedMutexException) { held = true; }
                using var view = _mmf.CreateViewAccessor(0, ArgusData.Size, MemoryMappedFileAccess.Read);
                view.ReadArray(0, _buf, 0, _buf.Length);
            }
            finally { if (held) m!.ReleaseMutex(); m?.Dispose(); }
            var r = ArgusData.Parse(_buf);
            if (r == null) { _mmf.Dispose(); _mmf = null; _nextOpen = DateTime.UtcNow.AddMinutes(1); }   // Argus closed or API switched off
            return r;
        }
        catch { _mmf?.Dispose(); _mmf = null; _nextOpen = DateTime.UtcNow.AddMinutes(1); return null; }
    }

    private void CheckHot(ThermalReading? r)
    {
        int limit = Math.Clamp(_ctx.Settings.ThermalAlertC, 60, 110);
        double cpu = r?.CpuTemp ?? 0, gpu = r?.GpuTemp ?? 0;
        if (Math.Max(cpu, gpu) < limit) { _hotSince = DateTime.MaxValue; return; }
        var now = DateTime.UtcNow;
        if (_hotSince == DateTime.MaxValue) _hotSince = now;
        if ((now - _hotSince).TotalSeconds >= 15 && (now - _lastAlert).TotalMinutes >= 10)
        {
            _lastAlert = now;
            _ctx.Bus.Publish(new ThermalAlert(cpu >= gpu ? "CPU" : "GPU", Math.Max(cpu, gpu)));
        }
    }

    public void Dispose() { _timer?.Dispose(); _sub?.Dispose(); _mmf?.Dispose(); }
}
