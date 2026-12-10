using System;

namespace PCDynamicIsland.Core;

/// <summary>
/// "Budge out of the way": with click-through on, a click that goes through the resting island onto the app under it means you are working
/// there. The island steps aside (to the edge), stays away while you carry on clicking or typing, and comes back four seconds after you
/// stop. It remembers the place: a second click under it in the same window within two minutes keeps it away until the window changes or
/// you leave the PC alone for 90 seconds. Pure: the window feeds it what the mouse and keyboard did.
/// </summary>
public sealed class Sidestep
{
    public const double BackAfterSeconds = 4, LatchIdleSeconds = 90, RememberSeconds = 120;

    public enum Step { None, Tuck, Return }

    private bool _wasDown;
    private DateTime _lastActivity, _lastTuckAt = DateTime.MinValue;
    private long _lastTuckWindow, _latchWindow;

    public bool Tucked { get; private set; }
    public bool Latched { get; private set; }
    public double BackAfter { get; set; } = BackAfterSeconds;

    /// <summary>One look (about every 120 ms): is the island at rest and out in the open, is the mouse over it, is a button down, are keys being
    /// pressed (the keyboard, not the mouse), and which window is in front.</summary>
    public Step Tick(DateTime now, bool atRest, bool overIsland, bool buttonDown, bool typing, long window)
    {
        bool press = buttonDown && !_wasDown;
        _wasDown = buttonDown;
        if (!Tucked)
        {
            if (!(atRest && overIsland && press)) return Step.None;
            Latched = window == _lastTuckWindow && (now - _lastTuckAt).TotalSeconds < RememberSeconds;      // the same place again: it stays away
            _lastTuckWindow = _latchWindow = window; _lastTuckAt = now; _lastActivity = now;
            Tucked = true;
            return Step.Tuck;
        }
        if (press || buttonDown || typing) _lastActivity = now;                // the work goes on
        double idle = (now - _lastActivity).TotalSeconds;
        if (Latched)
        {
            if (window != _latchWindow || idle >= LatchIdleSeconds) { Release(); return Step.Return; }
            return Step.None;
        }
        if (idle < BackAfter) return Step.None;
        Release();
        return Step.Return;
    }

    public void Release() { Tucked = false; Latched = false; }
    public void Reset() { Release(); _wasDown = false; _lastTuckAt = DateTime.MinValue; }
}
