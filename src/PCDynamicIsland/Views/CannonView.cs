using System;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace PCDynamicIsland.Views;

/// <summary>What the cannon card shows: loaded and waiting, or firing now.</summary>
public sealed record CannonShow(bool Fire, string Left, string Right);

/// <summary>
/// The iftar cannon under the card's text: an old field gun in gold on its wooden wheel, a crescent above. When it fires: a flash at
/// the muzzle, the barrel kicks back, smoke rolls out and a few stars open in the sky. Animates only while it is firing.
/// </summary>
public sealed class CannonView : FrameworkElement
{
    private static readonly Brush Gold = Frozen(0xFF, 0xD9, 0xB1, 0x5C), Deep = Frozen(0xFF, 0x8C, 0x6B, 0x2C), Wood = Frozen(0xFF, 0x6B, 0x4A, 0x2E),
        Sky = Frozen(0xFF, 0x12, 0x14, 0x26), Cream = Frozen(0xFF, 0xF3, 0xE6, 0xC8), Ground = Frozen(0xFF, 0x1E, 0x1A, 0x14);
    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private readonly Stopwatch _clock = new();
    private CannonShow? _show;
    private bool _running;
    private double _last;

    public CannonView()
    {
        IsHitTestVisible = false;
        IsVisibleChanged += (_, _) => { if (!IsVisible) Stop(); };
        Unloaded += (_, _) => Stop();
    }

    public CannonShow? Show
    {
        get => _show;
        set
        {
            if (Equals(value, _show)) return;
            bool fire = value is { Fire: true } && _show is not { Fire: true };
            _show = value;
            if (fire) { _clock.Restart(); if (!_running) { CompositionTarget.Rendering += Frame; _running = true; } }
            else if (value is not { Fire: true }) { Stop(); _clock.Reset(); }
            InvalidateVisual();
        }
    }

    private void Stop()
    {
        if (!_running) return;
        CompositionTarget.Rendering -= Frame;
        _running = false;
    }

    private void Frame(object? sender, EventArgs e)
    {
        double t = _clock.Elapsed.TotalSeconds;
        if (t - _last < 1.0 / 30 && t > _last) return;
        _last = t;
        InvalidateVisual();
        if (t > 5) Stop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (_show == null || w < 40 || h < 40) return;
        var frame = new Rect(0, 0, w, h);
        dc.PushClip(new RectangleGeometry(frame, 12, 12));
        dc.DrawRectangle(Sky, null, frame);
        // crescent and a few still stars
        dc.DrawGeometry(Cream, null, new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(new Point(w - 40, 24), 12, 12), new EllipseGeometry(new Point(w - 34, 20), 11, 11)));
        foreach (var (x, y, r) in new[] { (0.12, 0.18, 1.2), (0.3, 0.3, 0.9), (0.52, 0.12, 1.1), (0.68, 0.34, 0.8), (0.44, 0.4, 0.7) })
            dc.DrawEllipse(Cream, null, new Point(w * x, h * y), r, r);
        double floor = h - 18;
        dc.DrawRectangle(Ground, null, new Rect(0, floor, w, h - floor));

