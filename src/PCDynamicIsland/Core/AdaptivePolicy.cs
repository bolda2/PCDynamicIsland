using System;

namespace PCDynamicIsland.Core;

/// <summary>Everything the adaptive engine looks at. All values are cheap to read and are sampled by the caller (no polling inside this class).</summary>
public sealed record AdaptiveInputs(
    bool Enabled, BatterySnapshot? Battery, int LowPercent,
    bool BatterySaverEnabled, bool BatterySaverOn,
    bool IdleEnabled, int IdleMinutes, TimeSpan IdleFor,
    bool NightEnabled, int NightStartHour, int NightEndHour, DateTime Now);

/// <summary>ReduceEffects: hide the visualizer + shorten animations. Dim: island opacity multiplier (1 = none). Reasons are for the log / tooltip.
/// IdleOnly: effects are reduced just because nobody has touched the PC (goal moments play in full anyway: you may well be watching).</summary>
public sealed record AdaptiveDecision(bool ReduceEffects, double Dim, string Reason, bool IdleOnly = false)
{
    public static readonly AdaptiveDecision None = new(false, 1.0, "");
}

/// <summary>Adaptive effects: the island drops its most expensive effects (audio visualizer, longer animations) when power or attention is scarce,
/// and dims at night. Pure decision logic; the App feeds it and applies the result.</summary>
public static class AdaptivePolicy
{
    public static bool ShouldReduceEffects(bool enabled, BatterySnapshot? b, int lowPercent) =>
        enabled && b is { HasBattery: true, PluggedIn: false } && b.Percent <= lowPercent;

    /// <summary>Animation-speed multiplier used while effects are reduced (&gt; 1 = shorter animations).</summary>
    public const double ReducedSpeedFactor = 1.5;
    public const double NightDim = 0.85;      // the island a little darker at night (a veil inside it; it never turns see-through)

    /// <summary>True when <paramref name="hour"/> is inside [start, end) - the window may wrap past midnight (23 -> 7). start == end means never.</summary>
    public static bool IsNight(int hour, int startHour, int endHour)
    {
        startHour = ((startHour % 24) + 24) % 24; endHour = ((endHour % 24) + 24) % 24;
        if (startHour == endHour) return false;
        return startHour < endHour ? hour >= startHour && hour < endHour : hour >= startHour || hour < endHour;
    }

    public static AdaptiveDecision Evaluate(AdaptiveInputs i)
    {
        if (!i.Enabled) return AdaptiveDecision.None;
        var reasons = new System.Collections.Generic.List<string>();
        bool reduce = false;
        if (ShouldReduceEffects(true, i.Battery, i.LowPercent)) { reduce = true; reasons.Add("low battery"); }
        if (i.BatterySaverEnabled && i.BatterySaverOn) { reduce = true; reasons.Add("Windows Battery Saver"); }
        if (i.IdleEnabled && i.IdleFor >= TimeSpan.FromMinutes(Math.Clamp(i.IdleMinutes, 1, 120))) { reduce = true; reasons.Add("no input"); }
        bool idleOnly = reasons.Count == 1 && reasons[0] == "no input";
        double dim = 1.0;
        if (i.NightEnabled && IsNight(i.Now.Hour, i.NightStartHour, i.NightEndHour)) { dim = NightDim; reasons.Add("night"); }
        return new AdaptiveDecision(reduce, dim, string.Join(", ", reasons), idleOnly);
    }
}
