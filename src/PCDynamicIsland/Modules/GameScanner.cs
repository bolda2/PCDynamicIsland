using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>Finds the installed games: Steam, Epic, Riot, and the other publishers' games Windows lists. Only reads.</summary>
public static class GameScanner
{
    public static List<InstalledGame> Scan()
    {
        var games = new List<InstalledGame>();
        Safe("Steam", () => Steam(games));
        Safe("Epic", () => Epic(games));
        Safe("Riot", () => Riot(games));
        Safe("Windows list", () => Others(games));
        return games;
    }

    private static void Safe(string what, Action a)
    {
        try { a(); }
        catch (Exception ex) { Logger.Info($"Game scan ({what}): {ex.GetType().Name}"); }
    }

    private static void Steam(List<InstalledGame> games)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        if (key?.GetValue("SteamPath") is not string root || !Directory.Exists(root)) return;
        root = Path.GetFullPath(root);
        var libraries = new List<string> { root };
        string vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf)) libraries.AddRange(GameLibrary.SteamLibraries(File.ReadAllText(vdf)));
        foreach (var lib in libraries.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var file in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                if (GameLibrary.SteamManifest(File.ReadAllText(file)) is not { } g) continue;
                string folder = Path.Combine(apps, "common", g.Dir);
                if (Directory.Exists(folder)) games.Add(new InstalledGame(g.Name, "Steam", "steam://rungameid/" + g.Id, "", folder, "", SteamArt(root, g.Id)));
            }
        }
    }

    /// <summary>The tall cover Steam keeps for its own library (the layout of that cache has changed over the years).</summary>
    private static string SteamArt(string root, string id)
    {
        string cache = Path.Combine(root, "appcache", "librarycache");
        string old = Path.Combine(cache, id + "_library_600x900.jpg");
        if (File.Exists(old)) return old;
        string dir = Path.Combine(cache, id);
        if (!Directory.Exists(dir)) return "";
        var files = Directory.EnumerateFiles(dir, "*.jpg", SearchOption.AllDirectories).ToList();
        foreach (var name in new[] { "library_600x900.jpg", "library_capsule.jpg", "library_600x900_2x.jpg", "header.jpg", "library_header.jpg" })
            if (files.FirstOrDefault(f => Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase)) is { } hit) return hit;
        return "";
    }

    private static void Epic(List<InstalledGame> games)
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(dir)) return;
        foreach (var file in Directory.EnumerateFiles(dir, "*.item"))
            if (GameLibrary.EpicManifest(File.ReadAllText(file)) is { } g && Directory.Exists(g.Folder)) games.Add(g);
    }

    private static void Riot(List<InstalledGame> games)
    {
        string riot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Riot Games");
        string installs = Path.Combine(riot, "RiotClientInstalls.json"), meta = Path.Combine(riot, "Metadata");
        if (!File.Exists(installs) || !Directory.Exists(meta)) return;
        using var doc = JsonDocument.Parse(File.ReadAllText(installs));
        if (!doc.RootElement.TryGetProperty("rc_default", out var rc) || rc.GetString() is not { Length: > 0 } client) return;
        client = Path.GetFullPath(client);
        if (!File.Exists(client)) return;
        foreach (var dir in Directory.EnumerateDirectories(meta))
        {
            var parts = Path.GetFileName(dir).Split('.');
            if (parts.Length != 2 || GameLibrary.RiotName(parts[0]) is not { Length: > 0 } name || parts[1] != "live") continue;
            string yaml = Path.Combine(dir, Path.GetFileName(dir) + ".product_settings.yaml");
            if (!File.Exists(yaml)) continue;
            string folder = GameLibrary.RiotFolder(File.ReadAllText(yaml));
            if (folder.Length == 0 || !Directory.Exists(folder)) continue;
            string icon = Directory.EnumerateFiles(dir, "*.ico").FirstOrDefault() ?? client;
            games.Add(new InstalledGame(name, "Riot", client, $"--launch-product={parts[0]} --launch-patchline={parts[1]}", folder, icon, ""));
        }
    }

    private static readonly string[] Publishers = { "Electronic Arts", "Ubisoft", "Rockstar Games", "Blizzard Entertainment", "Activision", "Mojang", "KONAMI", "2K", "Square Enix", "CAPCOM", "Bethesda" };
    private static readonly string[] NotGames = { "launcher", "ea app", "ea desktop", "origin", "ubisoft connect", "uplay", "social club", "battle.net", "anticheat", "anti-cheat", "redistributable", "runtime", "support", "sdk", "service", "updater" };

    private static void Others(List<InstalledGame> games)
    {
        var roots = new (RegistryKey Hive, string Path)[]
        {
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
        };
        foreach (var (hive, path) in roots)
        {
            using var list = hive.OpenSubKey(path);
            if (list == null) continue;
            foreach (var id in list.GetSubKeyNames())
            {
                using var app = list.OpenSubKey(id);
                if (app?.GetValue("DisplayName") is not string name || app.GetValue("Publisher") is not string publisher) continue;
                if (!Publishers.Any(p => publisher.Contains(p, StringComparison.OrdinalIgnoreCase))) continue;
                if (NotGames.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase))) continue;
                string icon = (app.GetValue("DisplayIcon") as string ?? "").Split(',')[0].Trim().Trim('"');
                string folder = (app.GetValue("InstallLocation") as string ?? "").Trim().Trim('"');
                if (folder.Length == 0 && icon.Length > 0) folder = Path.GetDirectoryName(icon) ?? "";
                if (folder.Length == 0 || !Directory.Exists(folder)) continue;
                folder = Path.GetFullPath(folder).TrimEnd('\\');
                if (games.Any(g => string.Equals(g.Folder.TrimEnd('\\'), folder, StringComparison.OrdinalIgnoreCase))) continue;
                string exe = icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(icon) && !Path.GetFileName(icon).Contains("unins", StringComparison.OrdinalIgnoreCase)
                    && !Path.GetFileName(icon).Contains("setup", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(icon).Contains("cleanup", StringComparison.OrdinalIgnoreCase)
                    ? icon : Biggest(folder);
                if (exe.Length > 0) games.Add(new InstalledGame(name.Replace("™", "").Replace("®", "").Trim(), publisher.Split(' ')[0] == "Electronic" ? "EA" : publisher.Split(' ')[0], exe, "", folder, exe, ""));
            }
        }
    }

    private static string Biggest(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFiles("*.exe").Where(f => !f.Name.Contains("unins", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.Length).FirstOrDefault()?.FullName ?? "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    // ------------------------------------------------------------------ icons
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr bind, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);

    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);

    /// <summary>The large icon of a program or .ico file, or null.</summary>
    public static ImageSource? Icon(string path, int size = 256)
    {
        if (path.Length == 0 || !File.Exists(path)) return null;
        IntPtr bitmap = IntPtr.Zero;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var item);
            try { if (item.GetImage(new SIZE { cx = size, cy = size }, 0x4 /* icon only */, out bitmap) != 0) return null; }
            finally { Marshal.ReleaseComObject(item); }
            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (Exception ex) { Logger.Info("Game icon: " + ex.GetType().Name); return null; }
        finally { if (bitmap != IntPtr.Zero) DeleteObject(bitmap); }
    }

    /// <summary>A cover picture file, decoded small.</summary>
    public static ImageSource? Cover(string path, int width = 320)
    {
        try
        {
            if (path.Length == 0 || !File.Exists(path)) return null;
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.DecodePixelWidth = width;
            img.UriSource = new Uri(path);
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch (Exception ex) { Logger.Info("Game cover: " + ex.GetType().Name); return null; }
    }
}
