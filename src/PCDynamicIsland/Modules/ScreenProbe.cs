using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>Small questions about screens and windows: which program a window belongs to, what stands on a screen, and a tiny grey
/// picture of it (used only to notice movement; it is compared and thrown away, never saved).</summary>
public static class ScreenProbe
{
    public const int Cols = 64, Rows = 36;

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, int rop);

    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder name, ref uint size);

    /// <summary>The screen as 64 x 36 brightness values, or null when it can't be read.</summary>
    public static byte[]? Thumbnail(Rectangle screen)
    {
        IntPtr src = GetDC(IntPtr.Zero), mem = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            if (src == IntPtr.Zero) return null;
            mem = CreateCompatibleDC(src);
            bmp = CreateCompatibleBitmap(src, Cols, Rows);
            old = SelectObject(mem, bmp);
            SetStretchBltMode(mem, 4);      // HALFTONE: every pixel counts
            if (!StretchBlt(mem, 0, 0, Cols, Rows, src, screen.Left, screen.Top, screen.Width, screen.Height, 0x00CC0020)) return null;
            SelectObject(mem, old); old = IntPtr.Zero;
            using var small = Image.FromHbitmap(bmp);
            var data = small.LockBits(new Rectangle(0, 0, Cols, Rows), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[data.Stride];
                var grey = new byte[Cols * Rows];
                for (int y = 0; y < Rows; y++)
                {
                    Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, data.Stride);
                    for (int x = 0; x < Cols; x++) grey[y * Cols + x] = (byte)((row[x * 4] * 11 + row[x * 4 + 1] * 59 + row[x * 4 + 2] * 30) / 100);
                }
                return grey;
            }
            finally { small.UnlockBits(data); }
        }
        catch (Exception ex) { Logger.Info("Screen thumbnail: " + ex.GetType().Name); return null; }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(mem, old);
            if (bmp != IntPtr.Zero) DeleteObject(bmp);
            if (mem != IntPtr.Zero) DeleteDC(mem);
            if (src != IntPtr.Zero) ReleaseDC(IntPtr.Zero, src);
        }
    }

    /// <summary>The full path of a process's program ("" when Windows won't say). Works for protected games too.</summary>
    public static string ProgramPath(uint pid)
    {
        var h = OpenProcess(0x1000, false, pid);       // PROCESS_QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return "";
        try
        {
            var sb = new StringBuilder(1024);
            uint n = (uint)sb.Capacity;
            return QueryFullProcessImageNameW(h, 0, sb, ref n) ? sb.ToString() : "";
        }
        finally { CloseHandle(h); }
    }

    public static string ProcessName(uint pid)
    {
        try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; }
        catch { return ""; }
    }

    /// <summary>The programs with a window showing on this screen (its centre is on it).</summary>
    public static List<string> ProgramsOn(Rectangle screen)
    {
        var pids = new HashSet<uint>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h) || !NativeMethods.GetWindowRect(h, out var r)) return true;
            if (r.Right - r.Left < 200 || r.Bottom - r.Top < 120) return true;
            if (!screen.Contains((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2)) return true;
            NativeMethods.GetWindowThreadProcessId(h, out uint pid);
            pids.Add(pid);
            return true;
        }, IntPtr.Zero);
        var names = new List<string>();
        foreach (var pid in pids) { var n = ProcessName(pid); if (n.Length > 0) names.Add(n); }
        return names;
    }
}
