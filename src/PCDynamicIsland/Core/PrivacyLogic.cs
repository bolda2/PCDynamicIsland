using System;

namespace PCDynamicIsland.Core;

/// <summary>
/// Pure helpers for the microphone / camera "in use" indicator. Windows records per-app usage under
/// HKCU\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\{microphone|webcam}\...:
/// an app that is using the device right now has LastUsedTimeStart != 0 and LastUsedTimeStop == 0.
/// </summary>
public static class PrivacyLogic
{
    public static bool IsInUse(long lastUsedStart, long lastUsedStop) => lastUsedStart > 0 && lastUsedStop == 0;

    /// <summary>Friendly app name from a ConsentStore sub-key: "C:#Program Files#Zoom#bin#Zoom.exe" -> "Zoom";
    /// "Microsoft.WindowsCamera_8wekyb3d8bbwe" -> "Microsoft.WindowsCamera".</summary>
    public static string AppName(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return "An app";
        var s = key.Replace('#', '\\');
        int i = s.LastIndexOf('\\');
        if (i >= 0)
        {
            var file = s.Substring(i + 1);
            return file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file.Substring(0, file.Length - 4) : file;
        }
        int u = s.IndexOf('_');
        return u > 0 ? s.Substring(0, u) : s;
    }
}
