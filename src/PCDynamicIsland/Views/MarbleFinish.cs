using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The black marble finish (Settings > Appearance): the slab as a brush for the island's body (drawn once, then kept as a picture, so it
/// costs nothing while the island animates), a gold rim that catches the light at the top-left and glints at the bottom-right, and the
/// polish over it: a soft light from above and a faint gold inner edge.
/// </summary>
public static class MarbleFinish
{
    // the slab's veins, generated once: the stone and the lit veins are drawn from the same outlines, so a glow lies exactly on its vein
    private static readonly IReadOnlyList<MarbleVein> Slab = Marble.Slab();

    public static readonly Brush Body = BuildBody();

    /// <summary>The same slab seen a little further along, for the second island beside the first.</summary>
    public static readonly Brush BodyBeside = Beside(Body);

    // the slab's left part instead of its middle (moving the brush itself would leave most of the island unpainted)
    private static Brush Beside(Brush b) { var c = (DrawingBrush)b.CloneCurrentValue(); c.AlignmentX = AlignmentX.Left; c.Freeze(); return c; }

    /// <summary>The same slab under a warm brown wash: quieter veins, easier on the eyes (the calm resting islands).</summary>
    public static readonly Brush WarmBody = Washed(Body, Color.FromArgb(0x80, 0x2A, 0x1E, 0x12));
    public static readonly Brush WarmBodyBeside = Beside(WarmBody);
    public static readonly Brush WarmRim = F(new SolidColorBrush(Color.FromArgb(0x80, 0xD2, 0xAC, 0x74)));

    private static Brush Washed(Brush stone, Color wash)
    {
        var g = new DrawingGroup();
        using (var dc = g.Open())
        {
            dc.DrawDrawing(((DrawingBrush)stone).Drawing);
            dc.DrawRectangle(F(new SolidColorBrush(wash)), null, new Rect(0, 0, Marble.Width, Marble.Height));
        }
        g.Freeze();
        var b = new DrawingBrush(g) { Stretch = Stretch.None, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Top };
        RenderOptions.SetCachingHint(b, CachingHint.Cache);
        b.Freeze();
        return b;
    }

    // the gold rim: brightest where the light falls (top left, bottom right) but never fading to nothing, so no corner looks cut
    public static readonly Brush Rim = F(new LinearGradientBrush(new GradientStopCollection
    {
        new(Color.FromArgb(0xE0, 0xF0, 0xD9, 0x9E), 0), new(Color.FromArgb(0xB4, 0xDB, 0xB8, 0x6C), 0.22), new(Color.FromArgb(0x8C, 0xCB, 0xA6, 0x5E), 0.5),
        new(Color.FromArgb(0x9C, 0xCB, 0xA6, 0x5E), 0.78), new(Color.FromArgb(0xC8, 0xE8, 0xCA, 0x86), 1)
    }, new Point(0, 0), new Point(1, 1)));

    public static readonly Brush InnerRim = F(new LinearGradientBrush(Color.FromArgb(0x3A, 0xE6, 0xC8, 0x86), Color.FromArgb(0x08, 0xE6, 0xC8, 0x86), 90));

