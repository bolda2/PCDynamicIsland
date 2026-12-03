using System;
using System.Collections.Generic;
using System.IO;

namespace PCDynamicIsland.Core;

/// <summary>The island's dress for one app: accent colour (ARGB, 0 = take it from the app's icon) and resting-pill style.</summary>
public sealed record AppTheme(string Name, uint Argb, CompactStyle Style);

/// <summary>
/// App-aware look: every app in front gets its own colour and pill style. Well-known apps use their brand colour; any other app gets
/// a colour from its own icon (Argb = 0 here) and a style picked from its name, so the same app always looks the same. Pure logic.
/// </summary>
public static class AppThemes
{
    private static readonly Dictionary<string, AppTheme> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["spotify"] = new("Spotify", 0xFF1DB954, CompactStyle.Aurora),
        ["discord"] = new("Discord", 0xFF5865F2, CompactStyle.Neon),
        ["code"] = new("VS Code", 0xFF007ACC, CompactStyle.Minimal),
        ["devenv"] = new("Visual Studio", 0xFF8661C5, CompactStyle.Minimal),
        ["chrome"] = new("Chrome", 0xFF4285F4, CompactStyle.Glass),
        ["brave"] = new("Brave", 0xFFFB542B, CompactStyle.Glass),
        ["msedge"] = new("Edge", 0xFF2C9BE8, CompactStyle.Glass),
        ["opera"] = new("Opera", 0xFFFF1B2D, CompactStyle.Glass),
        ["firefox"] = new("Firefox", 0xFFFF7139, CompactStyle.Glass),
        ["vlc"] = new("VLC", 0xFFFF8800, CompactStyle.Aurora),
        ["steam"] = new("Steam", 0xFF66C0F4, CompactStyle.Neon),
        ["steamwebhelper"] = new("Steam", 0xFF66C0F4, CompactStyle.Neon),
        ["valorant-win64-shipping"] = new("VALORANT", 0xFFFF4655, CompactStyle.Neon),
        ["riotclientux"] = new("Riot Client", 0xFFEB0029, CompactStyle.Neon),
        ["epicgameslauncher"] = new("Epic Games", 0xFFE6E6E6, CompactStyle.Neon),
        ["eadesktop"] = new("EA", 0xFFFF4747, CompactStyle.Neon),
        ["ubisoftconnect"] = new("Ubisoft Connect", 0xFF0070FF, CompactStyle.Neon),
        ["xboxpcapp"] = new("Xbox", 0xFF107C10, CompactStyle.Neon),
        ["whatsapp"] = new("WhatsApp", 0xFF25D366, CompactStyle.Capsules),
        ["telegram"] = new("Telegram", 0xFF2AABEE, CompactStyle.Capsules),
        ["ms-teams"] = new("Teams", 0xFF6264A7, CompactStyle.Capsules),
        ["slack"] = new("Slack", 0xFFE01E5A, CompactStyle.Capsules),
        ["zoom"] = new("Zoom", 0xFF2D8CFF, CompactStyle.Capsules),
        ["outlook"] = new("Outlook", 0xFF0F6CBD, CompactStyle.Classic),
        ["olk"] = new("Outlook", 0xFF0F6CBD, CompactStyle.Classic),
        ["winword"] = new("Word", 0xFF2B7CD3, CompactStyle.Classic),
        ["excel"] = new("Excel", 0xFF21A366, CompactStyle.Classic),
        ["powerpnt"] = new("PowerPoint", 0xFFD35230, CompactStyle.Classic),
        ["photoshop"] = new("Photoshop", 0xFF31A8FF, CompactStyle.Glass),
        ["adobe premiere pro"] = new("Premiere Pro", 0xFF9999FF, CompactStyle.Glass),
        ["figma"] = new("Figma", 0xFFA259FF, CompactStyle.Glass),
        ["claude"] = new("Claude", 0xFFD97757, CompactStyle.Aurora),
        ["chatgpt"] = new("ChatGPT", 0xFF10A37F, CompactStyle.Aurora),
        ["windowsterminal"] = new("Terminal", 0xFF6E7681, CompactStyle.Minimal),
        ["postman"] = new("Postman", 0xFFFF6C37, CompactStyle.Minimal),
        ["obs64"] = new("OBS", 0xFF9146FF, CompactStyle.Neon),
        ["handbrake"] = new("HandBrake", 0xFFF2A900, CompactStyle.Classic),
        ["explorer"] = new("File Explorer", 0xFFFFC83D, CompactStyle.Classic),
        ["iptvsmarterspro"] = new("IPTV", 0xFF8E2DE2, CompactStyle.Aurora),
    };

    /// <summary>Apps that never change the look: the island itself, the desktop / taskbar shell, lock screen and system dialogs.</summary>
    private static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        "pcdynamicisland", "shellexperiencehost", "startmenuexperiencehost", "searchhost", "searchapp", "lockapp", "textinputhost",
        "applicationframehost", "systemsettingsbroker", "dwm", "idle", "consent", "ctfmon", "taskmgr"
    };

    /// <summary>Process name without path or ".exe", lower case ("C:\...\Spotify.exe" -> "spotify").</summary>
    public static string Normalize(string processNameOrPath)
    {
        string n = Path.GetFileName(processNameOrPath.Trim());
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
        return n.ToLowerInvariant();
    }

    public static bool IsIgnored(string process) => process.Length == 0 || Ignored.Contains(Normalize(process));

    /// <summary>The theme for an app; unknown apps get Argb 0 (= colour from the icon) and a stable style from their name.</summary>
    public static AppTheme For(string process)
    {
        string n = Normalize(process);
        if (Known.TryGetValue(n, out var t)) return t;
        uint h = 2166136261;
        foreach (char c in n) { h ^= c; h *= 16777619; }
        var styles = new[] { CompactStyle.Glass, CompactStyle.Aurora, CompactStyle.Capsules, CompactStyle.Neon, CompactStyle.Minimal };
        return new AppTheme(n, 0, styles[h % (uint)styles.Length]);
    }

    /// <summary>An icon colour that reads on the black pill: too dark or too grey becomes the default accent.</summary>
    public static uint Usable(uint argb, uint fallback)
    {
        int r = (int)(argb >> 16 & 0xFF), g = (int)(argb >> 8 & 0xFF), b = (int)(argb & 0xFF);
        int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        return max < 60 || max - min < 28 ? fallback : 0xFF000000 | (argb & 0xFFFFFF);
    }
}
