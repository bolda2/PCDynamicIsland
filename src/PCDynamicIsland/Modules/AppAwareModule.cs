using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>The app in front changed: its theme and the resolved accent colour (brand colour, else from the app's icon).</summary>
public sealed record AppThemeChanged(AppTheme Theme, uint Argb);

/// <summary>
/// App-aware look. Listens for foreground-window changes (one WinEvent hook, no polling), waits until the user settles on a window
/// (alt-tab through five apps = one change), and publishes the theme of that app. Icon colours are computed once per executable.
/// </summary>
public sealed class AppAwareModule : IIslandModule
{
    public string Name => "App-aware look";
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003, WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    private IslandContext _ctx = null!;
    private IntPtr _hook;
    private NativeMethods.WinEventProc? _proc;     // kept alive: the hook calls it from native code
    private DispatcherTimer? _settle;
    private string _current = "";
    private static readonly ConcurrentDictionary<string, uint> IconColours = new(StringComparer.OrdinalIgnoreCase);

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        ctx.Dispatcher.Invoke(() =>
        {
            _settle = new DispatcherTimer(DispatcherPriority.Background, ctx.Dispatcher) { Interval = TimeSpan.FromMilliseconds(450) };
            _settle.Tick += (_, _) => { _settle!.Stop(); Check(); };
            _proc = (_, _, _, _, _, _, _) => { if (_ctx.Settings.AppAwareLook) { _settle!.Stop(); _settle.Start(); } };
            _hook = NativeMethods.SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            if (_hook == IntPtr.Zero) Logger.Info("App-aware look: foreground hook unavailable");
            Check();
        });
    }

    private void Check()
    {
        if (!_ctx.Settings.AppAwareLook) return;
        try
        {
            var hwnd = NativeMethods.GetForegroundWindow();
            if (hwnd == IntPtr.Zero || hwnd == NativeMethods.GetShellWindow()) return;
            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == Environment.ProcessId) return;
            using var p = Process.GetProcessById((int)pid);
            string name = p.ProcessName;
            if (AppThemes.IsIgnored(name) || string.Equals(name, _current, StringComparison.OrdinalIgnoreCase)) return;
            _current = name;
            var theme = AppThemes.For(name);
            uint argb = theme.Argb != 0 ? theme.Argb : IconColour(p, name);
            _ctx.Bus.Publish(new AppThemeChanged(theme, argb));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        catch (Exception ex) { Logger.Error("App-aware look failed", ex); }
    }

    /// <summary>Accent from the app's icon (0 = none usable: the island keeps its normal accent).</summary>
    private static uint IconColour(Process p, string name)
    {
        string path = "";
        try { path = p.MainModule?.FileName ?? ""; } catch { /* elevated / protected process */ }
        if (path.Length == 0) return 0;
        return IconColours.GetOrAdd(path, _ =>
        {
            try
            {
                using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (icon == null) return 0;
                var src = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                var c = ColorExtractor.Extract(src, "icon:" + path);
                return AppThemes.Usable(0xFF000000u | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B, 0);
            }
            catch (Exception ex) { Logger.Info($"Icon colour for {name} unavailable: {ex.GetType().Name}"); return 0; }
        });
    }

    public void Dispose()
    {
        try
        {
            _ctx?.Dispatcher.Invoke(() =>
            {
                _settle?.Stop();
                if (_hook != IntPtr.Zero) { NativeMethods.UnhookWinEvent(_hook); _hook = IntPtr.Zero; }
            });
        }
        catch { }
    }
}
