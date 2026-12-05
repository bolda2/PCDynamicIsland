using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// Live card animations, drawn with plain DrawingContext calls (no effects, no per-frame allocations of brushes).
/// <see cref="Tile"/> = false: the background layer of the whole card (rain, snow, lightning, sun glow, stars, drifting clouds, charge sweep,
/// heat glow, goal burst). <see cref="Tile"/> = true: the 44 px icon tile (battery filling with liquid, temperature gauge, team colours).
/// Frames are only requested while the element is visible and animations are allowed; otherwise one still frame is drawn.
/// </summary>
public sealed class CardFx : FrameworkElement
{
    public bool Tile { get; set; }
    /// <summary>Corner radius of the card (the background layer is clipped to it).</summary>
    public double Corner { get; set; } = 24;
    private FxSpec? _spec;
    private bool _running, _reduced;
    private TimeSpan _last;
    private double _t;
    private readonly Random _rng = new(7);
    private readonly List<(double X, double Y, double V, double S)> _p = new();
    private double _flash, _nextFlash = 2.5, _burst = -1, _levelAt = -1;

    private static readonly Pen RainPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x70, 0x64, 0xD2, 0xFF)), 1.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    private static readonly Brush SnowBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush StarBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush CloudBrush = Frozen(new RadialGradientBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF), Color.FromArgb(0, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush SunBrush = Frozen(new RadialGradientBrush(Color.FromArgb(0x70, 0xFF, 0xD6, 0x0A), Color.FromArgb(0, 0xFF, 0x9F, 0x0A)));
    private static readonly Brush FlashBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xFF, 0xE8, 0xF0, 0xFF)));
    private static readonly Brush White = Frozen(new SolidColorBrush(Colors.White));
    private static readonly Pen OutlinePen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)), 1.6));
    private static readonly Pen TrackPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), 3.2));
    private static readonly Brush LiveRed = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x37, 0x5F)));
    private static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public CardFx()
    {
        IsHitTestVisible = false;
        IsVisibleChanged += (_, _) => UpdateRunning();
        Unloaded += (_, _) => Stop();
    }

    /// <summary>Sets (or clears) the animation. <paramref name="reduced"/> = adaptive effects: draw a still frame only.</summary>
    public void Set(FxSpec? spec, bool reduced)
    {
        bool kindChanged = spec?.Kind != _spec?.Kind;
        if (spec?.Kind == FxKind.Earbuds && spec.A >= 0 && (kindChanged || _spec!.A < 0)) _levelAt = kindChanged ? 0.6 : _t;
        _spec = spec; _reduced = reduced;
        Visibility = spec == null ? Visibility.Collapsed : Visibility.Visible;
        if (kindChanged) { _p.Clear(); _t = 0; _burst = spec?.Kind == FxKind.Goal ? 0 : -1; }
        UpdateRunning();
        InvalidateVisual();
    }

    private void UpdateRunning()
    {
        bool run = _spec != null && !_reduced && IsVisible;
        if (run == _running) return;
        _running = run;
        if (run) { _last = TimeSpan.Zero; CompositionTarget.Rendering += OnFrame; }
        else CompositionTarget.Rendering -= OnFrame;
    }

    private void Stop() { if (_running) { _running = false; CompositionTarget.Rendering -= OnFrame; } }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last || (_last != TimeSpan.Zero && (now - _last).TotalMilliseconds < FrameGate.SoftMinMs)) return;
        double dt = _last == TimeSpan.Zero ? 0.016 : Math.Min(0.05, (now - _last).TotalSeconds);
        _last = now; _t += dt;
        Step(dt);
        InvalidateVisual();
    }

    // ------------------------------------------------------------------ simulation
    private void Seed(int n, Func<(double, double, double, double)> make) { if (_p.Count == 0) for (int i = 0; i < n; i++) _p.Add(make()); }

    private void Step(double dt)
    {
        if (_spec == null || Tile) return;
        double w = Math.Max(1, ActualWidth), h = Math.Max(1, ActualHeight);
        switch (_spec.Kind)
        {
            case FxKind.Rain:
            case FxKind.Storm:
                Seed(_spec.Kind == FxKind.Storm ? 46 : 34, () => (_rng.NextDouble() * w, _rng.NextDouble() * h, 160 + _rng.NextDouble() * 120, 7 + _rng.NextDouble() * 8));
                for (int i = 0; i < _p.Count; i++)
                {
                    var (x, y, v, s) = _p[i];
                    y += v * dt; x -= v * dt * 0.25;
                    if (y > h + s || x < -s) { y = -s; x = _rng.NextDouble() * (w + 30); }
                    _p[i] = (x, y, v, s);
                }
                if (_spec.Kind == FxKind.Storm)
                {
                    _flash = Math.Max(0, _flash - dt * 3.2);
                    if ((_nextFlash -= dt) <= 0) { _flash = 0.55; _nextFlash = 3 + _rng.NextDouble() * 4; }
                }
                break;
            case FxKind.Snow:
                Seed(28, () => (_rng.NextDouble() * w, _rng.NextDouble() * h, 14 + _rng.NextDouble() * 16, 0.9 + _rng.NextDouble() * 1.6));
                for (int i = 0; i < _p.Count; i++)
                {
                    var (x, y, v, s) = _p[i];
                    y += v * dt; x += Math.Sin(_t * 1.3 + i) * 8 * dt;
                    if (y > h + 3) { y = -3; x = _rng.NextDouble() * w; }
                    _p[i] = (x, y, v, s);
                }
                break;
            case FxKind.Night:
                Seed(18, () => (_rng.NextDouble() * w, _rng.NextDouble() * h * 0.8, 0.8 + _rng.NextDouble() * 2, _rng.NextDouble() * 6));
                break;
            case FxKind.Goal:
                if (_burst >= 0) _burst += dt;
                Seed(36, () => (w * 0.5, h * 0.5, 40 + _rng.NextDouble() * 120, _rng.NextDouble() * Math.PI * 2));
                break;
        }
    }

    // ------------------------------------------------------------------ drawing
    protected override void OnRender(DrawingContext dc)
    {
        if (_spec == null) return;
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        if (Tile) { RenderTile(dc, w, h); return; }
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), Corner, Corner));
        switch (_spec.Kind)
        {
            case FxKind.Rain:
            case FxKind.Storm:
                DrawCloud(dc, w * (0.25 + 0.08 * Math.Sin(_t * 0.3)), h * 0.15, w * 0.35, h * 0.55);
                foreach (var (x, y, _, s) in _p) dc.DrawLine(RainPen, new Point(x, y), new Point(x + s * 0.25, y - s));
                if (_flash > 0.01) { dc.PushOpacity(_flash * 0.45); dc.DrawRectangle(FlashBrush, null, new Rect(0, 0, w, h)); dc.Pop(); }
                break;
            case FxKind.Snow:
                foreach (var (x, y, _, s) in _p) dc.DrawEllipse(SnowBrush, null, new Point(x, y), s, s);
                break;
            case FxKind.Sun:
            {
                double r = h * (1.25 + 0.08 * Math.Sin(_t * 1.6));
                dc.DrawEllipse(SunBrush, null, new Point(h * 0.55, h * 0.4), r, r);
                break;
            }
            case FxKind.Night:
                foreach (var (x, y, s, ph) in _p)
                {
                    dc.PushOpacity(0.25 + 0.6 * (0.5 + 0.5 * Math.Sin(_t * 1.8 + ph)));
                    dc.DrawEllipse(StarBrush, null, new Point(x, y), s * 0.6, s * 0.6);
                    dc.Pop();
                }
                break;
            case FxKind.Cloud:
            case FxKind.Fog:
                for (int i = 0; i < 3; i++)
                {
                    double speed = 6 + i * 4, cw = w * (0.35 + 0.1 * i);
                    double x = ((_t * speed + i * w * 0.4) % (w + cw)) - cw / 2;
                    if (_spec.Kind == FxKind.Fog) DrawCloud(dc, x, h * (0.2 + 0.25 * i), cw * 1.4, h * 0.3);
                    else DrawCloud(dc, x, h * (0.05 + 0.2 * i), cw, h * 0.6);
                }
                break;
            case FxKind.Charge:
            {
                // a soft green light sweeping across the card, like current flowing in
                double pos = (_t * 0.45) % 1.4 - 0.2;
                var g = new LinearGradientBrush(new GradientStopCollection
                {
                    new(Color.FromArgb(0, 0x30, 0xD1, 0x58), Math.Max(0, pos - 0.18)),
                    new(Color.FromArgb(0x48, 0x30, 0xD1, 0x58), Math.Clamp(pos, 0, 1)),
                    new(Color.FromArgb(0, 0x30, 0xD1, 0x58), Math.Min(1, pos + 0.18)),
                }, 0);
                dc.DrawRectangle(g, null, new Rect(0, 0, w, h));
                break;
            }
            case FxKind.Thermal:
            {
                double temp = double.IsNaN(_spec.A) ? 50 : Math.Max(_spec.A, double.IsNaN(_spec.B) ? 0 : _spec.B);
                var c = HeatColor(temp);
                double rate = 0.8 + Math.Clamp((temp - 40) / 50, 0, 1) * 2.2 + _spec.C;   // hotter / busier = faster heartbeat
                double beat = Math.Pow(Math.Max(0, Math.Sin(_t * rate * Math.PI)), 6);
                var b = new RadialGradientBrush(Color.FromArgb((byte)(0x30 + 0x50 * beat), c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B));
                double r = h * (1.1 + 0.25 * beat);
                dc.DrawEllipse(b, null, new Point(h * 0.55, h * 0.5), r, r);
                break;
            }
            case FxKind.Earbuds:
            {
                // pairing waves leaving the headphones tile until the battery is known, then one soft wash in the level colour
                var c = new Point(38, h / 2);
                bool known = _spec.A >= 0;
                var col = known ? LevelColor(_spec.A) : Color.FromRgb(0x5A, 0xC8, 0xFA);
                for (int i = 0; i < 3; i++)
                {
                    double ph = ((_t * 0.8) + i / 3.0) % 1;
                    if (known && _t - _levelAt > 1.2) break;
                    dc.PushOpacity((1 - ph) * 0.5);
                    dc.DrawEllipse(null, new Pen(new SolidColorBrush(col), 1.4), c, 22 + ph * 90, 22 + ph * 90);
                    dc.Pop();
                }
                if (known)
                {
                    double k = Math.Clamp((_t - _levelAt) / 0.9, 0, 1);
                    var wash = new LinearGradientBrush(Color.FromArgb((byte)(0x38 * (0.4 + 0.6 * k)), col.R, col.G, col.B), Color.FromArgb(0, col.R, col.G, col.B), 0);
                    dc.DrawRectangle(wash, null, new Rect(0, 0, w * (0.35 + 0.5 * k), h));
                }
                break;
            }
            case FxKind.Football:
            case FxKind.Goal:
            {
                var hc = Argb(_spec.HomeArgb, Color.FromRgb(0x5A, 0xC8, 0xFA)); var ac = Argb(_spec.AwayArgb, Colors.White);
                var g = new LinearGradientBrush(new GradientStopCollection
                {
                    new(Color.FromArgb(0x40, hc.R, hc.G, hc.B), 0), new(Color.FromArgb(0, 0, 0, 0), 0.45),
                    new(Color.FromArgb(0, 0, 0, 0), 0.55), new(Color.FromArgb(0x30, ac.R, ac.G, ac.B), 1)
                }, 0);
                dc.DrawRectangle(g, null, new Rect(0, 0, w, h));
                if (_spec.Live)
                {
                    double a = 0.35 + 0.65 * (0.5 + 0.5 * Math.Sin(_t * 4));
                    dc.PushOpacity(a); dc.DrawEllipse(LiveRed, null, new Point(w - 14, 12), 3.6, 3.6); dc.Pop();
                    dc.PushOpacity(a * 0.35); dc.DrawEllipse(LiveRed, null, new Point(w - 14, 12), 3.6 + 4 * a, 3.6 + 4 * a); dc.Pop();
                }
                if (_spec.Kind == FxKind.Goal && _burst is >= 0 and < 2.6) DrawGoal(dc, w, h, hc, ac, Argb(_spec.LeagueArgb, hc));
                break;
            }
        }
        dc.Pop();
    }

    /// <summary>The goal celebration, styled by competition: confetti (leagues), twinkling stars (European / African club nights),
    /// fireworks (international tournaments). Colours: the scoring team, the opponent and the competition.</summary>
    private void DrawGoal(DrawingContext dc, double w, double h, Color team, Color other, Color league)
    {
        double k = _burst, fade = Math.Max(0, 1 - k / 2.6);
        if (k < 0.45) { dc.PushOpacity((0.45 - k) * 0.7); dc.DrawRectangle(new SolidColorBrush(league), null, new Rect(0, 0, w, h)); dc.Pop(); }
        switch (_spec!.Style)
        {
            case 1:   // stars
                for (int i = 0; i < _p.Count; i++)
                {
                    var (x0, y0, v, ang) = _p[i];
                    double x = x0 + Math.Cos(ang) * v * k * 2.2, y = y0 + Math.Sin(ang) * v * k * 0.9;
                    double tw = 0.5 + 0.5 * Math.Sin(_t * 9 + i);
                    double r = 2 + 3 * tw;
                    dc.PushOpacity(fade * (0.4 + 0.6 * tw));
                    dc.DrawGeometry(new SolidColorBrush(i % 3 == 0 ? league : Colors.White), null, Star(x, y, r));
                    dc.Pop();
                }
                break;
            case 2:   // fireworks: rings of sparks from three points
                for (int b = 0; b < 3; b++)
                {
                    double kb = k - b * 0.35; if (kb <= 0) continue;
                    var c = new Point(w * (0.2 + 0.3 * b), h * (0.35 + 0.15 * (b % 2)));
                    var col = b == 0 ? team : b == 1 ? league : other;
                    for (int i = 0; i < 14; i++)
                    {
                        double a = i * Math.PI * 2 / 14, d = 34 * Math.Sqrt(kb);
                        dc.PushOpacity(Math.Max(0, 1 - kb / 1.6));
                        dc.DrawEllipse(new SolidColorBrush(col), null, new Point(c.X + Math.Cos(a) * d, c.Y + Math.Sin(a) * d + 10 * kb * kb), 1.8, 1.8);
                        dc.Pop();
                    }
                }
                break;
            default:  // confetti
                for (int i = 0; i < _p.Count; i++)
                {
                    var (x0, y0, v, ang) = _p[i];
                    double x = x0 + Math.Cos(ang) * v * k * 1.6, y = y0 + Math.Sin(ang) * v * k + 60 * k * k;
                    var col = i % 4 == 0 ? Colors.White : i % 4 == 1 ? league : i % 2 == 0 ? team : other;
                    dc.PushOpacity(fade);
                    dc.PushTransform(new RotateTransform(_t * 300 + i * 40, x + 1.5, y + 2.5));
                    dc.DrawRectangle(new SolidColorBrush(col), null, new Rect(x, y, 3, 5));
                    dc.Pop(); dc.Pop();
                }
                break;
        }
    }

    private static Geometry Star(double x, double y, double r)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(x, y - r), true, true);
            c.LineTo(new Point(x + r * 0.28, y - r * 0.28), false, false); c.LineTo(new Point(x + r, y), false, false);
            c.LineTo(new Point(x + r * 0.28, y + r * 0.28), false, false); c.LineTo(new Point(x, y + r), false, false);
            c.LineTo(new Point(x - r * 0.28, y + r * 0.28), false, false); c.LineTo(new Point(x - r, y), false, false);
            c.LineTo(new Point(x - r * 0.28, y - r * 0.28), false, false);
        }
        g.Freeze();
        return g;
    }

    private static void DrawCloud(DrawingContext dc, double x, double y, double w, double h) =>
        dc.DrawEllipse(CloudBrush, null, new Point(x + w / 2, y + h / 2), w / 2, h / 2);

    private static Color Argb(uint argb, Color fallback) =>
        argb == 0 ? fallback : Color.FromArgb(0xFF, (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    /// <summary>Cool blue below 45 °C, through green and orange, to red at 90 °C.</summary>
    public static Color HeatColor(double t)
    {
        (double at, Color c)[] stops =
        {
            (45, Color.FromRgb(0x64, 0xD2, 0xFF)), (60, Color.FromRgb(0x30, 0xD1, 0x58)),
            (75, Color.FromRgb(0xFF, 0x9F, 0x0A)), (90, Color.FromRgb(0xFF, 0x37, 0x5F))
        };
        if (double.IsNaN(t) || t <= stops[0].at) return stops[0].c;
        for (int i = 1; i < stops.Length; i++)
            if (t <= stops[i].at)
            {
                double f = (t - stops[i - 1].at) / (stops[i].at - stops[i - 1].at);
                var a = stops[i - 1].c; var b = stops[i].c;
                return Color.FromRgb((byte)(a.R + (b.R - a.R) * f), (byte)(a.G + (b.G - a.G) * f), (byte)(a.B + (b.B - a.B) * f));
            }
        return stops[^1].c;
    }

    private void RenderTile(DrawingContext dc, double w, double h)
    {
        var s = _spec!;
        switch (s.Kind)
        {
            case FxKind.Charge:
            {
                // battery outline filling with a liquid whose surface ripples
                double bw = w * 0.66, bh = h * 0.36, x = (w - bw) / 2 - 2, y = (h - bh) / 2;
                var body = new Rect(x, y, bw, bh);
                dc.DrawRoundedRectangle(null, OutlinePen, body, 4, 4);
                dc.DrawRoundedRectangle(OutlinePen.Brush, null, new Rect(x + bw + 1.5, y + bh * 0.3, 2.6, bh * 0.4), 1, 1);
                double f = Math.Clamp(s.A, 0, 1), inner = bw - 4, fx = x + 2 + inner * f;
                var liquid = new StreamGeometry();
                using (var c = liquid.Open())
                {
                    c.BeginFigure(new Point(x + 2, y + 2), true, true);
                    int n = 8;
                    for (int i = 0; i <= n; i++)
                    {
                        double yy = y + 2 + (bh - 4) * i / n;
                        c.LineTo(new Point(fx + 1.6 * Math.Sin(_t * 5 + i * 0.9), yy), true, true);
                    }
                    c.LineTo(new Point(x + 2, y + bh - 2), true, true);
                }
                liquid.Freeze();
                var green = new LinearGradientBrush(Color.FromRgb(0x30, 0xD1, 0x58), Color.FromRgb(0x8C, 0xF5, 0xA6), 0);
                dc.PushClip(new RectangleGeometry(new Rect(x + 2, y + 2, inner, bh - 4), 2, 2));
                dc.DrawGeometry(green, null, liquid);
                dc.Pop();
                var bolt = Geometry.Parse("M 3,0 L 0,5.5 L 2.6,5.5 L 1.6,10 L 6,3.8 L 3.3,3.8 L 4.4,0 Z");
                dc.PushTransform(new TranslateTransform(x + bw / 2 - 3, y + bh / 2 - 5));
                dc.PushOpacity(0.75 + 0.25 * Math.Sin(_t * 3));
                dc.DrawGeometry(White, null, bolt);
                dc.Pop(); dc.Pop();
                break;
            }
            case FxKind.Thermal:
            {
                double temp = double.IsNaN(s.A) ? double.NaN : s.A;
                double r = Math.Min(w, h) / 2 - 4;
                var c = new Point(w / 2, h / 2);
                dc.DrawEllipse(null, TrackPen, c, r, r);
                double frac = double.IsNaN(temp) ? Math.Clamp(s.C, 0, 1) : Math.Clamp(temp / 100.0, 0, 1);
                var col = double.IsNaN(temp) ? Color.FromRgb(0x5A, 0xC8, 0xFA) : HeatColor(temp);
                if (frac > 0.005) dc.DrawGeometry(null, new Pen(new SolidColorBrush(col), 3.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(c, r, frac));
                string txt = double.IsNaN(temp) ? $"{Math.Round(s.C * 100)}%" : $"{Math.Round(temp)}°";
                var ft = new FormattedText(txt, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 12, White, 1.25);
                dc.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - ft.Height / 2));
                break;
            }
            case FxKind.Earbuds:
            {
                // connecting: a ring chasing itself around the headphones; connected: the ring fills to the battery level
                double r = Math.Min(w, h) / 2 - 3; var c = new Point(w / 2, h / 2);
                dc.DrawEllipse(null, TrackPen, c, r, r);
                if (s.A < 0)
                {
                    double rot = _t * 300 % 360;
                    dc.PushTransform(new RotateTransform(rot, c.X, c.Y));
                    dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromRgb(0x5A, 0xC8, 0xFA)), 3.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(c, r, 0.28));
                    dc.Pop();
                }
                else
                {
                    double k = Math.Clamp((_t - _levelAt) / 0.9, 0, 1); k = 1 - Math.Pow(1 - k, 3);
                    double frac = Math.Clamp(s.A, 0, 1) * k;
                    if (frac > 0.005) dc.DrawGeometry(null, new Pen(new SolidColorBrush(LevelColor(s.A)), 3.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(c, r, frac));
                }
                double bounce = s.A >= 0 ? 1 + 0.12 * Math.Sin(Math.Clamp((_t - _levelAt) / 0.4, 0, 1) * Math.PI) : 1 + 0.04 * Math.Sin(_t * 6);
                var g = new FormattedText(DeviceCards.HeadsetGlyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 17 * bounce, White, 1.25);
                dc.DrawText(g, new Point(c.X - g.Width / 2, c.Y - g.Height / 2));
                break;
            }
            case FxKind.Football:
            case FxKind.Goal:
            {
                // two team colours meeting in the middle with the home initials on top
                var hc = Argb(s.HomeArgb, Color.FromRgb(0x5A, 0xC8, 0xFA)); var ac = Argb(s.AwayArgb, Colors.White);
                double r = Math.Min(w, h) / 2 - 3; var c = new Point(w / 2, h / 2);
                dc.PushClip(new EllipseGeometry(c, r, r));
                dc.DrawRectangle(new SolidColorBrush(hc), null, new Rect(0, 0, w / 2, h));
                dc.DrawRectangle(new SolidColorBrush(ac), null, new Rect(w / 2, 0, w / 2, h));
                dc.Pop();
                var ft = new FormattedText("⚽", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI Emoji"), 16 + (s.Kind == FxKind.Goal && _burst is >= 0 and < 0.6 ? 6 * Math.Sin(_burst / 0.6 * Math.PI) : 0), White, 1.25);
                dc.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - ft.Height / 2));
                break;
            }
        }
    }

    private static Geometry Arc(Point c, double r, double frac)
    {
        double a0 = -Math.PI / 2, a1 = a0 + Math.PI * 2 * Math.Min(frac, 0.999);
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(c.X + r * Math.Cos(a0), c.Y + r * Math.Sin(a0)), false, false);
            ctx.ArcTo(new Point(c.X + r * Math.Cos(a1), c.Y + r * Math.Sin(a1)), new Size(r, r), 0, frac > 0.5, SweepDirection.Clockwise, true, true);
        }
        g.Freeze();
        return g;
    }

    /// <summary>True when this spec draws its own tile picture (the glyph / icon are hidden then).</summary>
    public static bool DrawsTile(FxSpec? s) => s != null && s.Kind is FxKind.Charge or FxKind.Thermal or FxKind.Football or FxKind.Goal or FxKind.Earbuds;

    private static Color LevelColor(double frac) => frac <= 0.1 ? Color.FromRgb(0xFF, 0x45, 0x3A) : frac <= 0.2 ? Color.FromRgb(0xFF, 0x9F, 0x0A) : Color.FromRgb(0x30, 0xD1, 0x58);
}
