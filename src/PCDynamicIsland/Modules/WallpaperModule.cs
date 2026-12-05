using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>The island's colour taken from the desktop wallpaper (null = no wallpaper colour: the chosen theme is used).</summary>
public sealed record WallpaperAccentChanged(Color? Accent);

/// <summary>
/// Colours from your wallpaper: the picture on your desktop is read once (shrunk to a small thumbnail), a soft, readable accent is picked
/// from it the same way album art is, and the island takes it. A new wallpaper (or the next picture of a slideshow) gives a new colour by
/// itself. A plain colour background is used as it is. Nothing leaves the PC.
/// </summary>
public sealed class WallpaperModule : IIslandModule
{
    public string Name => "Colours from the wallpaper";
    private IslandContext _ctx = null!;
    private Timer? _timer;
    private string _key = "";
    private int _busy;

    public Color? Accent { get; private set; }

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        SystemEvents.UserPreferenceChanged += OnPreference;
        ctx.Settings.Changed += () => Refresh(force: false);
        // slideshows and Spotlight change the picture without telling anyone: look again every few minutes (one file date)
        _timer = new Timer(_ => Refresh(force: false), null, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(4));
    }

    private void OnPreference(object? s, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.Desktop or UserPreferenceCategory.General or UserPreferenceCategory.Color) Refresh(force: false);
    }

    private void Refresh(bool force)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                if (!_ctx.Settings.WallpaperColors) { Set(null, "off"); return; }
                var (file, solid) = Current();
                string key = file != null && File.Exists(file) ? file + "|" + File.GetLastWriteTimeUtc(file).Ticks + "|" + new FileInfo(file).Length
                    : solid is { } sc ? "solid|" + sc : "none";
                if (!force && key == _key) return;
                Color? accent = file != null && File.Exists(file) ? FromImage(file, key) : solid is { } c ? Soften(c) : null;
                Set(accent, key);
            }
            catch (Exception ex) { Logger.Error("Wallpaper colour failed", ex); }
            finally { Interlocked.Exchange(ref _busy, 0); }
        });
    }

    private void Set(Color? accent, string key)
    {
        _key = key;
        if (accent == Accent) return;
        Accent = accent;
        Logger.Info(accent is { } a ? $"Wallpaper colour: #{a.R:X2}{a.G:X2}{a.B:X2}" : "Wallpaper colour: off");
        _ctx.Bus.Publish(new WallpaperAccentChanged(accent));
    }

    /// <summary>The wallpaper picture Windows is showing (its own resized copy first, then the file it came from), or a plain colour.</summary>
    private static (string? File, Color? Solid) Current()
    {
        string themes = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Themes");
        string transcoded = Path.Combine(themes, "TranscodedWallpaper");
        var sb = new StringBuilder(520);
        string? source = SystemParametersInfo(0x0073 /*SPI_GETDESKWALLPAPER*/, sb.Capacity, sb, 0) ? sb.ToString() : null;
        if (!string.IsNullOrWhiteSpace(source) && File.Exists(source)) return (source, null);
        if (File.Exists(transcoded)) return (transcoded, null);
        // no picture: the plain background colour ("R G B")
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors");
            if (k?.GetValue("Background") is string rgb)
            {
                var p = rgb.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 3 && byte.TryParse(p[0], out var r) && byte.TryParse(p[1], out var g) && byte.TryParse(p[2], out var b)) return (null, Color.FromRgb(r, g, b));
            }
        }
        catch { }
        return (null, null);
    }

    private static Color? FromImage(string file, string key)
    {
        try
        {
            var bi = new BitmapImage();
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.DecodePixelWidth = 160;                 // a thumbnail is plenty for a colour, and costs next to nothing
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.StreamSource = fs;
                bi.EndInit();
            }
            bi.Freeze();
            return ColorExtractor.Extract(bi, "wall:" + key);
        }
        catch (Exception ex) { Logger.Info("Wallpaper picture unreadable: " + ex.GetType().Name); return null; }
    }

    /// <summary>A plain background colour made readable on the black island (too dark or too grey ones fall back to the theme).</summary>
    private static Color? Soften(Color c)
    {
        double max = Math.Max(c.R, Math.Max(c.G, c.B)) / 255.0, min = Math.Min(c.R, Math.Min(c.G, c.B)) / 255.0;
        if (max - min < 0.12) return null;                  // grey / black / white: nothing to take
        double k = 0.85 / Math.Max(0.01, max);
        return Color.FromRgb((byte)Math.Min(255, c.R * k), (byte)Math.Min(255, c.G * k), (byte)Math.Min(255, c.B * k));
    }

    public void Dispose() { SystemEvents.UserPreferenceChanged -= OnPreference; _timer?.Dispose(); }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(int action, int param, StringBuilder buffer, int winIni);
}
