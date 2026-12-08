using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The live wave of an island skin, driven by the music's bands: neon strands crossing (Neo-Glass), a thin spectral line on a progress
/// track (Cyber), a soft frosted swell (Nord Frost), a warm lens with the song's progress through it (Mocha). Brushes and pens are built
/// once per skin; only the geometry changes per frame.
/// </summary>
public sealed class SkinWave : FrameworkElement
{
    private SkinSpec? _spec;
    private float[] _bands = Array.Empty<float>();
    private readonly double[] _smooth = new double[6];
    private double _t, _progress;
    private Pen[] _pens = Array.Empty<Pen>(), _glows = Array.Empty<Pen>();
    private Brush[] _fills = Array.Empty<Brush>();
    private Brush _dim = Brushes.Gray;
    private const int Points = 44;

    public SkinWave() { IsHitTestVisible = false; }

    /// <summary>The calm warm look: one line, gold as far as the song has got and faint after it.</summary>
    public bool ProgressWave { get; set; }
    /// <summary>What plays has no length (a live stream).</summary>
    public bool Live { get; set; }
    private static readonly Pen Heard = F(new Pen(F(new SolidColorBrush(Color.FromRgb(0xD6, 0xAE, 0x72))), 1.7) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    private static readonly Pen Ahead = F(new Pen(F(new SolidColorBrush(Color.FromArgb(0x60, 0xF1, 0xE7, 0xD3))), 1.3) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });

    private void DrawProgress(DrawingContext dc, double w, double h)
    {
        const int n = 64;
        double mid = h / 2, amp = h / 2 - 1;
        var pts = new Point[n + 1];
        for (int i = 0; i <= n; i++)
        {
            double x = (double)i / n;
            double jag = Math.Sin(x * 37 + _t * 5.5) * 0.65 + Math.Sin(x * 17 - _t * 3.1) * 0.35;
            pts[i] = new Point(x * w, Math.Clamp(mid - amp * Env(x) * Level(x, 0) * jag * 1.15, 1, h - 1));
        }
        int split = Live ? n : (int)Math.Round(_progress * n);          // a live stream has no "how far": all of it glows
        Strand(dc, pts, 0, split, Heard);
        Strand(dc, pts, split, n, Ahead);
    }

