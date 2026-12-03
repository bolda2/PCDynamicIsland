using System;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.ApplicationModel;

namespace PCDynamicIsland.Core;

/// <summary>
/// Per-user "start with Windows". Unpackaged (zip / installer): HKCU\...\Run. Packaged (MSIX): HKCU writes are virtualised, so the
/// manifest's StartupTask ("PCDynamicIslandStartup") is used instead (the user can still override it in Task Manager > Startup).
/// </summary>
public static class StartupManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "PCDynamicIsland";
    public const string TaskId = "PCDynamicIslandStartup";

    public static bool IsEnabled()
    {
        if (NativeMethods.IsPackaged()) return false;   // async state; the checkbox is driven by settings
        try { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(ValueName) is string; }
        catch { return false; }
    }

    public static void Set(bool enabled)
    {
        if (NativeMethods.IsPackaged()) { _ = Task.Run(() => SetPackagedAsync(enabled)); return; }
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe)) k.SetValue(ValueName, $"\"{exe}\"");
            }
            else k.DeleteValue(ValueName, false);
        }
        catch (Exception ex) { Logger.Error("Startup registration failed", ex); }
    }

    private static async Task SetPackagedAsync(bool enabled)
    {
        try
        {
            var task = await StartupTask.GetAsync(TaskId);
            if (enabled)
            {
                if (task.State == StartupTaskState.Disabled) await task.RequestEnableAsync();
                else if (task.State == StartupTaskState.DisabledByUser) Logger.Info("Startup task was disabled by the user in Task Manager; not re-enabling.");
            }
            else task.Disable();
        }
        catch (Exception ex) { Logger.Error("Packaged startup task failed", ex); }
    }
}
