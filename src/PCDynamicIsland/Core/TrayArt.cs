using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace PCDynamicIsland.Core;

/// <summary>What the tray icon is doing right now.</summary>
public enum TrayMood { Rest, Shimmer, Music, Goal, Ping }

/// <summary>The island's tray icon shapes: the little black island with its gold rim, a marble gem with a gold vein, or a gold ring.</summary>
public enum TrayStyle { Island, Gem, Ring }

/// <summary>
/// Draws one frame of the tray icon, designed on a 20-unit square and drawn four times larger before it is shrunk, so it stays crisp at
/// any screen scale. Pure drawing: the same inputs, the same picture.
/// </summary>
public static class TrayArt
{
    private static readonly Color Gold = Color.FromArgb(0xF2, 0xCE, 0x6B), GoldDeep = Color.FromArgb(0xB8, 0x8C, 0x37), Stone = Color.FromArgb(0x0E, 0x0E, 0x12),
        Ivory = Color.FromArgb(0xF6, 0xF1, 0xE6);

    /// <summary>Frames each mood runs through before it repeats or ends.</summary>
    public static int Frames(TrayMood m) => m switch { TrayMood.Shimmer => 14, TrayMood.Goal => 8, TrayMood.Ping => 6, _ => 1 };

    /// <param name="frame">Which step of the mood.</param>
    /// <param name="levels">Music: the bar heights, each 0..4.</param>
    /// <param name="rim">The rim's colour (gold, or amber / red / grey for the PC's state).</param>
    /// <param name="tint">A goal's team colour or a notification's colour.</param>
    public static Bitmap Draw(int size, TrayStyle style, TrayMood mood, int frame, int levels, Color rim, Color tint)
    {
        const int big = 80;
        using var canvas = new Bitmap(big, big, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(canvas))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.ScaleTransform(big / 20f, big / 20f);
            if (mood == TrayMood.Goal) Ball(g, frame, tint);
            else
            {
                var (a, b, c, d) = Levels(levels);
                bool music = mood == TrayMood.Music;
                switch (style)
                {
                    case TrayStyle.Gem: Gem(g, rim, music, new[] { a, b, c }, mood == TrayMood.Shimmer ? frame : -1); break;
                    case TrayStyle.Ring: RingShape(g, rim, music, a, mood == TrayMood.Shimmer ? frame : -1); break;
                    default: Island(g, rim, music, new[] { a, b, c, d }, mood == TrayMood.Shimmer ? frame : -1); break;
                }
                if (mood == TrayMood.Ping && frame % 2 == 0)
                {
                    using var dot = new SolidBrush(tint);
                    using var edge = new Pen(Stone, 1.1f);
                    g.FillEllipse(dot, 12.4f, 0.6f, 7.2f, 7.2f);
                    g.DrawEllipse(edge, 12.4f, 0.6f, 7.2f, 7.2f);
                }
            }
        }
        var small = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(canvas, new Rectangle(0, 0, size, size), new Rectangle(0, 0, big, big), GraphicsUnit.Pixel);
        }
        return small;
    }

    private static (int, int, int, int) Levels(int packed) => (packed & 7, (packed >> 3) & 7, (packed >> 6) & 7, (packed >> 9) & 7);

    /// <summary>Four bar heights (0..4 each) packed into one number.</summary>
    public static int Pack(int a, int b, int c, int d) => Math.Clamp(a, 0, 4) | Math.Clamp(b, 0, 4) << 3 | Math.Clamp(c, 0, 4) << 6 | Math.Clamp(d, 0, 4) << 9;

    private static GraphicsPath Capsule(RectangleF r)
    {
        var p = new GraphicsPath();
        float d = r.Height;
        p.AddArc(r.X, r.Y, d, d, 90, 180);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 180);
        p.CloseFigure();
        return p;
    }

    private static void Bars(Graphics g, int[] levels, float x, float step, float width, float centre)
    {
        using var gold = new SolidBrush(Gold);
        for (int i = 0; i < levels.Length; i++)
        {
            float h = 2.2f + levels[i] * 1.45f;
            g.FillRectangle(gold, x + i * step, centre - h / 2, width, h);
        }
    }

    private static void Island(Graphics g, Color rim, bool music, int[] levels, int shimmer)
    {
        var r = new RectangleF(0.8f, 4.2f, 18.4f, 11.6f);
        using var body = Capsule(r);
        using (var fill = new SolidBrush(Stone)) g.FillPath(fill, body);
        using (var pen = new Pen(rim, 1.5f)) g.DrawPath(pen, body);
        if (music) Bars(g, levels, 4.6f, 3f, 1.9f, 10);
        else
        {
            using var dot = new SolidBrush(Gold);
            g.FillEllipse(dot, 3.8f, 7.8f, 4.4f, 4.4f);
            using var line = new Pen(Color.FromArgb(0xD0, Ivory), 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(line, 11, 10, 15.2f, 10);
        }
        if (shimmer >= 0)
        {
            // a spark of light running once round the rim
            var (x, y) = OnCapsule(r, shimmer / (float)Frames(TrayMood.Shimmer));
            using var halo = new SolidBrush(Color.FromArgb(0x70, 0xFF, 0xF4, 0xCC));
            using var spark = new SolidBrush(Color.White);
            g.FillEllipse(halo, x - 2.6f, y - 2.6f, 5.2f, 5.2f);
            g.FillEllipse(spark, x - 1.3f, y - 1.3f, 2.6f, 2.6f);
        }
    }

    /// <summary>The point a share <paramref name="k"/> of the way round a capsule, from the top left going clockwise.</summary>
    public static (float X, float Y) OnCapsule(RectangleF r, float k)
    {
        float radius = r.Height / 2, straight = r.Width - r.Height, round = (float)(Math.PI * radius), total = 2 * straight + 2 * round;
        float s = (k - (float)Math.Floor(k)) * total;
        float cl = r.X + radius, cr = r.Right - radius, cy = r.Y + radius;
        if (s < straight) return (cl + s, r.Y);
        s -= straight;
        if (s < round) { double a = -Math.PI / 2 + s / radius; return (cr + radius * (float)Math.Cos(a), cy + radius * (float)Math.Sin(a)); }
        s -= round;
        if (s < straight) return (cr - s, r.Bottom);
        s -= straight;
        double b = Math.PI / 2 + s / radius;
        return (cl + radius * (float)Math.Cos(b), cy + radius * (float)Math.Sin(b));
    }

    private static void Gem(Graphics g, Color rim, bool music, int[] levels, int shimmer)
    {
        using (var fill = new SolidBrush(Stone)) g.FillEllipse(fill, 1, 1, 18, 18);
        int glow = shimmer < 0 ? 0xC0 : 0x60 + (int)(0x9F * Math.Sin(Math.PI * shimmer / Frames(TrayMood.Shimmer)));
        if (music) Bars(g, levels, 5.6f, 3.2f, 2.2f, 10);
        else
        {
            var vein = new[] { new PointF(3.4f, 14.6f), new PointF(6.8f, 11.8f), new PointF(8.4f, 12.2f), new PointF(11.2f, 8.2f), new PointF(13.2f, 8.4f), new PointF(16.8f, 5.2f) };
            using (var soft = new Pen(Color.FromArgb(glow / 3, Gold), 3.6f) { LineJoin = LineJoin.Round }) g.DrawLines(soft, vein);
            using (var core = new Pen(Color.FromArgb(Math.Min(255, glow + 40), Gold), 1.5f) { LineJoin = LineJoin.Round }) g.DrawLines(core, vein);
            using var twig = new Pen(Color.FromArgb(glow, GoldDeep), 1f);
            g.DrawLine(twig, 11.2f, 8.2f, 9.6f, 4.8f);
        }
        using var pen = new Pen(rim, 1.6f);
        g.DrawEllipse(pen, 1.2f, 1.2f, 17.6f, 17.6f);
    }

    private static void RingShape(Graphics g, Color rim, bool music, int level, int shimmer)
    {
        using (var back = new SolidBrush(Stone)) g.FillEllipse(back, 0.8f, 0.8f, 18.4f, 18.4f);
        using (var ring = new Pen(rim, 3.2f)) g.DrawEllipse(ring, 3, 3, 14, 14);
        if (shimmer >= 0)
        {
            using var bright = new Pen(Color.FromArgb(0xF0, 0xFF, 0xF6, 0xD8), 3.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(bright, 3, 3, 14, 14, shimmer * 360f / Frames(TrayMood.Shimmer) - 90, 55);
        }
        float size = music ? 3.2f + level * 1.5f : 4.6f;
        using var core = new SolidBrush(music ? Gold : Ivory);
        g.FillEllipse(core, 10 - size / 2, 10 - size / 2, size, size);
    }

    /// <summary>A goal: a match ball turning inside a ring of the scoring side's colour.</summary>
    private static void Ball(Graphics g, int frame, Color tint)
    {
        using (var ring = new Pen(tint, 2f)) g.DrawEllipse(ring, 1.2f, 1.2f, 17.6f, 17.6f);
        using (var white = new SolidBrush(Color.FromArgb(0xF7, 0xF7, 0xF7))) g.FillEllipse(white, 2.8f, 2.8f, 14.4f, 14.4f);
        using var black = new SolidBrush(Color.FromArgb(0x17, 0x17, 0x1C));
        float spin = frame * (360f / 5) / Frames(TrayMood.Goal);
        PointF At(double deg, double r) => new((float)(10 + r * Math.Cos((deg + spin - 90) * Math.PI / 180)), (float)(10 + r * Math.Sin((deg + spin - 90) * Math.PI / 180)));
        // the classic ball seen face on: one patch in the middle, five at the edge, a seam running out to each
        g.FillPolygon(black, new[] { At(0, 3.5), At(72, 3.5), At(144, 3.5), At(216, 3.5), At(288, 3.5) });
        using var seam = new Pen(Color.FromArgb(0xB0, 0x17, 0x17, 0x1C), 0.8f);
        for (int i = 0; i < 5; i++) g.DrawLine(seam, At(i * 72, 3.4), At(i * 72, 5.6));
        using var edge = new GraphicsPath();
        edge.AddEllipse(2.8f, 2.8f, 14.4f, 14.4f);
        var saved = g.Save();
        g.SetClip(edge, CombineMode.Intersect);
        for (int i = 0; i < 5; i++)
        {
            var c = At(i * 72, 7.4);
            g.FillEllipse(black, c.X - 2.1f, c.Y - 2.1f, 4.2f, 4.2f);
        }
        g.Restore(saved);
    }
}
