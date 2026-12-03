using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Battery percentage / charging state through System.Windows.Forms.PowerStatus (Win32 GetSystemPowerStatus).
/// Polls every 30 s and reacts instantly to Windows power-status events. Nothing runs when the widget is off;
/// on PCs without a battery it reports HasBattery = false and publishes nothing noisy.
/// </summary>
public sealed class BatteryModule : IIslandModule
{
    public string Name => "Battery";
    private IslandContext _ctx = null!;
    private Timer? _timer;
    private readonly BatteryTracker _tracker = new();
    private BatterySnapshot? _last;
    private readonly object _gate = new();
    private bool _disposed;

    public BatterySnapshot? Latest => _last;

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        ctx.Settings.Changed += Apply;
        SystemEvents.PowerModeChanged += OnPower;
        Apply();
    }

    private void Apply()
    {
        if (_disposed) return;
        bool want = _ctx.Settings.BatteryWidget || _ctx.Settings.AlwaysShowBattery;   // the always-visible chip needs the readings too
        if (want && _timer == null) _timer = new Timer(_ => Poll(), null, 0, 30_000);
        else if (!want && _timer != null) { _timer.Dispose(); _timer = null; }
    }

    private void OnPower(object? s, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.StatusChange && _timer != null) _ = Task.Run(Poll);
    }

    /// <summary>Current reading (also used for on-demand display).</summary>
    public BatterySnapshot Read()
    {
        var ps = System.Windows.Forms.SystemInformation.PowerStatus;
        var charge = ps.BatteryChargeStatus;
        bool has = (charge & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0
                   && charge != System.Windows.Forms.BatteryChargeStatus.Unknown;
        int pct = has ? (int)Math.Round(Math.Clamp(ps.BatteryLifePercent, 0f, 1f) * 100) : 100;
        bool plugged = ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
        bool charging = (charge & System.Windows.Forms.BatteryChargeStatus.Charging) != 0;
        TimeSpan? rem = ps.BatteryLifeRemaining > 0 ? TimeSpan.FromSeconds(ps.BatteryLifeRemaining) : null;
        return new BatterySnapshot(has, pct, plugged, charging, rem);
    }

    private void Poll()
    {
        if (_disposed) return;
        try
        {
            lock (_gate)
            {
                var cur = Read();
                string reason = _tracker.Update(cur, _ctx.Settings.BatteryLowPercent);
                bool changed = _last == null || _last.Percent != cur.Percent || _last.PluggedIn != cur.PluggedIn
                               || _last.Charging != cur.Charging || _last.HasBattery != cur.HasBattery;
                _last = cur;
                if (changed || reason != "update") _ctx.Bus.Publish(new BatteryChanged(cur, reason));
            }
        }
        catch (Exception ex) { Logger.Error("Battery poll failed", ex); }
    }

    public void Dispose()
    {
        _disposed = true;
        if (_ctx != null) _ctx.Settings.Changed -= Apply;
        SystemEvents.PowerModeChanged -= OnPower;
        _timer?.Dispose();
    }
}
