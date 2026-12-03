namespace PCDynamicIsland.Core;

/// <summary>Pure decision rule behind gaming mode (separated from the Win32 calls so it can be tested).</summary>
internal static class FullscreenLogic
{
    public static bool CoversMonitor(NativeMethods.RECT window, NativeMethods.RECT monitor) =>
        window.Left <= monitor.Left && window.Top <= monitor.Top && window.Right >= monitor.Right && window.Bottom >= monitor.Bottom;

    /// <summary>A window with a title bar (even maximized, e.g. taskbar auto-hide) is a normal window, not a fullscreen game/video.</summary>
    public static bool IsFullscreenWindow(NativeMethods.RECT window, NativeMethods.RECT monitor, long windowStyle) =>
        (windowStyle & NativeMethods.WS_CAPTION) != NativeMethods.WS_CAPTION && CoversMonitor(window, monitor);

    /// <summary>SHQueryUserNotificationState values that mean "a fullscreen/presentation app is active".</summary>
    public static bool IsBusyNotificationState(int state) => state == 2 || state == 3 || state == 4;

    /// <summary>States that reliably mean fullscreen on their own: exclusive D3D fullscreen (3) and presentation mode (4).</summary>
    public static bool IsExclusiveNotificationState(int state) => state == 3 || state == 4;
}
