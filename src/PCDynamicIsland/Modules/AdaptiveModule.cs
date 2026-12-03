using System;
using System.Runtime.InteropServices;
using System.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Feeds <see cref="AdaptivePolicy"/>: battery (from the bus), Windows Battery Saver (GetSystemPowerStatus), user idle time (GetLastInputInfo)
/// and the clock. Re-evaluated every 30 s by ONE timer, on battery changes and on settings changes; publishes <see cref="AdaptiveChanged"/>
/// only when the decision differs. The timer is only armed while at least one adaptive rule is switched on. Never run on Windows yet.
/// </summary>
public sealed class AdaptiveModule : IIslandModule
{
    public string Name => "Adaptive engine";
    private IslandContext _ctx = null!;
    private IDisposable? _sub;
    private Timer? _timer;
    private readonly object _gate = new();
    private BatterySnapshot? _battery;
    private AdaptiveDecision _last = AdaptiveDecision.None;
    private bool _disposed;
    public AdaptiveDecision Current => _last;

    public static bool AnyRuleOn(AppSettings s) => s.AdaptiveEffects || s.AdaptiveBatterySaver || s.AdaptiveIdleReduce || s.AdaptiveNightDim;

    /// <summary>Pure decision from the facts (the master "adaptive effects" switch only governs the low-battery rule, as before).</summary>
    public static AdaptiveDecision Decide(AppSettings s, BatterySnapshot? battery, bool batterySaverOn, TimeSpan idleFor, DateTime now) =>
        AdaptivePolicy.Evaluate(new AdaptiveInputs(AnyRuleOn(s), s.AdaptiveEffects ? battery : null, s.AdaptiveLowBatteryPercent,
            s.AdaptiveBatterySaver, batterySaverOn, s.AdaptiveIdleReduce, s.AdaptiveIdleMinutes, idleFor,
            s.AdaptiveNightDim, s.AdaptiveNightStartHour, s.AdaptiveNightEndHour, now));

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        _sub = ctx.Bus.Subscribe<BatteryChanged>(b => { _battery = b.Snapshot; Reevaluate(); });
        ctx.Settings.Changed += OnSettings;
        OnSettings();
    }

    private void OnSettings()
    {
        lock (_gate)
        {
            if (_disposed) return;
            bool want = AnyRuleOn(_ctx.Settings);
            if (want && _timer == null) _timer = new Timer(_ => Reevaluate(), null, 30_000, 30_000);
            else if (!want && _timer != null) { _timer.Dispose(); _timer = null; }
        }
        Reevaluate();
    }

    /// <summary>Evaluate now (cheap: two Win32 calls) and publish if the decision changed.</summary>
    public void Reevaluate()
    {
        if (_disposed || _ctx == null) return;
        try
        {
            var s = _ctx.Settings;
            bool saver = s.AdaptiveBatterySaver && IsBatterySaverOn();
            var idle = s.AdaptiveIdleReduce ? IdleTime() : TimeSpan.Zero;
            var d = Decide(s, _battery, saver, idle, DateTime.Now);
            lock (_gate) { if (d == _last) return; _last = d; }
            Logger.Info("Adaptive: " + (d.Reason.Length == 0 ? "normal" : d.Reason));
            _ctx.Bus.Publish(new AdaptiveChanged(d));
        }
        catch (Exception ex) { Logger.Error("Adaptive evaluation failed", ex); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct SystemPowerStatus { public byte AcLine, BatteryFlag, BatteryPercent, SystemStatusFlag; public int LifeTime, FullLifeTime; }
    [StructLayout(LayoutKind.Sequential)] private struct LastInputInfo { public uint Size, Time; }
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SystemPowerStatus s);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo i);

    private static bool IsBatterySaverOn() => GetSystemPowerStatus(out var p) && (p.SystemStatusFlag & 1) != 0;

    private static TimeSpan IdleTime()
    {
        var i = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref i)) return TimeSpan.Zero;
        return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - i.Time));
    }

    public void Dispose()
    {
        _disposed = true;
        if (_ctx != null) _ctx.Settings.Changed -= OnSettings;
        _sub?.Dispose();
        lock (_gate) { _timer?.Dispose(); _timer = null; }
    }
}
