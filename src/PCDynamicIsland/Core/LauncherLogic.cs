using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>App Launcher rules. Only items the user configured can be launched; there is no way to pass an arbitrary path or command line from outside.</summary>
public static class LauncherLogic
{
    public const int MaxItems = 12;
    private static readonly string[] AllowedExtensions = { ".exe", ".lnk", ".bat", ".cmd", ".url", ".msc" };

    public static string CleanName(string? n)
    {
        var s = new string((n ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return s.Length > 40 ? s[..40].TrimEnd() : s;
    }

    /// <summary>null = valid; otherwise a short reason. <paramref name="exists"/> lets tests avoid the real file system.</summary>
    public static string? Validate(LauncherItem item, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        if (CleanName(item.Name).Length == 0) return "Give the app a name.";
        string path = (item.Path ?? "").Trim().Trim('"');
        if (path.Length == 0) return "Choose the app file.";
        if (path.Any(char.IsControl)) return "The path contains invalid characters.";
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext)) return "Only .exe, .lnk, .bat, .cmd, .url and .msc files can be launched.";
        if (!exists(path)) return "That file does not exist.";
        string args = item.Arguments ?? "";
        if (args.Length > 500 || args.Any(c => c is '\r' or '\n' or '\0')) return "Arguments are too long or contain line breaks.";
        return null;
    }

    /// <summary>Adds (or replaces the item with the same name). Returns an error text or null.</summary>
    public static string? Add(IList<LauncherItem> list, LauncherItem item, Func<string, bool>? exists = null)
    {
        var err = Validate(item, exists);
        if (err != null) return err;
        var clean = new LauncherItem { Name = CleanName(item.Name), Path = item.Path.Trim().Trim('"'), Arguments = (item.Arguments ?? "").Trim() };
        int i = list.ToList().FindIndex(x => x.Name.Equals(clean.Name, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) { list[i] = clean; return null; }
        if (list.Count >= MaxItems) return $"At most {MaxItems} apps.";
        list.Add(clean);
        return null;
    }

    public static bool Remove(IList<LauncherItem> list, string name)
    {
        int i = list.ToList().FindIndex(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (i < 0) return false;
        list.RemoveAt(i);
        return true;
    }

    public static LauncherItem? Find(IEnumerable<LauncherItem> list, string name) =>
        list.FirstOrDefault(x => x.Name.Equals((name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Wrap-around selection used by the island card (dir = +1 / -1).</summary>
    public static int Cycle(int current, int count, int dir) => count <= 0 ? 0 : ((current + dir) % count + count) % count;

    public static ProcessStartInfo StartInfo(LauncherItem item) => new(item.Path.Trim().Trim('"'))
    {
        Arguments = item.Arguments ?? "",
        UseShellExecute = true,
        WorkingDirectory = Path.GetDirectoryName(item.Path.Trim().Trim('"')) ?? ""
    };
}
