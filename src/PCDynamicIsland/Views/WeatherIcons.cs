using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace PCDynamicIsland.Views;

/// <summary>
/// Coloured vector weather icons (24x24 design grid) for the keys of <c>WeatherCodes.IconKey</c>. Each icon is built once, frozen and cached as a
/// <see cref="DrawingImage"/>, so showing one costs no layout and no per-frame work. Pure geometry: works without any font. Not yet seen on screen.
/// </summary>
public static class WeatherIcons
{
    public static readonly string[] Keys = { "wx:sun", "wx:moon", "wx:partly-day", "wx:partly-night", "wx:cloud", "wx:fog", "wx:rain", "wx:snow", "wx:storm" };

    private static readonly Dictionary<string, ImageSource> Cache = new();
    private static readonly object Gate = new();

    public static ImageSource? Get(string key)
    {
        if (System.Array.IndexOf(Keys, key) < 0) return null;
        lock (Gate)
        {
            if (!Cache.TryGetValue(key, out var img)) Cache[key] = img = Build(key);
            return img;
        }
    }

    private static Brush B(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
    private static Pen P(string hex, double w) { var p = new Pen(B(hex), w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }

    private static string Inv(FormattableString f) => f.ToString(CultureInfo.InvariantCulture);   // "4.6" never "4,6" (Egyptian/German locales)

    private static Geometry G(string data, Transform? t = null) { var g = Geometry.Parse(data); if (t != null) { g = g.Clone(); g.Transform = t; } g.Freeze(); return g; }

    private const string CloudPath = "M7,19 A4,4 0 0 1 6.6,11.05 A5.5,5.5 0 0 1 17.2,9.6 A4.7,4.7 0 0 1 17,19 Z";

    private static void Cloud(DrawingGroup d, string fill, double scale = 1, double dx = 0, double dy = 0)
    {
        var t = new TransformGroup(); t.Children.Add(new ScaleTransform(scale, scale, 12, 12)); t.Children.Add(new TranslateTransform(dx, dy));
        d.Children.Add(new GeometryDrawing(B(fill), null, G(CloudPath, t)));
    }

    private static void Sun(DrawingGroup d, double cx, double cy, double r, double rays)
    {
        d.Children.Add(new GeometryDrawing(B("#FFD60A"), null, G(Inv($"M{cx - r},{cy} A{r},{r} 0 1 1 {cx + r},{cy} A{r},{r} 0 1 1 {cx - r},{cy} Z"))));
        var pen = P("#FFD60A", 1.7);
        for (int i = 0; i < 8; i++)
        {
            double a = i * System.Math.PI / 4, c = System.Math.Cos(a), s = System.Math.Sin(a);
            d.Children.Add(new GeometryDrawing(null, pen, G(Inv($"M{cx + c * (r + 1.6)},{cy + s * (r + 1.6)} L{cx + c * (r + rays)},{cy + s * (r + rays)}"))));
        }
    }

    private static void Moon(DrawingGroup d, double scale = 1, double dx = 0, double dy = 0)
    {
        var t = new TransformGroup(); t.Children.Add(new ScaleTransform(scale, scale, 12, 12)); t.Children.Add(new TranslateTransform(dx, dy));
        d.Children.Add(new GeometryDrawing(B("#E5E5EA"), null, G("M16.5,16 A7.5,7.5 0 1 1 9.5,4.5 A5.8,5.8 0 0 0 16.5,16 Z", t)));
    }

    private static ImageSource Build(string key)
    {
        var d = new DrawingGroup();
        // transparent 24x24 box so every icon has the same size
        d.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 24, 24))));
        switch (key)
        {
            case "wx:sun": Sun(d, 12, 12, 4.6, 3.2); break;
            case "wx:moon": Moon(d); break;
            case "wx:partly-day": Sun(d, 8, 8, 3.2, 2.2); Cloud(d, "#F2F2F7", 0.82, 3, 3.5); break;
            case "wx:partly-night": Moon(d, 0.62, -5, -5.5); Cloud(d, "#F2F2F7", 0.82, 3, 3.5); break;
            case "wx:cloud": Cloud(d, "#F2F2F7"); break;
            case "wx:fog":
                Cloud(d, "#C7C7CC", 0.9, 1, -3);
                d.Children.Add(new GeometryDrawing(null, P("#AEAEB2", 1.6), G("M4,18.5 L20,18.5 M6,21.5 L18,21.5")));
                break;
            case "wx:rain":
                Cloud(d, "#C7C7CC", 0.9, 1, -3);
                d.Children.Add(new GeometryDrawing(null, P("#64D2FF", 1.7), G("M8,16.5 L7,20 M12.5,16.5 L11.5,20 M17,16.5 L16,20")));
                break;
            case "wx:snow":
                Cloud(d, "#C7C7CC", 0.9, 1, -3);
                foreach (var x in new[] { 8.0, 12.5, 17.0 })
                    d.Children.Add(new GeometryDrawing(B("#FFFFFF"), null, G(Inv($"M{x - 1.1},19 A1.1,1.1 0 1 1 {x + 1.1},19 A1.1,1.1 0 1 1 {x - 1.1},19 Z"))));
                break;
            case "wx:storm":
                Cloud(d, "#8E8E93", 0.9, 1, -3);
                d.Children.Add(new GeometryDrawing(B("#FFD60A"), null, G("M13,14.5 L9,20 L12,20 L11,23.5 L16,17.5 L13,17.5 L14,14.5 Z")));
                break;
        }
        d.Freeze();
        var img = new DrawingImage(d); img.Freeze();
        return img;
    }
}
