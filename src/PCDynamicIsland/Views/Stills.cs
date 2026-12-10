using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PCDynamicIsland.Views;

/// <summary>Draws a window or one of its parts from its own visuals into a PNG (never from the screen, so the window can sit off-screen):
/// for the catalogue of looks (<c>--widget tour-shots</c>).</summary>
public static class Stills
{
    public static void SaveElement(FrameworkElement e, string path, double k = 1.5, Brush? backdrop = null)
    {
        e.UpdateLayout();
        double w = e.ActualWidth, h = e.ActualHeight;
        if (w < 2 || h < 2) return;
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(w * k), (int)Math.Ceiling(h * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
        if (backdrop != null)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) dc.DrawRectangle(backdrop, null, new Rect(0, 0, w, h));
            rtb.Render(dv);
        }
        rtb.Render(e);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
        using var f = File.Create(path); enc.Save(f);
    }

    /// <summary>The window's content on the window's own background.</summary>
    public static void SaveWindow(Window w, string path, double k = 1.5)
    {
        if (w.Content is FrameworkElement root) SaveElement(root, path, k, w.Background);
    }

    /// <summary>The smallest box that holds everything that is not clear, plus a margin (for pictures taken with plenty of room around them).</summary>
    public static Int32Rect OpaqueBox(BitmapSource src, int margin)
    {
        int w = src.PixelWidth, h = src.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        src.CopyPixels(px, stride, 0);
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (px[y * stride + x * 4 + 3] > 8) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
        if (x1 < 0) return new Int32Rect(0, 0, w, h);
        x0 = Math.Max(0, x0 - margin); y0 = Math.Max(0, y0 - margin); x1 = Math.Min(w - 1, x1 + margin); y1 = Math.Min(h - 1, y1 + margin);
        return new Int32Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }
}
