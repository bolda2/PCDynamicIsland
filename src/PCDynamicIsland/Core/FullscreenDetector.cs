using System;
using System.Text;
using System.Windows.Threading;

namespace PCDynamicIsland.Core;

/// <summary>
/// Detects exclusive/borderless fullscreen apps. Event-driven (WinEvent hook on foreground/minimize changes)
/// plus a slow 3 s safety timer. Must be created on the UI thread (hook needs its message loop).
/// </summary>
public sealed class FullscreenDetector : IDisposable
{
    private readonly NativeMethods.WinEventProc _proc;   // kept alive so the GC can't collect the delegate
    private readonly IntPtr _hookFg, _hookMin, _hookMinEnd;
    private readonly DispatcherTimer _safety;
    private readonly int _ownPid = Environment.ProcessId;
    public bool IsFullscreen { get; private set; }
    public event Action<bool>? Changed;

    public FullscreenDetector()
    {
        _proc = (_, _, _, _, _, _, _) => Evaluate();
        _hookFg = NativeMethods.SetWinEventHook(NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _proc, 0, 0, NativeMethods.WINEVENT_OUTOFCONTEXT);
        _hookMin = NativeMethods.SetWinEventHook(NativeMethods.EVENT_SYSTEM_MINIMIZESTART, NativeMethods.EVENT_SYSTEM_MINIMIZESTART,
            IntPtr.Zero, _proc, 0, 0, NativeMethods.WINEVENT_OUTOFCONTEXT);
        _hookMinEnd = NativeMethods.SetWinEventHook(NativeMethods.EVENT_SYSTEM_MINIMIZEEND, NativeMethods.EVENT_SYSTEM_MINIMIZEEND,
            IntPtr.Zero, _proc, 0, 0, NativeMethods.WINEVENT_OUTOFCONTEXT);
        _safety = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _safety.Tick += (_, _) => Evaluate();
        _safety.Start();
        Evaluate();
    }

    public void Evaluate()
    {
        bool now;
        try { now = Check(); } catch (Exception ex) { Logger.Error("Fullscreen check failed", ex); now = false; }
        if (now == IsFullscreen) return;
        IsFullscreen = now;
        Logger.Info($"Fullscreen state: {now}");
        Changed?.Invoke(now);
    }

    private bool Check()
    {
        // 2 = QUNS_BUSY (fullscreen non-D3D), 3 = QUNS_RUNNING_D3D_FULL_SCREEN, 4 = QUNS_PRESENTATION_MODE
        // 3 = exclusive D3D fullscreen, 4 = presentation mode: trusted as is. 2 (QUNS_BUSY) is also reported while a maximized
        // normal window is in front (seen with Chromium/Electron apps and with fullscreen video on another monitor), so it only
        // counts when the foreground window really covers its monitor - checked below.
        if (NativeMethods.SHQueryUserNotificationState(out int state) == 0 && FullscreenLogic.IsExclusiveNotificationState(state))
            return true;

        // Borderless-windowed games: foreground window covers its whole monitor.
        var hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero || hwnd == NativeMethods.GetShellWindow()) return false;
        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == _ownPid) return false;
        var sb = new StringBuilder(64);
        NativeMethods.GetClassName(hwnd, sb, sb.Capacity);
        var cls = sb.ToString();
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        if (!NativeMethods.GetWindowRect(hwnd, out var r)) return false;
        var mon = NativeMethods.MonitorFromWindow(hwnd, 2);
        var mi = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(mon, ref mi)) return false;
        // titled (even maximized) windows are never "fullscreen" - see FullscreenLogic
        return FullscreenLogic.IsFullscreenWindow(r, mi.rcMonitor, NativeMethods.GetStyle(hwnd));
    }

    /// <summary>The window in front fills its whole screen without a title bar (a borderless or fullscreen game).</summary>
    public static bool FrontFillsScreen()
    {
        try
        {
            var hwnd = NativeMethods.GetForegroundWindow();
            if (hwnd == IntPtr.Zero || hwnd == NativeMethods.GetShellWindow()) return false;
            if (!NativeMethods.GetWindowRect(hwnd, out var r)) return false;
            var mi = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
            if (!NativeMethods.GetMonitorInfo(NativeMethods.MonitorFromWindow(hwnd, 2), ref mi)) return false;
            return FullscreenLogic.IsFullscreenWindow(r, mi.rcMonitor, NativeMethods.GetStyle(hwnd));
        }
        catch { return false; }
    }

    /// <summary>A Direct3D game runs in exclusive fullscreen right now (nothing can be drawn over it).</summary>
    public static bool ExclusiveNow() => NativeMethods.SHQueryUserNotificationState(out int s) == 0 && s == 3;

    public void Dispose()
    {
        _safety.Stop();
        foreach (var h in new[] { _hookFg, _hookMin, _hookMinEnd })
            if (h != IntPtr.Zero) NativeMethods.UnhookWinEvent(h);
    }
}