        double t = _show.Fire ? _clock.Elapsed.TotalSeconds : -1;
        double kick = t >= 0 && t < 0.9 ? 12 * Math.Exp(-t * 4) * Math.Sin(Math.Min(1, t / 0.12) * Math.PI / 2) : 0;
        var pivot = new Point(70 - kick, floor - 20);
        // barrel (tilted up), its rings and the carriage tail
        dc.DrawLine(new Pen(Wood, 8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, pivot, new Point(pivot.X - 34, floor - 3));
        dc.PushTransform(new RotateTransform(-16, pivot.X, pivot.Y));
        var barrel = new StreamGeometry();
        using (var g = barrel.Open())
        {
            g.BeginFigure(new Point(pivot.X - 22, pivot.Y - 13), true, true);
            g.LineTo(new Point(pivot.X + 54, pivot.Y - 8), true, true);
            g.LineTo(new Point(pivot.X + 54, pivot.Y + 4), true, true);
            g.LineTo(new Point(pivot.X - 22, pivot.Y + 9), true, true);
        }
        barrel.Freeze();
        dc.DrawGeometry(Gold, null, barrel);
        foreach (var x in new[] { -16.0, 8, 48 }) dc.DrawRoundedRectangle(Deep, null, new Rect(pivot.X + x, pivot.Y - (x > 40 ? 10 : 14), 6, x > 40 ? 16 : 24), 2, 2);
        dc.DrawEllipse(Gold, null, new Point(pivot.X - 24, pivot.Y - 2), 6, 6);
        var muzzle = new Point(pivot.X + 58, pivot.Y - 2);
        dc.Pop();
        // the wheel
        dc.DrawEllipse(null, new Pen(Wood, 6), pivot, 18, 18);
        for (int i = 0; i < 8; i++)
        {
            double a = i * Math.PI / 4 - kick / 18;
            dc.DrawLine(new Pen(Wood, 2), pivot, new Point(pivot.X + 17 * Math.Cos(a), pivot.Y + 17 * Math.Sin(a)));
        }
        dc.DrawEllipse(Gold, null, pivot, 5, 5);

        // the muzzle as seen on screen (rotated by the same 16 degrees)
        double rad = -16 * Math.PI / 180, dx = muzzle.X - pivot.X, dy = muzzle.Y - pivot.Y;
        var mouth = new Point(pivot.X + dx * Math.Cos(rad) - dy * Math.Sin(rad), pivot.Y + dx * Math.Sin(rad) + dy * Math.Cos(rad));
        if (t >= 0) Blast(dc, mouth, t, w, h);

        var right = Text(_show.Right, 17, Gold, FlowDirection.RightToLeft);
        var left = Text(_show.Left, 12, Cream, FlowDirection.RightToLeft);
        dc.DrawText(right, new Point(w - 14, floor - 30 - right.Height / 2));
        dc.DrawText(left, new Point(w - 14, floor - 12 - left.Height / 2));
        dc.Pop();
    }

    private static void Blast(DrawingContext dc, Point mouth, double t, double w, double h)
    {
        if (t < 0.22)
        {
            double r = 8 + t * 130;
            dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0xFF, 0xFF, 0xF4, 0xC8), Color.FromArgb(0, 0xFF, 0x9A, 0x2A)), null, mouth, r, r);
        }
        // smoke: puffs drifting out and up, swelling and thinning
        for (int i = 0; i < 9; i++)
        {
            double age = t - i * 0.05;
            if (age <= 0 || age > 3.2) continue;
            double x = mouth.X + (28 + i * 9) * (1 - Math.Exp(-age * 2.2)) + i % 3 * 4, y = mouth.Y - 8 * age - (i % 4) * 4 + (i % 2) * 6;
            double r = 6 + 9 * Math.Sqrt(age);
            var a = (byte)(120 * Math.Max(0, 1 - age / 3.2));
            var puff = new RadialGradientBrush(Color.FromArgb(a, 0xD6, 0xCF, 0xC0), Color.FromArgb(0, 0xD6, 0xCF, 0xC0));
            dc.DrawEllipse(puff, null, new Point(x, y), r * 1.25, r);
        }
        // stars opening in the sky
        foreach (var (at, x, y, colour) in new[] { (0.7, 0.44, 0.28, 0xFFFFD98A), (1.1, 0.62, 0.2, 0xFFF3E6C8), (1.5, 0.52, 0.44, 0xFF8FD8C0) })
        {
            double age = t - at;
            if (age <= 0 || age > 1.6) continue;
            var c = Color.FromArgb((byte)(255 * (1 - age / 1.6)), (byte)(colour >> 16), (byte)(colour >> 8), (byte)colour);
            var pen = new Pen(new SolidColorBrush(c), 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            double reach = 26 * (1 - Math.Exp(-age * 4));
            for (int i = 0; i < 12; i++)
            {
                double a = i * Math.PI / 6;
                var from = new Point(w * x + Math.Cos(a) * reach * 0.55, h * y + Math.Sin(a) * reach * 0.55 + age * age * 6);
                var to = new Point(w * x + Math.Cos(a) * reach, h * y + Math.Sin(a) * reach + age * age * 9);
                dc.DrawLine(pen, from, to);
            }
        }
    }

    private FormattedText Text(string s, double size, Brush brush, FlowDirection flow) =>
        new(s, CultureInfo.CurrentCulture, flow, Face, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static Brush Frozen(byte a, byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
}
