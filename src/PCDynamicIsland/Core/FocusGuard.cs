using System;
using System.Collections.Generic;

namespace PCDynamicIsland.Core;

/// <summary>During a focus session, switching to a chat / social / game app gets one gentle nudge (per app, at most every
/// <see cref="Cooldown"/>). Decides on the process name only; nothing about the window's content is read. Pure logic.</summary>
public static class FocusGuard
{
    public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(5);

    private static readonly HashSet<string> Distracting = new(StringComparer.OrdinalIgnoreCase)
    {
        "discord", "whatsapp", "telegram", "instagram", "messenger", "tiktok", "facebook", "twitter", "x", "snapchat",
        "steam", "steamwebhelper", "epicgameslauncher", "riotclientux", "valorant-win64-shipping", "eadesktop", "ubisoftconnect",
        "xboxpcapp", "netflix", "iptvsmarterspro", "primevideo", "disneyplus"
    };

    public static bool IsDistracting(string process) => Distracting.Contains(AppThemes.Normalize(process));

    /// <summary>True when a nudge should be shown now (and records it).</summary>
    public static bool ShouldNudge(string process, bool focusRunning, DateTime nowUtc, Dictionary<string, DateTime> last)
    {
        if (!focusRunning || !IsDistracting(process)) return false;
        string k = AppThemes.Normalize(process);
        if (last.TryGetValue(k, out var t) && nowUtc - t < Cooldown) return false;
        last[k] = nowUtc;
        return true;
    }
}
