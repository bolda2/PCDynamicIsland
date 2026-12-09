using System;

namespace PCDynamicIsland.Core;

/// <summary>For an island that lets the mouse through: resting the mouse still on it for a moment opens it up for use; moving away
/// closes it again. Passing over it, or holding a button (dragging, selecting) never opens it. Pure.</summary>
public sealed class PeekGesture
{
    public const double RestMs = 700, LeaveMs = 450;
    private const int Drift = 10;
    private DateTime? _since, _awaySince;
    private int _x, _y, _lastX = int.MinValue, _lastY;
    private bool _came;        // the mouse moved here itself: a card popping up under a resting mouse doesn't count

    public enum Step { None, Open, Close }

    public bool Open { get; private set; }

    public void Reset() { Open = false; _came = false; _since = _awaySince = null; }

    public Step Tick(DateTime now, bool over, int x, int y, bool button)
    {
        bool moved = _lastX != int.MinValue && Math.Abs(x - _lastX) + Math.Abs(y - _lastY) > 2;
        _lastX = x; _lastY = y;
        if (!over) _came = false;
        else if (moved) _came = true;
        if (Open)
        {
            if (over || button) { _awaySince = null; return Step.None; }
            _awaySince ??= now;
            if ((now - _awaySince.Value).TotalMilliseconds < LeaveMs) return Step.None;
            Reset();
            return Step.Close;
        }
        if (!over || button || !_came) { _since = null; return Step.None; }
        if (_since == null || Math.Abs(x - _x) + Math.Abs(y - _y) > Drift) { _since = now; _x = x; _y = y; return Step.None; }
        if ((now - _since.Value).TotalMilliseconds < RestMs) return Step.None;
        Open = true;
        _since = null;
        return Step.Open;
    }
}
