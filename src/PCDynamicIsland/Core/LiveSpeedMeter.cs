using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>
/// The network speed, worked out the way the Windows task manager's graph does it but several times a second: from each adapter's own
/// cumulative 64-bit byte counters, over the real time between two readings.
/// <list type="bullet">
/// <item>every adapter keeps its own baseline, so one that appears (a VPN coming up) never adds its whole history in one go, one that goes
/// never subtracts, and a counter that went back (a driver reloaded) is re-based instead of counted;</item>
/// <item>the speed is the bytes of the last <see cref="Window"/> seconds over the time they took, so a driver that only refreshes its
/// counters in steps (some Wi-Fi cards do) doesn't make the number jump between zero and double;</item>
/// <item>the time comes from a monotonic clock (the caller's), not from when a timer happened to fire.</item>
/// </list>
/// </summary>
public sealed class LiveSpeedMeter
{
    /// <summary>The seconds the speed is averaged over: short enough to follow a download starting or stopping, long enough to be steady.</summary>
    public const double Window = 1.0;

    private readonly Dictionary<string, (long Rx, long Tx)> _last = new();
    private readonly List<(double T, double Rx, double Tx)> _marks = new();     // the running totals at each reading
    private double _totalRx, _totalTx, _lastT;
    private bool _has;

    public void Reset() { _last.Clear(); _marks.Clear(); _totalRx = _totalTx = 0; _has = false; }

    /// <summary>The speed now (bytes/second down and up) given every counted adapter's cumulative counters and the time in seconds.</summary>
    public (double Down, double Up) Update(IEnumerable<(string Id, long Rx, long Tx)> counters, double nowSeconds)
    {
        if (_has && nowSeconds - _lastT < 0.04) return Current();               // too soon for a meaningful difference: keep the baselines
        double dRx = 0, dTx = 0;
        var seen = new HashSet<string>();
        foreach (var (id, rx, tx) in counters)
        {
            seen.Add(id);
            if (_last.TryGetValue(id, out var p)) { if (rx >= p.Rx) dRx += rx - p.Rx; if (tx >= p.Tx) dTx += tx - p.Tx; }
            _last[id] = (rx, tx);
        }
        foreach (string gone in _last.Keys.Where(k => !seen.Contains(k)).ToList()) _last.Remove(gone);
        if (!_has) { _has = true; _lastT = nowSeconds; _marks.Add((nowSeconds, 0, 0)); return (0, 0); }
        _totalRx += dRx; _totalTx += dTx; _lastT = nowSeconds;
        _marks.Add((nowSeconds, _totalRx, _totalTx));
        // keep one mark from before the window starts, drop the rest
        while (_marks.Count > 2 && _marks[1].T <= nowSeconds - Window) _marks.RemoveAt(0);
        return Current();
    }

    private (double Down, double Up) Current()
    {
        if (_marks.Count < 2) return (0, 0);
        var a = _marks[0]; var b = _marks[^1];
        // once there is a full window of history, start exactly one window back (between the two marks around that moment)
        double start = b.T - Window;
        if (a.T < start && _marks[1].T > start)
        {
            var n = _marks[1];
            double k = (start - a.T) / (n.T - a.T);
            a = (start, a.Rx + (n.Rx - a.Rx) * k, a.Tx + (n.Tx - a.Tx) * k);
        }
        double dt = b.T - a.T;
        if (dt < 0.04) return (0, 0);
        return (Math.Max(0, (b.Rx - a.Rx) / dt), Math.Max(0, (b.Tx - a.Tx) / dt));
    }
}
