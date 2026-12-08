using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>The island's night sky (midnight to dawn): the black stone becomes deep space with soft clouds of colour, and the gold veins
/// become trails of stars. Drawn once and kept as a picture, like the marble; a second picture holds the stars that twinkle.</summary>
public static class GalaxyFinish
{
    private static Brush? _body, _twinkle;
    public static Brush Body => _body ??= Build(false);
    public static Brush Twinkle => _twinkle ??= Build(true);

    private static T F<T>(T f) where T : Freezable { f.Freeze(); return f; }

    private static Brush Build(bool brightOnly)
    {
        var stars = Galaxy.Sky(Marble.Slab());
        var g = new DrawingGroup();
        using (var dc = g.Open())
        {
            var slab = new Rect(0, 0, Marble.Width, Marble.Height);
            dc.PushClip(new RectangleGeometry(slab));
            if (!brightOnly)
            {
                dc.DrawRectangle(F(new SolidColorBrush(Color.FromRgb(0x05, 0x06, 0x0E))), null, slab);
                // clouds of gas along the sky
                foreach (var (x, y, rx, ry, c, a) in new (double, double, double, double, uint, byte)[]
                {
                    (190, 14, 140, 52, 0x4A2E7A, 0x80), (330, 30, 120, 60, 0x1F3F7E, 0x70), (110, 60, 90, 70, 0x16606A, 0x50),
                    (390, 150, 150, 110, 0x5A2258, 0x50), (200, 240, 190, 120, 0x23306A, 0x60), (90, 360, 140, 100, 0x3B2470, 0x55),
                    (440, 360, 130, 90, 0x155566, 0x40),
                })
                {
                    var col = Color.FromArgb(a, (byte)(c >> 16), (byte)(c >> 8), (byte)c);
                    dc.DrawEllipse(F(new RadialGradientBrush(col, Color.FromArgb(0, col.R, col.G, col.B))), null, new Point(x, y), rx, ry);
                }
                // the milky band, tilted across the top
                dc.PushTransform(new RotateTransform(14, Marble.Width / 2, 40));
                dc.DrawEllipse(F(new RadialGradientBrush(Color.FromArgb(0x26, 0xD8, 0xD0, 0xFF), Color.FromArgb(0, 0xD8, 0xD0, 0xFF))), null, new Point(Marble.Width / 2, 40), 280, 34);
                dc.Pop();
            }
            foreach (var s in stars.Where(s => !brightOnly || s.Bright))
            {
                var c = Color.FromArgb((byte)Math.Round(s.Alpha * 255), (byte)(s.Argb >> 16), (byte)(s.Argb >> 8), (byte)s.Argb);
                if (s.Bright)
                {
                    var halo = Color.FromArgb(0x50, c.R, c.G, c.B);
                    dc.DrawEllipse(F(new RadialGradientBrush(halo, Color.FromArgb(0, c.R, c.G, c.B))), null, new Point(s.X, s.Y), s.R * 4.5, s.R * 4.5);
                    var glint = F(new Pen(F(new SolidColorBrush(Color.FromArgb(0x70, c.R, c.G, c.B))), 0.45));
                    dc.DrawLine(glint, new Point(s.X - s.R * 3.4, s.Y), new Point(s.X + s.R * 3.4, s.Y));
                    dc.DrawLine(glint, new Point(s.X, s.Y - s.R * 3.4), new Point(s.X, s.Y + s.R * 3.4));
                }
                dc.DrawEllipse(F(new SolidColorBrush(c)), null, new Point(s.X, s.Y), s.R, s.R);
            }
            dc.Pop();
        }
        g.Freeze();
        var b = new DrawingBrush(g) { Stretch = Stretch.None, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Top };
        RenderOptions.SetCachingHint(b, CachingHint.Cache);
        RenderOptions.SetCacheInvalidationThresholdMinimum(b, 0.5);
        RenderOptions.SetCacheInvalidationThresholdMaximum(b, 2);
        b.Freeze();
        return b;
    }
}
