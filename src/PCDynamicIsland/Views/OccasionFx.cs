using System;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The occasion's moment over a card, about four seconds, once a day: snow drifting down in winter, lanterns swinging in on their
/// strings under a crescent in Ramadan, rising gold and green sparkles for Eid, small fireworks at New Year, twinkling stars on a
/// Champions League night. Frames run only while it plays (60 fps at most), then it clears itself and costs nothing.
/// </summary>
public sealed class OccasionFx : FrameworkElement
{
    private Occasion _o;
    private double _t = -1;
    private TimeSpan _last;
    private bool _running;
    public double Corner { get; set; } = 24;
    public const double Length = 4.2;

    public OccasionFx() { IsHitTestVisible = false; }

    public void Play(Occasion o)
    {
        if (o == Occasion.None) return;
        _o = o; _t = 0; _last = TimeSpan.Zero;
        if (!_running) { _running = true; CompositionTarget.Rendering += OnFrame; }
        InvalidateVisual();
    }

    private void Stop() { if (_running) { _running = false; CompositionTarget.Rendering -= OnFrame; } _t = -1; InvalidateVisual(); }

    private void OnFrame(object? s, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (_last != TimeSpan.Zero && (now - _last).TotalMilliseconds < FrameGate.SoftMinMs) return;
        _t += _last == TimeSpan.Zero ? 0.016 : Math.Min(0.05, (now - _last).TotalSeconds);
        _last = now;
        if (_t > Length || !IsVisible) { Stop(); return; }
        InvalidateVisual();
    }

