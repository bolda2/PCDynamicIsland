using System;
using System.Globalization;

namespace PCDynamicIsland.Core;

public static class Formatters
{
    /// <summary>Times on the island in the 12-hour clock ("8:30 PM"); off = 24-hour ("20:30"). Set from the settings at start.</summary>
    public static bool Use12h { get; set; }

    /// <summary>A clock time as the island shows it: "8:30 PM" (12-hour) or "20:30".</summary>
    public static string Time(DateTime t) =>
        Use12h ? t.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture) : t.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>"Sat 8:30 PM" / "Sat 20:30".</summary>
    public static string DayTime(DateTime t) => t.ToString("ddd ", System.Globalization.CultureInfo.InvariantCulture) + Time(t);

    /// <summary>Bytes/second -> "0 B/s", "340 KB/s", "1.2 MB/s" (binary units, invariant culture).</summary>
    public static string Speed(double bytesPerSecond)
    {
        double b = double.IsNaN(bytesPerSecond) || bytesPerSecond < 0 ? 0 : bytesPerSecond;
        string[] unit = { "B/s", "KB/s", "MB/s", "GB/s" };
        int i = 0;
        while (b >= 1024 && i < unit.Length - 1) { b /= 1024; i++; }
        string num = i == 0 || b >= 10 ? b.ToString("0", CultureInfo.InvariantCulture) : b.ToString("0.0", CultureInfo.InvariantCulture);
        return num + " " + unit[i];
    }

    /// <summary>Value and unit separately ("1.2", "MB/s") for layouts that style them differently. Same rounding as <see cref="Speed"/>.</summary>
    public static (string Value, string Unit) SpeedParts(double bytesPerSecond)
    {
        var s = Speed(bytesPerSecond); int i = s.IndexOf(' ');
        return (s[..i], s[(i + 1)..]);
    }

    /// <summary>Very short form for the compact island: "0", "340K", "1.2M", "12M", "1.1G".</summary>
    public static string SpeedShort(double bytesPerSecond)
    {
        var (v, u) = SpeedParts(bytesPerSecond);
        if (u == "B/s") return v == "0" ? "0" : v + "B";
        return v + u[0];
    }

    /// <summary>mm:ss, or h:mm:ss from one hour up.</summary>
    public static string Clock(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes:00}:{t.Seconds:00}";
    }

    /// <summary>Bytes -> "512 MB", "7.4 GB" (binary units, invariant culture).</summary>
    public static string Size(double bytes)
    {
        double b = double.IsNaN(bytes) || bytes < 0 ? 0 : bytes;
        string[] unit = { "B", "KB", "MB", "GB", "TB" };
        int i = 0;
        while (b >= 1024 && i < unit.Length - 1) { b /= 1024; i++; }
        string num = i == 0 || b >= 10 ? b.ToString("0", CultureInfo.InvariantCulture) : b.ToString("0.0", CultureInfo.InvariantCulture);
        return num + " " + unit[i];
    }

    /// <summary>"5h 12m", "42m", "&lt;1m".</summary>
    public static string Duration(TimeSpan t) =>
        t.TotalMinutes < 1 ? "<1m" : t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m" : $"{(int)t.TotalMinutes}m";

    public static string Truncate(string s, int max) => s.Length <= max ? s : s.Substring(0, Math.Max(0, max - 1)) + "\u2026";
}
