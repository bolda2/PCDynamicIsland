using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Shared engine of the mouse and headset battery widgets. A self-rescheduling one-shot timer (no overlapping scans) polls the providers:
/// every 60 s normally, every 10 s while this widget is on screen, and immediately when it becomes visible. Results go through
/// <see cref="DeviceBatteryRegistry"/> (merge, disconnect memory) and <see cref="DeviceBatteryTracker"/> (low / connect / disconnect alerts).
/// A scan that times out is discarded (devices are NOT marked disconnected because of a slow scan). Does no work when its widget is off.
/// Never run on Windows yet.
/// </summary>
internal abstract class DeviceBatteryModuleBase : IIslandModule
{
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(60), Visible = TimeSpan.FromSeconds(10),
        FirstDelay = TimeSpan.FromSeconds(3), ScanTimeout = TimeSpan.FromSeconds(15);

    public abstract string Name { get; }
    protected abstract DeviceKind Kind { get; }
    protected abstract bool WidgetOn(AppSettings s);
    protected abstract bool NotificationsOn(AppSettings s);
    protected abstract int LowPercent(AppSettings s);
    /// <summary>Run the providers allowed by the settings; each must swallow its own failures.</summary>
    protected abstract Task<List<DeviceBatteryReading>> ScanProvidersAsync(AppSettings s);

    private IslandContext _ctx = null!;
    private IDisposable? _sub;
    private Timer? _timer;
    private readonly object _gate = new();
    private readonly DeviceBatteryRegistry _registry = new();
    private readonly DeviceBatteryTracker _tracker = new();
    private IReadOnlyList<DeviceBatteryReading> _latest = Array.Empty<DeviceBatteryReading>();
    private bool _disposed, _visible, _scanning, _hasScanned;

    /// <summary>Devices known right now (empty until the first scan finishes).</summary>
    public IReadOnlyList<DeviceBatteryReading> Latest => _latest;
    public bool HasScanned => _hasScanned;

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        var widgetKind = DeviceCards.WidgetKind(Kind);
        _sub = ctx.Bus.Subscribe<WidgetVisibility>(v =>
        {
            bool now = v.Kind == widgetKind;
            bool wasVisible = _visible;
            _visible = now;
            if (now && !wasVisible && WidgetOn(_ctx.Settings)) Schedule(TimeSpan.Zero);
        });
        ctx.Settings.Changed += OnSettings;
        if (WidgetOn(ctx.Settings)) Schedule(FirstDelay);
    }

    private void OnSettings()
    {
        if (_disposed) return;
        if (!WidgetOn(_ctx.Settings))
        {
            lock (_gate) { _timer?.Dispose(); _timer = null; }
            _tracker.Reset();
            return;
        }
        bool idle;
        lock (_gate) idle = _timer == null && !_scanning;
        if (idle) Schedule(TimeSpan.FromSeconds(1));   // just enabled, or provider switches changed
    }

    private void Schedule(TimeSpan due)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _timer?.Dispose();
            _timer = new Timer(_ => _ = RunAsync(), null, due, Timeout.InfiniteTimeSpan);
        }
    }

    private async Task RunAsync()
    {
        lock (_gate) { if (_disposed || _scanning) return; _scanning = true; }
        try
        {
            var s = _ctx.Settings;
            if (!WidgetOn(s)) return;
            var scan = ScanProvidersAsync(s);
            if (await Task.WhenAny(scan, Task.Delay(ScanTimeout)).ConfigureAwait(false) != scan)
            {
                Logger.Info($"{Name}: scan timed out, result discarded");
            }
            else Apply(await scan.ConfigureAwait(false));
        }
        catch (Exception ex) { Logger.Error($"{Name} scan failed", ex); }
        finally
        {
            lock (_gate)
            {
                _scanning = false;
                if (!_disposed && WidgetOn(_ctx.Settings)) { _timer?.Dispose(); _timer = new Timer(_ => _ = RunAsync(), null, _visible ? Visible : Idle, Timeout.InfiniteTimeSpan); }
            }
        }
    }

    private void Apply(List<DeviceBatteryReading> scan)
    {
        var s = _ctx.Settings;
        var list = _registry.Apply(scan, DateTime.UtcNow);
        _hasScanned = true;
        bool changed = !list.SequenceEqual(_latest);
        _latest = list;
        if (changed) _ctx.Bus.Publish(new DeviceBatteriesChanged(Kind, list));
        if (NotificationsOn(s))
            foreach (var alert in _tracker.Update(list, LowPercent(s), true))
                _ctx.Bus.Publish(new DeviceBatteryAlerted(alert));
    }

    // Test hooks (the tests project sees internals): run one scan without starting the timer or the bus subscription.
    internal void InitForTest(IslandContext ctx) => _ctx = ctx;
    internal Task RunOnceForTest() => RunAsync();

    public void Dispose()
    {
        _disposed = true;
        if (_ctx != null) _ctx.Settings.Changed -= OnSettings;
        _sub?.Dispose();
        lock (_gate) { _timer?.Dispose(); _timer = null; }
    }
}