    public static readonly Brush Polish = F(new LinearGradientBrush(new GradientStopCollection
    {
        new(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF), 0), new(Color.FromArgb(0x07, 0xFF, 0xF4, 0xE0), 0.3), new(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.55),
        new(Color.FromArgb(0x0A, 0xD9, 0xB5, 0x6A), 1)
    }, new Point(0, 0), new Point(0.35, 1)));

    /// <summary>A soft dark cloud laid under the island's text: the veins fade behind the letters and stay bright around them.</summary>
    public static readonly Brush Plate = F(new RadialGradientBrush(new GradientStopCollection
    {
        new(Color.FromArgb(0xB0, 0, 0, 0), 0), new(Color.FromArgb(0x8C, 0, 0, 0), 0.5), new(Color.FromArgb(0x34, 0, 0, 0), 0.85), new(Color.FromArgb(0, 0, 0, 0), 1)
    }));

    /// <summary>Text on the marble for skins that are made for a light body (champagne, like the veins).</summary>
    public static readonly Brush Champagne = F(new SolidColorBrush(Color.FromRgb(0xE6, 0xD5, 0xB0)));

    private static readonly Dictionary<uint, Brush> Lights = new();

    /// <summary>The gold veins drawn again as light in the colour of a moment (a goal, a notification, a finished download): the vein itself
    /// brighter and tinted, with a soft halo of the colour around it. Drawn once per colour and kept as a picture; the window lays it over
    /// the stone and fades it in and out.</summary>
    public static Brush VeinLight(uint argb)
    {
        argb |= 0xFF000000;
        lock (Lights)
        {
            if (Lights.TryGetValue(argb, out var b)) return b;
            if (Lights.Count >= 3) Lights.Clear();          // each one is a picture: three colours at a time is plenty
            return Lights[argb] = BuildLight(argb);
        }
    }

    private static Brush BuildLight(uint argb)
    {
        var c = Color.FromRgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        uint hotArgb = CardColors.Light(argb, 0.55);
        var hot = Color.FromRgb((byte)(hotArgb >> 16), (byte)(hotArgb >> 8), (byte)hotArgb);
        var soft = new Pen(Solid(c, 0.14), 4.5) { LineJoin = PenLineJoin.Round }; soft.Freeze();
        var g = new DrawingGroup();
        using (var dc = g.Open())
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, Marble.Width, Marble.Height)));
            foreach (var v in Slab)
            {
                if (!v.Gold) continue;                                           // the white hairlines stay dark
                dc.DrawGeometry(Solid(c, Math.Min(0.6, v.Alpha * 0.9)), soft, Poly(v.Bleed));
                dc.DrawGeometry(Solid(hot, Math.Min(1, v.Alpha * 1.5)), null, Poly(v.Core));
            }
            dc.Pop();
        }
        g.Freeze();
        // kept as a picture: fading a vector brush in and out on every beat drew every vein again each time (a tenth of a CPU core while music played)
        try
        {
            // as sharp as the screen shows it (the island's own scale is below 1), not sharper: a bigger picture is memory the eye can't use
            double dpi = System.Windows.Application.Current?.MainWindow is { } w ? VisualTreeHelper.GetDpi(w).DpiScaleX : 1.0;
            double scale = Math.Clamp(dpi, 1.0, 2.0);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) dc.DrawDrawing(g);
            var rtb = new RenderTargetBitmap((int)Math.Ceiling(Marble.Width * scale), (int)Math.Ceiling(Marble.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            var ib = new ImageBrush(rtb) { Stretch = Stretch.None, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Top };
            ib.Freeze();
            return ib;
        }
        catch (Exception ex)
        {
            Logger.Error("Vein light picture failed", ex);
            var b = new DrawingBrush(g) { Stretch = Stretch.None, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Top };
            RenderOptions.SetCachingHint(b, CachingHint.Cache);
            b.Freeze();
            return b;
        }
    }

    private static T F<T>(T f) where T : Freezable { f.Freeze(); return f; }

    private static Brush BuildBody()
    {
        var g = new DrawingGroup();
        using (var dc = g.Open())
        {
            var slab = new Rect(0, 0, Marble.Width, Marble.Height);
            dc.PushClip(new RectangleGeometry(slab));
            dc.DrawRectangle(F(new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x13))), null, slab);
            // the stone's depth: broad soft patches a shade lighter (warm grey) or darker
            foreach (var (x, y, rx, ry, a, light) in new[]
            {
                (110.0, 40.0, 170.0, 70.0, 0x12, true), (390.0, 190.0, 210.0, 110.0, 0x0E, true), (230.0, 340.0, 190.0, 100.0, 0x0F, true),
                (300.0, 110.0, 150.0, 80.0, 0x70, false), (40.0, 250.0, 130.0, 120.0, 0x60, false), (470.0, 40.0, 120.0, 70.0, 0x58, false),
            })
            {
                var c = light ? Color.FromArgb((byte)a, 0xC8, 0xC2, 0xB8) : Color.FromArgb((byte)a, 0, 0, 0);
                dc.DrawEllipse(F(new RadialGradientBrush(c, Color.FromArgb(0, c.R, c.G, c.B))), null, new Point(x, y), rx, ry);
            }
            foreach (var v in Slab)
            {
                var core = v.Gold ? Color.FromRgb(0xDB, 0xB7, 0x6C) : Color.FromRgb(0xE9, 0xE5, 0xDD);
                var soak = v.Gold ? Color.FromRgb(0xB0, 0x8A, 0x45) : core;
                dc.DrawGeometry(Solid(soak, v.Alpha * (v.Gold ? 0.16 : 0.35)), null, Poly(v.Bleed));
                dc.DrawGeometry(Solid(core, v.Alpha), null, Poly(v.Core));
            }
            dc.Pop();
        }
        g.Freeze();
        // the island is a window onto the slab: its top centre at the slab's top centre, the rest cut off by the island's rounded edge
        var b = new DrawingBrush(g) { Stretch = Stretch.None, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Top };
        RenderOptions.SetCachingHint(b, CachingHint.Cache);
        RenderOptions.SetCacheInvalidationThresholdMinimum(b, 0.5);
        RenderOptions.SetCacheInvalidationThresholdMaximum(b, 2);
        b.Freeze();
        return b;
    }

    private static Brush Solid(Color c, double a) => F(new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(a, 0, 1) * 255), c.R, c.G, c.B)));

    private static Geometry Poly((double X, double Y)[] pts)
    {
        var g = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(pts[0].X, pts[0].Y), true, true);
            var rest = new List<Point>(pts.Length - 1);
            for (int i = 1; i < pts.Length; i++) rest.Add(new Point(pts[i].X, pts[i].Y));
            ctx.PolyLineTo(rest, false, true);
        }
        g.Freeze();
        return g;
    }
}
