using System;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

public enum VizState { Playing, Paused, Stopped }

/// <summary>Tiny 4-bar visualizer. Driven by the real output peak meter; falls back to a clearly-flagged simulation.</summary>
public sealed class VisualizerBars : FrameworkElement
{
    private const int N = 4;
    private readonly double[] _lv = { 0.1, 0.1, 0.1, 0.1 };
    private double _t;
    public Brush? Fill { get; set; }
    /// <summary>Calm motion: smaller, slower, smoother bars (used in the compact pill so it doesn't flicker in the corner of your eye).</summary>
    public bool Calm { get; set; }
    /// <summary>Shape of the visualizer (changes with the island's look).</summary>
    public VizStyle Shape { get; set; } = VizStyle.Bars;
    /// <summary>True when the last Step used the fallback animation instead of real audio levels.</summary>
    public bool Simulated { get; private set; }

    public void Step(float peak, VizState state, double dt)
    {
        _t += dt;
        Simulated = state == VizState.Playing && peak < 0;
        bool moved = false;
        for (int i = 0; i < N; i++)
        {
            double target;
            if (state == VizState.Playing)
            {
                if (peak >= 0)
                {
                    double p = Math.Min(1.0, Math.Sqrt(peak) * 1.4);
                    double f = Calm ? 0.45 : 1.0;
                    double wob = 0.55 + 0.45 * Math.Sin(_t * (7 + i * 2.3) * f + i * 1.7);
                    target = Calm ? Math.Clamp(0.22 + p * 0.55 * wob, 0.2, 0.8) : Math.Clamp(0.15 + p * 0.85 * wob, 0.12, 1.0);
                }
                else target = Calm ? 0.3 + 0.3 * Math.Abs(Math.Sin(_t * (1.6 + i * 0.7))) : 0.3 + 0.5 * Math.Abs(Math.Sin(_t * (3 + i * 1.4)));
            }
            else target = state == VizState.Paused ? 0.14 : 0.08;
            double up = Calm ? 0.22 : 0.55, down = Calm ? 0.09 : 0.18;
            double nv = _lv[i] + (target - _lv[i]) * (target > _lv[i] ? up : down);
            if (Math.Abs(nv - _lv[i]) > 0.003) moved = true;
            _lv[i] = nv;
        }
        if (moved) InvalidateVisual();
    }

    /// <summary>Real frequency bands (bass .. treble, 0..1): each bar follows its own band, so the bars dance to the song itself.</summary>
    public void StepBands(float[] bands, VizState state, double dt)
    {
        _t += dt;
        Simulated = false;
        bool moved = false;
        for (int i = 0; i < N; i++)
        {
            double b = i < bands.Length ? bands[i] : 0;
            double target = state != VizState.Playing ? (state == VizState.Paused ? 0.14 : 0.08)
                : Calm ? Math.Clamp(0.2 + b * 0.62, 0.2, 0.85) : Math.Clamp(0.12 + b * 0.9, 0.12, 1.0);
            double up = Calm ? 0.35 : 0.7, down = Calm ? 0.12 : 0.22;
            double nv = _lv[i] + (target - _lv[i]) * (target > _lv[i] ? up : down);
            if (Math.Abs(nv - _lv[i]) > 0.003) moved = true;
            _lv[i] = nv;
        }
        if (moved) InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0 || Fill == null) return;
        switch (Shape)
        {
            case VizStyle.Wave:
            {
                // smooth curve through the four levels, mirrored around the centre line
                double t = Math.Max(1.4, h * 0.13);
                var pen = new Pen(Fill, t) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    double mid = h / 2, step = (w - t) / (N - 1);
                    Point P(int i, int sign) => new(t / 2 + i * step, mid + sign * (i % 2 == 0 ? -1 : 1) * _lv[i] * (h - t) / 2);
                    c.BeginFigure(P(0, 1), false, false);
                    for (int i = 1; i < N; i++)
                    {
                        var a = P(i - 1, 1); var b = P(i, 1);
                        c.BezierTo(new Point((a.X + b.X) / 2, a.Y), new Point((a.X + b.X) / 2, b.Y), b, true, true);
                    }
                }
                g.Freeze();
                dc.DrawGeometry(null, pen, g);
                break;
            }
            case VizStyle.Dots:
            {
                double gap = w / N;
                for (int i = 0; i < N; i++)
                {
                    double r = Math.Min(gap, h) * (0.18 + 0.32 * _lv[i]);
                    dc.PushOpacity(0.45 + 0.55 * _lv[i]);
                    dc.DrawEllipse(Fill, null, new Point(gap * (i + 0.5), h / 2 - (_lv[i] - 0.3) * h * 0.25), r, r);
                    dc.Pop();
                }
                break;
            }
            case VizStyle.Pulse:
            {
                double avg = (_lv[0] + _lv[1] + _lv[2] + _lv[3]) / 4, R = Math.Min(w, h) / 2;
                var c = new Point(w / 2, h / 2);
                dc.PushOpacity(0.35);
                dc.DrawEllipse(null, new Pen(Fill, Math.Max(1, R * 0.16)), c, R * (0.55 + 0.42 * _lv[1]), R * (0.55 + 0.42 * _lv[1]));
                dc.Pop();
                dc.DrawEllipse(Fill, null, c, R * (0.22 + 0.36 * avg), R * (0.22 + 0.36 * avg));
                break;
            }
            default:
            {
                double gap = w * 0.12, bw = (w - gap * (N - 1)) / N;
                for (int i = 0; i < N; i++)
                {
                    double bh = Math.Max(bw, _lv[i] * h);
                    dc.DrawRoundedRectangle(Fill, null, new Rect(i * (bw + gap), (h - bh) / 2, bw, bh), bw / 2, bw / 2);
                }
                break;
            }
        }
    }
}
