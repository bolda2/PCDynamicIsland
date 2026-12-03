using System;

namespace PCDynamicIsland.Core;

/// <summary>Turns cumulative byte counters into bytes/second. Counter resets / removed adapters never yield negative speeds.</summary>
/// <summary>Exponential smoothing of the displayed speeds (alpha 0.5 = about a 2 s response) so the numbers glide instead of jumping every second.</summary>
public sealed class SpeedSmoother
{
    private readonly double _alpha; private double _d, _u; private bool _has;
    public SpeedSmoother(double alpha = 0.5) => _alpha = Math.Clamp(alpha, 0.05, 1.0);
    public void Reset() { _has = false; _d = _u = 0; }
    public (double Down, double Up) Next(double down, double up)
    {
        if (!_has) { _has = true; _d = down; _u = up; return (_d, _u); }
        _d += _alpha * (down - _d); _u += _alpha * (up - _u);
        if (_d < 1) _d = 0; if (_u < 1) _u = 0;            // decay to a clean zero instead of "0.0 KB/s" forever
        return (_d, _u);
    }
}

public sealed class NetworkSpeedCalculator
{
    private long _rx, _tx;
    private DateTime _t;
    private bool _has;
    private double _down, _up;

    public void Reset() { _has = false; _down = _up = 0; }

    public (double Down, double Up) Update(long rxTotal, long txTotal, DateTime nowUtc)
    {
        if (!_has) { _rx = rxTotal; _tx = txTotal; _t = nowUtc; _has = true; return (0, 0); }
        double dt = (nowUtc - _t).TotalSeconds;
        if (dt < 0.05) return (_down, _up);               // too soon to compute a meaningful rate
        long dr = Math.Max(0, rxTotal - _rx), dtx = Math.Max(0, txTotal - _tx);
        _rx = rxTotal; _tx = txTotal; _t = nowUtc;
        _down = dr / dt; _up = dtx / dt;
        return (_down, _up);
    }
}
