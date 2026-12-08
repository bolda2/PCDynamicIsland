using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace PCDynamicIsland.Views;

public enum MorphShape { Ball, Bell }

/// <summary>
/// The island taking a shape for a moment before its card opens: a spinning, bouncing match ball for a goal, a swinging gold bell for a
/// reminder. Draws over the island's body while it lasts (the window gives it the shape's size; the bell stands in for the body).
/// </summary>
public sealed class MorphFace : FrameworkElement
{
    private readonly Stopwatch _clock = new();
    private bool _running;
    private MorphShape _shape;
    private Color _tint = Color.FromRgb(0xF2, 0xCE, 0x6B);

    public MorphFace() => IsHitTestVisible = false;

    /// <summary>The shape being shown.</summary>
    public MorphShape Shape => _shape;

    public void Start(MorphShape shape, Color tint)
    {
        _shape = shape; _tint = tint;
        _clock.Restart();
        Visibility = Visibility.Visible;
        if (!_running) { _running = true; CompositionTarget.Rendering += Frame; }
        InvalidateVisual();
    }

    public void Stop()
    {
        if (_running) { _running = false; CompositionTarget.Rendering -= Frame; }
        Visibility = Visibility.Collapsed;
    }

    private void Frame(object? s, EventArgs e) => InvalidateVisual();

    private static SolidColorBrush Fill(byte a, byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }

    /// <summary>A bell's outline inside a box: the crown, the flaring body and the rim.</summary>
    private static Geometry Bell(double w, double h)
    {
        double cx = w / 2, top = h * 0.07, rim = h * 0.78;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(cx - w * 0.06, top + h * 0.05), true, true);
            c.ArcTo(new Point(cx + w * 0.06, top + h * 0.05), new Size(w * 0.06, h * 0.06), 0, false, SweepDirection.Clockwise, true, true);
            c.BezierTo(new Point(cx + w * 0.28, top + h * 0.1), new Point(cx + w * 0.27, h * 0.36), new Point(cx + w * 0.31, h * 0.55), true, true);
            c.BezierTo(new Point(cx + w * 0.34, h * 0.68), new Point(cx + w * 0.44, h * 0.7), new Point(cx + w * 0.45, rim), true, true);
            c.ArcTo(new Point(cx - w * 0.45, rim), new Size(w * 0.9, h * 0.2), 0, false, SweepDirection.Clockwise, true, true);
            c.BezierTo(new Point(cx - w * 0.44, h * 0.7), new Point(cx - w * 0.34, h * 0.68), new Point(cx - w * 0.31, h * 0.55), true, true);
            c.BezierTo(new Point(cx - w * 0.27, h * 0.36), new Point(cx - w * 0.28, top + h * 0.1), new Point(cx - w * 0.06, top + h * 0.05), true, true);
        }
        g.Freeze();
        return g;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, t = _clock.Elapsed.TotalSeconds;
        if (w < 4 || h < 4) return;
        var centre = new Point(w / 2, h / 2);
        double fade = Math.Min(1, t / 0.18);
        dc.PushOpacity(fade);
        if (_shape == MorphShape.Ball)
        {
            double r = Math.Max(4, Math.Min(w, h) / 2 - 4);
            double bounce = 1 + 0.1 * Math.Sin(t * 15) * Math.Exp(-t * 3.2);
            var glow = new RadialGradientBrush(Color.FromArgb(0xAA, _tint.R, _tint.G, _tint.B), Color.FromArgb(0, _tint.R, _tint.G, _tint.B));
            glow.Freeze();
            dc.DrawEllipse(glow, null, centre, r + 4, r + 4);
            dc.PushTransform(new ScaleTransform(bounce, 2 - bounce, centre.X, centre.Y + r));
            MatchBoard.DrawFootball(dc, centre, r, t * 9 * Math.Max(0.35, 1 - t));
            // the light on the ball
            var shine = new RadialGradientBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF), Color.FromArgb(0, 0xFF, 0xFF, 0xFF));
            shine.Freeze();
            dc.DrawEllipse(shine, null, new Point(centre.X - r * 0.32, centre.Y - r * 0.36), r * 0.55, r * 0.42);
            dc.Pop();
            dc.DrawEllipse(null, new Pen(Fill(0xE0, 0xF2, 0xCE, 0x6B), 1.6), centre, r + 1.5, r + 1.5);
        }
        else
        {
            double swing = 21 * Math.Sin(t * 14) * Math.Exp(-t * 1.7);
            var body = Bell(w, h);
            var gold = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromRgb(0xFF, 0xEC, 0xB4), 0), new(Color.FromRgb(0xE2, 0xB8, 0x58), 0.45), new(Color.FromRgb(0x96, 0x6F, 0x25), 1),
            }, new Point(0.2, 0), new Point(0.85, 1));
            gold.Freeze();
            // sound rings on both sides while it rings
            for (int i = 0; i < 2; i++)
            {
                double k = (t * 2.4 + i * 0.5) % 1;
                var ring = new Pen(Fill((byte)(190 * (1 - k)), 0xF2, 0xCE, 0x6B), 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                foreach (int dir in new[] { -1, 1 })
                {
                    double rr = w * (0.36 + 0.14 * k);
                    var arc = new StreamGeometry();
                    using (var c = arc.Open())
                    {
                        c.BeginFigure(new Point(centre.X + dir * rr * Math.Cos(0.55), h * 0.42 - rr * Math.Sin(0.55)), false, false);
                        c.ArcTo(new Point(centre.X + dir * rr * Math.Cos(0.55), h * 0.42 + rr * Math.Sin(0.55)), new Size(rr, rr), 0, false,
                            dir > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, false);
                    }
                    arc.Freeze();
                    dc.DrawGeometry(null, ring, arc);
                }
            }
            dc.PushTransform(new RotateTransform(swing, w / 2, h * 0.07));
            dc.DrawEllipse(Fill(0xFF, 0xB8, 0x8C, 0x34), null, new Point(w / 2 - swing * 0.18, h * 0.87), w * 0.085, w * 0.085);   // the clapper swings the other way
            dc.DrawGeometry(gold, new Pen(Fill(0xFF, 0xFF, 0xE7, 0xAA), 1.2), body);
            dc.DrawEllipse(Fill(0x80, 0xFF, 0xFF, 0xFF), null, new Point(w * 0.38, h * 0.34), w * 0.045, h * 0.13);
            dc.Pop();
        }
        dc.Pop();
    }
}
