using System;

namespace PCDynamicIsland.Core;

/// <summary>Where to crop the pictures of the match cards (pure, testable).</summary>
public static class ImageCrop
{
    /// <summary>
    /// A square around a player's face: the face fills about 40% of the width, sitting slightly above the centre so the chin and
    /// collar show, like a TV graphic. Without a face (none found, or a shirt picture) the square is taken from the top of a portrait
    /// photo (where the head almost always is) or the centre of a landscape one. Always inside the image.
    /// </summary>
    public static (int X, int Y, int Size) FaceSquare(int imgW, int imgH, (double X, double Y, double W, double H)? face)
    {
        int max = Math.Min(imgW, imgH);
        if (max <= 0) return (0, 0, 0);
        if (face is not { W: > 0, H: > 0 } f)
        {
            int s0 = max;
            int x0 = (imgW - s0) / 2;
            int y0 = imgH > imgW ? (int)Math.Round(Math.Min(imgH - s0, imgH * 0.04)) : (imgH - s0) / 2;
            return (x0, y0, s0);
        }
        int s = (int)Math.Round(Math.Clamp(Math.Max(f.W, f.H) * 2.5, Math.Min(max, 24), max));
        double cx = f.X + f.W / 2, cy = f.Y + f.H / 2 + f.H * 0.18;
        int x = (int)Math.Round(Math.Clamp(cx - s / 2.0, 0, imgW - s));
        int y = (int)Math.Round(Math.Clamp(cy - s / 2.0, 0, imgH - s));
        return (x, y, s);
    }

    /// <summary>
    /// The visible part of a crest (alpha above a threshold), so every crest fills its disc the same way whatever empty margin the file
    /// has. <paramref name="bgra"/> = rows of 32-bit BGRA pixels. Null when the picture is fully transparent.
    /// </summary>
    public static (int X, int Y, int W, int H)? OpaqueBounds(byte[] bgra, int w, int h, int stride, byte threshold = 24)
    {
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (int y = 0; y < h; y++)
        {
            int row = y * stride;
            for (int x = 0; x < w; x++)
            {
                if (bgra[row + x * 4 + 3] <= threshold) continue;
                if (x < x0) x0 = x;
                if (x > x1) x1 = x;
                if (y < y0) y0 = y;
                y1 = y;
            }
        }
        return x1 < 0 ? null : (x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    /// <summary>
    /// Share (0-1) of the crest's visible pixels that are dark. A crest with much dark ink (navy, black) vanishes on the black island
    /// and is drawn on a light disc; a bright one is drawn on its own with a soft glow. Pixels are premultiplied BGRA.
    /// </summary>
    public static double DarkShare(byte[] bgra, int w, int h, int stride)
    {
        double dark = 0, n = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * stride + x * 4;
                int a = bgra[i + 3];
                if (a < 128) continue;
                double lum = (0.0722 * bgra[i] + 0.7152 * bgra[i + 1] + 0.2126 * bgra[i + 2]) / a;   // straight colour, 0-1
                n++;
                if (lum < 0.2) dark++;
            }
        return n <= 0 ? 0 : dark / n;
    }
}