    // deterministic "random" per particle
    private static double R(int i, int salt) { uint x = (uint)(i * 374761393 + salt * 668265263); x = (x ^ (x >> 13)) * 1274126177; return ((x ^ (x >> 16)) & 0xFFFFFF) / (double)0xFFFFFF; }
    private static double C01(double x) => Math.Clamp(x, 0, 1);
    private static readonly System.Collections.Generic.Dictionary<uint, SolidColorBrush> Cache = new();
    private static SolidColorBrush B(uint argb)
    {
        if (Cache.TryGetValue(argb, out var b)) return b;
        b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)); b.Freeze();
        if (Cache.Count > 300) Cache.Clear();
        return Cache[argb] = b;
    }
    private static uint A(uint argb, double a) => ((uint)Math.Clamp(a * 255, 0, 255) << 24) | (argb & 0xFFFFFF);

    protected override void OnRender(DrawingContext dc)
    {
        if (_t < 0) return;
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        // fades in fast, out over the last second
        double fade = C01(_t / 0.25) * C01((Length - _t) / 1.0);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), Corner, Corner));
        dc.PushOpacity(fade);
        uint col = Occasions.Argb(_o);
        // a soft light of the occasion along the top
        var glow = new LinearGradientBrush(Color.FromArgb(0x30, (byte)(col >> 16), (byte)(col >> 8), (byte)col), Color.FromArgb(0, (byte)(col >> 16), (byte)(col >> 8), (byte)col), 90);
        glow.Freeze();
        dc.DrawRectangle(glow, null, new Rect(0, 0, w, h * 0.6));
        switch (_o)
        {
            case Occasion.Winter: Snow(dc, w, h); break;
            case Occasion.Ramadan: Lanterns(dc, w, h); break;
            case Occasion.EidFitr: case Occasion.EidAdha: Sparkles(dc, w, h); break;
            case Occasion.NewYear: Fireworks(dc, w, h); break;
            case Occasion.ChampionsNight: Stars(dc, w, h); break;
        }
        dc.Pop(); dc.Pop();
    }

    private void Snow(DrawingContext dc, double w, double h)
    {
        int n = (int)Math.Clamp(w * h / 900, 18, 60);
        for (int i = 0; i < n; i++)
        {
            double speed = 14 + 22 * R(i, 1), size = 1 + 2.2 * R(i, 2), start = R(i, 3) * 1.2;
            double y = -6 + (_t - start) * speed + R(i, 4) * h * 0.6;
            if (_t < start || y > h + 4) continue;
            double x = R(i, 5) * w + Math.Sin(_t * (0.8 + R(i, 6)) + i) * 6;
            dc.DrawEllipse(B(A(0xFFFFFFFF, 0.5 + 0.45 * R(i, 7))), null, new Point(x, y), size, size);
        }
    }

    private void Lanterns(DrawingContext dc, double w, double h)
    {
        // a crescent in the corner; the lanterns hang on the right, clear of the card's text
        double cx = w - 22, cy = 16;
        var moon = new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(new Point(cx, cy), 9, 9), new EllipseGeometry(new Point(cx + 4.5, cy - 2.5), 8, 8));
        dc.DrawGeometry(B(0xFFF5C451), null, moon);
        // three lanterns drop in on their strings and swing to rest
        double[] xs = { w * 0.62, w * 0.72, w * 0.82 };
        for (int i = 0; i < 3; i++)
        {
            double k = C01((_t - i * 0.18) / 0.9);
            if (k <= 0) continue;
            double drop = 1 - Math.Pow(1 - k, 3), len = (8 + 7 * R(i, 9)) * drop;
            double swing = Math.Sin(_t * 2.4 + i) * 10 * Math.Exp(-_t * 0.6);
            dc.PushTransform(new RotateTransform(swing, xs[i], 0));
            dc.DrawLine(new Pen(B(0x99F5C451), 1), new Point(xs[i], 0), new Point(xs[i], len));
            double ly = len;
            var body = new Rect(xs[i] - 5, ly + 2, 10, 13);
            dc.DrawEllipse(B(0x40FFB547), null, new Point(xs[i], ly + 8.5), 11, 11);                 // its warm light
            dc.DrawRectangle(B(0xFFB8860B), null, new Rect(xs[i] - 3.5, ly, 7, 2.5));                    // cap
            dc.DrawRoundedRectangle(B(0xFFF5C451), new Pen(B(0xFF8A5A00), 1), body, 3.5, 3.5);
            dc.DrawRectangle(B(0xCCFFF2C4), null, new Rect(xs[i] - 2, ly + 5, 4, 7));                     // the flame window
            dc.DrawRectangle(B(0xFFB8860B), null, new Rect(xs[i] - 3, ly + 15, 6, 2));
            dc.Pop();
        }
    }

    private void Sparkles(DrawingContext dc, double w, double h)
    {
        int n = 34;
        for (int i = 0; i < n; i++)
        {
            double start = R(i, 1) * 1.6, life = 1.4 + R(i, 2);
            double k = (_t - start) / life;
            if (k is < 0 or > 1) continue;
            double x = R(i, 3) * w, y = h - k * (h * 0.9) * (0.6 + 0.4 * R(i, 4));
            double s = (1.5 + 2.5 * R(i, 5)) * Math.Sin(k * Math.PI);
            uint c = i % 3 == 0 ? 0xFF4ADE80 : 0xFFF5C451;
            Star4(dc, new Point(x, y), s, c);
        }
    }

    private void Fireworks(DrawingContext dc, double w, double h)
    {
        for (int b = 0; b < 4; b++)
        {
            double start = 0.15 + b * 0.75, k = (_t - start) / 1.3;
            if (k is < 0 or > 1) continue;
            var c0 = new Point(w * (0.18 + 0.64 * R(b, 1)), h * (0.25 + 0.3 * R(b, 2)));
            uint col = (b % 3) switch { 0 => 0xFFFFD166, 1 => 0xFFFF6B9D, _ => 0xFF7DD3FC };
            double r = (10 + 22 * R(b, 3)) * (1 - Math.Pow(1 - k, 3));
            for (int i = 0; i < 14; i++)
            {
                double a = i * Math.PI * 2 / 14 + b;
                var p = new Point(c0.X + Math.Cos(a) * r, c0.Y + Math.Sin(a) * r + k * k * 8);
                dc.DrawEllipse(B(A(col, 1 - k)), null, p, 1.6, 1.6);
            }
        }
    }

    private void Stars(DrawingContext dc, double w, double h)
    {
        for (int i = 0; i < 26; i++)
        {
            double tw = 0.5 + 0.5 * Math.Sin(_t * (2 + 3 * R(i, 1)) + i * 1.7);
            Star4(dc, new Point(R(i, 2) * w, R(i, 3) * h * 0.85), (1.2 + 2.2 * R(i, 4)) * tw, i % 4 == 0 ? 0xFF8AB4FF : 0xFFFFFFFF);
        }
    }

    /// <summary>A four-pointed twinkle.</summary>
    private static void Star4(DrawingContext dc, Point c, double s, uint col)
    {
        if (s <= 0.2) return;
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            x.BeginFigure(new Point(c.X, c.Y - s * 2.2), true, true);
            x.LineTo(new Point(c.X + s * 0.45, c.Y - s * 0.45), true, false); x.LineTo(new Point(c.X + s * 2.2, c.Y), true, false);
            x.LineTo(new Point(c.X + s * 0.45, c.Y + s * 0.45), true, false); x.LineTo(new Point(c.X, c.Y + s * 2.2), true, false);
            x.LineTo(new Point(c.X - s * 0.45, c.Y + s * 0.45), true, false); x.LineTo(new Point(c.X - s * 2.2, c.Y), true, false);
            x.LineTo(new Point(c.X - s * 0.45, c.Y - s * 0.45), true, false);
        }
        g.Freeze();
        dc.DrawGeometry(B(col), null, g);
    }
}
