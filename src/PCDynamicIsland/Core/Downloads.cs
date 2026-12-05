using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>A download in progress: its final name, bytes so far and speed (bytes / s over the last seconds).</summary>
public sealed record DownloadItem(string TempPath, string Name, long Bytes, double Speed, DateTime StartedUtc);

/// <summary>
/// Browser downloads seen in the Downloads folder: Chromium browsers (Brave, Opera, Chrome, Edge) write "name.crdownload" (first
/// "Unconfirmed 123.crdownload"), Opera may use ".opdownload", Firefox "name.part". The temporary file growing = in progress; renamed
/// to the final name = done. Pure helpers.
/// </summary>
public static class LiveDownloads
{
    private static readonly string[] TempExt = { ".crdownload", ".part", ".opdownload", ".partial" };

    public static bool IsTemp(string path) => TempExt.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    /// <summary>"setup.zip.crdownload" -> "setup.zip"; "Unconfirmed 12345.crdownload" -> "" (name not known yet).</summary>
    public static string FinalName(string tempPath)
    {
        string n = Path.GetFileName(tempPath);
        foreach (var e in TempExt) if (n.EndsWith(e, StringComparison.OrdinalIgnoreCase)) { n = n[..^e.Length]; break; }
        if (n.StartsWith("Unconfirmed ", StringComparison.OrdinalIgnoreCase) && n[12..].All(char.IsDigit)) return "";
        return n;
    }

    /// <summary>"340 KB", "45.2 MB", "1.3 GB".</summary>
    public static string Size(long bytes) => bytes >= 1L << 30 ? (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.InvariantCulture) + " GB"
        : bytes >= 1L << 20 ? (bytes / (double)(1L << 20)).ToString(bytes >= 100L << 20 ? "0" : "0.0", CultureInfo.InvariantCulture) + " MB"
        : Math.Max(1, bytes >> 10).ToString(CultureInfo.InvariantCulture) + " KB";

    /// <summary>The chip on the island: "setup.zip · 45 MB · 2.1 MB/s" (or "2 downloads · 120 MB").</summary>
    public static string Chip(IReadOnlyList<DownloadItem> items)
    {
        if (items.Count == 0) return "";
        if (items.Count > 1) return $"{items.Count} downloads · {Size(items.Sum(i => i.Bytes))}";
        var d = items[0];
        string name = d.Name.Length == 0 ? "Download" : Formatters.Truncate(d.Name, 18);
        return $"{name} · {Size(d.Bytes)}" + (d.Speed > 1024 ? $" · {Formatters.Speed(d.Speed)}" : "");
    }
}
