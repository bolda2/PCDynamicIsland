using System;

namespace PCDynamicIsland.Core;

/// <summary>Decides which battery event (if any) a new reading represents. Low/critical fire once per discharge.</summary>
public sealed class BatteryTracker
{
    private BatterySnapshot? _prev;
    private bool _lowFired, _critFired;

    /// <returns>update | plugged | unplugged | low | critical</returns>
    public string Update(BatterySnapshot cur, int lowPercent)
    {
        lowPercent = Math.Clamp(lowPercent, 5, 50);
        int crit = Math.Max(3, lowPercent / 2);
        string reason = "update";
        if (!cur.HasBattery) { _prev = cur; return reason; }
        if (_prev == null)    // first reading: establish state silently
        {
            _lowFired = !cur.PluggedIn && cur.Percent <= lowPercent;
            _critFired = !cur.PluggedIn && cur.Percent <= crit;
            _prev = cur;
            return reason;
        }
        if (cur.PluggedIn != _prev.PluggedIn) reason = cur.PluggedIn ? "plugged" : "unplugged";
        if (cur.PluggedIn || cur.Percent > lowPercent + 5) { _lowFired = false; _critFired = false; }
        else if (cur.Percent <= crit && !_critFired) { _critFired = true; _lowFired = true; reason = "critical"; }
        else if (cur.Percent <= lowPercent && !_lowFired) { _lowFired = true; reason = "low"; }
        _prev = cur;
        return reason;
    }
}