    private static void Strand(DrawingContext dc, Point[] pts, int from, int to, Pen pen)
    {
        if (to <= from) return;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(pts[from], false, false);
            for (int i = from + 1; i <= to; i++) c.LineTo(pts[i], true, true);
        }
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }

    private static Color C(uint a) => Color.FromArgb((byte)(a >> 24), (byte)(a >> 16), (byte)(a >> 8), (byte)a);
    private static T F<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public SkinSpec? Spec
    {
        get => _spec;
        set
        {
            _spec = value;
            if (value == null) { InvalidateVisual(); return; }
            var cols = value.WaveColors;
            _pens = new Pen[cols.Length]; _glows = new Pen[cols.Length]; _fills = new Brush[cols.Length];
            for (int i = 0; i < cols.Length; i++)
            {
                var c = C(cols[i]);
                _pens[i] = F(new Pen(F(new SolidColorBrush(c)), value.Wave is WaveKind.Line or WaveKind.Scope ? (i == 0 ? 1.15 : 0.8) : 1.8) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
                _glows[i] = F(new Pen(F(new SolidColorBrush(Color.FromArgb(0x38, c.R, c.G, c.B))), 5) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
                _fills[i] = F(new LinearGradientBrush(new GradientStopCollection
                {
                    new(Color.FromArgb(0, c.R, c.G, c.B), 0), new(c, 0.5), new(Color.FromArgb(0, c.R, c.G, c.B), 1)
                }, 0));
            }
            var r = C(value.RingTrack);
            _dim = F(new SolidColorBrush(r));
            InvalidateVisual();
        }
    }

    /// <summary>One frame: the latest bands (bass .. treble), the song position 0..1, playing or not.</summary>
    public void Step(float[]? bands, double progress, bool playing, double dt)
    {
        _t += playing ? dt : dt * 0.15;
        _progress = Math.Clamp(progress, 0, 1);
        int n = Math.Min(_smooth.Length, bands?.Length ?? 0);
        for (int i = 0; i < _smooth.Length; i++)
        {
            double target = !playing ? 0.18 : i < n ? bands![i] : 0.35 + 0.25 * Math.Sin(_t * 2.1 + i);
            _smooth[i] += (target - _smooth[i]) * (target > _smooth[i] ? 0.45 : 0.12);
        }
        if (_bands.Length != Math.Max(1, n)) _bands = new float[Math.Max(1, n)];
        for (int i = 0; i < _bands.Length; i++) _bands[i] = (float)_smooth[i];
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var s = _spec; if (s == null) return;
        double w = ActualWidth, h = ActualHeight; if (w <= 4 || h <= 2) return;
        if (ProgressWave) { DrawProgress(dc, w, h); return; }
        double mid = h / 2, amp = h / 2 - 1;
        switch (s.Wave)
        {
            case WaveKind.Neon:
                for (int layer = _pens.Length - 1; layer >= 0; layer--)
                {
                    var g = Curve(w, x => mid + amp * Env(x) * Level(x, layer) * Math.Sin(2 * Math.PI * (x * (1.6 + layer * 0.25)) + _t * (2.4 + layer * 0.6) + layer * 2.1));
                    dc.DrawGeometry(null, _glows[layer], g);
                    dc.DrawGeometry(null, _pens[layer], g);
                }
                break;
            case WaveKind.Line:
            {
                // progress track, then a thin spectral line riding on it
                double ty = mid + 0.5;
                dc.DrawRoundedRectangle(_dim, null, new Rect(0, ty - 1, w, 2), 1, 1);
                double pw = Math.Max(2, w * _progress * 0.999);
                dc.DrawRoundedRectangle(_pens[0].Brush, null, new Rect(0, ty - 1.6, pw, 3.2), 1.6, 1.6);
                var g = Curve(w, x => mid - amp * Env(x) * Level(x, 0) * (0.55 + 0.45 * Math.Sin(x * 47 + _t * 9)) * (x * 31 % 2 < 1 ? 1 : -0.6), sharp: true);
                dc.DrawGeometry(null, _pens[Math.Min(1, _pens.Length - 1)], g);
                break;
            }
            case WaveKind.Soft:
                for (int layer = _fills.Length - 1; layer >= 0; layer--)
                    dc.DrawGeometry(_fills[layer], null, Blob(w, mid, x => amp * Env(x) * Level(x, layer + 1) * (layer == 0 ? 1 : 0.8), layer * 0.08));
                break;
            case WaveKind.Scope:
            {
                // an oscilloscope trace: a thin flat line that breaks into sharp spikes where the music is, with fine hatching under each spike
                int n = 72;
                var pts = new List<Point>(n + 1);
                for (int i = 0; i <= n; i++)
                {
                    double x = (double)i / n;
                    double jag = Math.Sin(x * 71 + _t * 9.0) * 0.6 + Math.Sin(x * 29 - _t * 4.3) * 0.4;
                    double y = mid - amp * 0.95 * Env(x) * Level(x, 0) * jag * 1.35;
                    pts.Add(new Point(x * w, Math.Clamp(y, 0.5, h - 0.5)));
                }
                for (int i = 0; i <= n; i += 2)
                    if (Math.Abs(pts[i].Y - mid) > 1.5) dc.DrawLine(_pens[Math.Min(1, _pens.Length - 1)], new Point(pts[i].X, mid), pts[i]);
                var g = new StreamGeometry();
                using (var c = g.Open()) { c.BeginFigure(pts[0], false, false); c.PolyLineTo(pts.Skip(1).ToList(), true, true); }
                g.Freeze();
                dc.DrawGeometry(null, _pens[0], g);
                break;
            }
            case WaveKind.Lens:
            {
                for (int layer = _fills.Length - 1; layer >= 0; layer--)
                    dc.DrawGeometry(_fills[layer], null, Blob(w, mid, x => amp * Env(x) * Level(x, layer) * (layer == 0 ? 0.9 : 1.05), layer * -0.06));
                // the song's progress through the middle of the lens
                dc.DrawRoundedRectangle(_dim, null, new Rect(w * 0.06, mid - 1, w * 0.88, 2), 1, 1);
                dc.DrawRoundedRectangle(_pens[0].Brush, null, new Rect(w * 0.06, mid - 1.3, Math.Max(2, w * 0.88 * _progress), 2.6), 1.3, 1.3);
                break;
            }
        }
    }

    private static double Env(double x) => Math.Exp(-Math.Pow((x - 0.5) / 0.27, 2));
    private double Level(double x, int layer) => IslandSkins.Height(x, _bands, _t, layer) / Math.Max(0.05, Env(x)) * 0.9 + 0.08;

    private static StreamGeometry Curve(double w, Func<double, double> y, bool sharp = false)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            int n = sharp ? Points * 2 : Points;
            c.BeginFigure(new Point(0, y(0)), false, false);
            var pts = new List<Point>(n);
            for (int i = 1; i <= n; i++) { double x = (double)i / n; pts.Add(new Point(x * w, y(x))); }
            c.PolyLineTo(pts, true, true);
        }
        g.Freeze();
        return g;
    }

    /// <summary>A closed symmetric swell around the middle line.</summary>
    private static StreamGeometry Blob(double w, double mid, Func<double, double> half, double shift)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(0, mid), true, true);
            var top = new List<Point>(Points + 1); var bottom = new List<Point>(Points + 1);
            for (int i = 1; i <= Points; i++)
            {
                double x = (double)i / Points, hx = half(Math.Clamp(x + shift, 0, 1));
                top.Add(new Point(x * w, mid - hx));
            }
            for (int i = Points - 1; i >= 0; i--)
            {
                double x = (double)i / Points, hx = half(Math.Clamp(x - shift, 0, 1)) * 0.85;
                bottom.Add(new Point(x * w, mid + hx));
            }
            c.PolyLineTo(top, true, true);
            c.PolyLineTo(bottom, true, true);
        }
        g.Freeze();
        return g;
    }
}
