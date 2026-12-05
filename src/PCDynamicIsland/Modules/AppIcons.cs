using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PCDynamicIsland.Core;
using Windows.ApplicationModel;

namespace PCDynamicIsland.Modules;

/// <summary>
/// The real icon of the app a notification comes from (WhatsApp, Discord, Teams...), as Windows has it registered, fetched once per app
/// and kept in memory. Apps that give no icon fall back to the island's own glyph.
/// </summary>
public static class AppIcons
{
    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? Get(string appId) => appId.Length > 0 && Cache.TryGetValue(appId, out var i) ? i : null;

    /// <summary>Loads the app's logo (a 64 px picture) the first time it notifies; two seconds at most.</summary>
    public static async Task EnsureAsync(string appId, AppInfo? info)
    {
        if (appId.Length == 0 || info == null || Cache.ContainsKey(appId)) return;
        try { await Load(appId, info); }
        finally { Logger.Info($"App icon for {appId}: {(Get(appId) != null ? "found" : "none")}"); }
    }

    private static async Task Load(string appId, AppInfo info)
    {
        Cache[appId] = null;                       // one try per app
        string name = "";
        try { name = info.DisplayInfo.DisplayName ?? ""; } catch { }
        try
        {
            var logo = info.DisplayInfo.GetLogo(new Windows.Foundation.Size(64, 64));
            if (logo == null) { Cache[appId] = FromProgram(appId, name); return; }
            using var ras = await logo.OpenReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            using var src = ras.AsStreamForRead();
            var ms = new MemoryStream();
            await src.CopyToAsync(ms);
            if (ms.Length == 0) return;
            ms.Position = 0;
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.DecodePixelWidth = 64;
            bi.StreamSource = ms;
            bi.EndInit();
            bi.Freeze();
            Cache[appId] = bi;
        }
        catch (Exception)
        {
            // ordinary programs (Discord, Telegram, Steam...) have no packaged logo: take the icon of the running program's own .exe
            Cache[appId] = FromProgram(appId, name);
        }
    }

    /// <summary>The icon inside the .exe of the running program that sent the notification, found by its name ("Discord"), or null.</summary>
    private static ImageSource? FromProgram(string appId, string displayName)
    {
        var names = new System.Collections.Generic.List<string>();
        void Add(string n) { n = n.Trim(); if (n.Length > 1 && !names.Contains(n, StringComparer.OrdinalIgnoreCase)) names.Add(n); }
        Add(displayName); Add(displayName.Replace(" ", ""));
        // "C:\...\powershell.exe" -> powershell; "com.squirrel.Discord.Discord" -> Discord
        string id = appId.Split('!')[0];
        if (id.Contains('\\')) Add(Path.GetFileNameWithoutExtension(id));
        else Add(id[(id.LastIndexOf('.') + 1)..]);
        foreach (var n in names)
        {
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(n))
            {
                try
                {
                    string? exe = p.MainModule?.FileName;
                    if (exe == null) continue;
                    using var ico = System.Drawing.Icon.ExtractAssociatedIcon(exe);
                    if (ico == null) continue;
                    var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(ico.Handle, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }
                catch { }
                finally { p.Dispose(); }
            }
        }
        return null;
    }
}
