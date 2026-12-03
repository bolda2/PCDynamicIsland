using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace PCDynamicIsland.Core;

/// <summary>
/// Settings profiles: a profile is a (partial) JSON snapshot of <see cref="AppSettings"/>. Applying a profile overwrites only the
/// keys it contains, and never touches machine/identity settings (window position, autostart, secrets, launcher list, update repository...).
/// Built-in presets never switch on anything that contacts the network or reads private data (weather, clipboard, toast listener, updates, bridge).
/// </summary>
public static class ProfileLogic
{
    /// <summary>Settings a profile never reads or writes.</summary>
    public static readonly HashSet<string> Excluded = new(StringComparer.Ordinal)
    {
        nameof(AppSettings.ActiveProfile), nameof(AppSettings.AnimationFrameRate), nameof(AppSettings.AutoProfileSwitch), nameof(AppSettings.StartWithWindows), nameof(AppSettings.ShowTrayIcon), nameof(AppSettings.MonitorIndex),
        nameof(AppSettings.OffsetX), nameof(AppSettings.OffsetY), nameof(AppSettings.VlcPasswordProtected), nameof(AppSettings.VlcPassword),
        nameof(AppSettings.VlcPort), nameof(AppSettings.FavoriteColors), nameof(AppSettings.LauncherItems), nameof(AppSettings.UpdateRepo),
        nameof(AppSettings.BraveTokenProtected), nameof(AppSettings.BraveBridgePort), nameof(AppSettings.BraveBridgeEnabled),
        nameof(AppSettings.QuietSize), nameof(AppSettings.MorningShownDay), nameof(AppSettings.DiscordEnabled), nameof(AppSettings.DiscordClientId), nameof(AppSettings.DiscordTokenExpiryUtc),
        nameof(AppSettings.WeatherLocation), nameof(AppSettings.WeatherWidget), nameof(AppSettings.ClipboardPreview),
        nameof(AppSettings.WindowsNotifications), nameof(AppSettings.UpdateCheckOnStart), nameof(AppSettings.UpdateLastCheckUtc), nameof(AppSettings.UpdateCheckIntervalHours), nameof(AppSettings.UpdateIncludePrereleases)
    };

    private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

    private static IEnumerable<PropertyInfo> Props() =>
        typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && p.GetCustomAttribute<JsonIgnoreAttribute>() == null && !Excluded.Contains(p.Name)
                && !p.Name.EndsWith("Protected", StringComparison.Ordinal));   // every encrypted secret (tokens, links, passwords), present or future

    /// <summary>Full snapshot of the profile-able settings.</summary>
    public static string Capture(AppSettings s)
    {
        var node = new JsonObject();
        foreach (var p in Props())
            node[p.Name] = JsonSerializer.SerializeToNode(p.GetValue(s), p.PropertyType);
        return node.ToJsonString(Opts);
    }

    /// <summary>Applies the keys present in <paramref name="profileJson"/>; unknown / excluded / invalid keys are skipped. Returns the number of settings changed.</summary>
    public static int Apply(AppSettings target, string profileJson)
    {
        JsonObject? obj;
        try { obj = JsonNode.Parse(profileJson) as JsonObject; } catch (JsonException) { return 0; }
        if (obj == null) return 0;
        int changed = 0;
        foreach (var p in Props())
        {
            if (!obj.TryGetPropertyValue(p.Name, out var v) || v == null) continue;
            try
            {
                var val = v.Deserialize(p.PropertyType);
                if (val == null) continue;
                if (!Equals(p.GetValue(target), val)) { p.SetValue(target, val); changed++; }
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { /* skip invalid value */ }
        }
        return changed;
    }

    /// <summary>Profile names become file names: letters, digits, space, '-' and '_', max 40 chars. Empty = invalid.</summary>
    public static string SafeName(string? name)
    {
        var chars = (name ?? "").Trim().Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_').Take(40).ToArray();
        return new string(chars).Trim();
    }

    public const string DefaultProfile = "Default", WorkProfile = "Work", GamingProfile = "Gaming", BatterySaverProfile = "Battery saver";
    public static readonly string[] BuiltInNames = { DefaultProfile, WorkProfile, GamingProfile, BatterySaverProfile };

    /// <summary>Built-in preset as profile JSON (only the keys it changes; "Default" lists every profile-able key at its default value).</summary>
    public static string BuiltIn(string name)
    {
        switch (name)
        {
            case DefaultProfile: return Capture(new AppSettings());
            case WorkProfile:
                return new JsonObject
                {
                    [nameof(AppSettings.ShowVisualizer)] = false, [nameof(AppSettings.HideWhenIdle)] = true, [nameof(AppSettings.AutoCollapseSeconds)] = 4,
                    [nameof(AppSettings.NotificationHistoryEnabled)] = true, [nameof(AppSettings.FocusTimer)] = true, [nameof(AppSettings.FocusHotkey)] = true,
                    [nameof(AppSettings.VolumeNotifications)] = false, [nameof(AppSettings.HoverExpand)] = true
                }.ToJsonString(Opts);
            case GamingProfile:
                return new JsonObject
                {
                    [nameof(AppSettings.HideInFullscreen)] = true, [nameof(AppSettings.ShowVisualizer)] = false, [nameof(AppSettings.HoverExpand)] = false,
                    [nameof(AppSettings.VolumeNotifications)] = false, [nameof(AppSettings.DeviceNotifications)] = false, [nameof(AppSettings.AnimationSpeed)] = 1.3,
                    [nameof(AppSettings.SystemWidget)] = true, [nameof(AppSettings.GpuWidget)] = true, [nameof(AppSettings.MouseBatteryWidget)] = true,
                    [nameof(AppSettings.MouseBatteryNotifications)] = true, [nameof(AppSettings.PrivacyIndicator)] = false
                }.ToJsonString(Opts);
            case BatterySaverProfile:
                return new JsonObject
                {
                    [nameof(AppSettings.ShowVisualizer)] = false, [nameof(AppSettings.PerAppVisualizer)] = false, [nameof(AppSettings.DynamicThemes)] = false,
                    [nameof(AppSettings.AnimationSpeed)] = 1.5, [nameof(AppSettings.AdaptiveEffects)] = true, [nameof(AppSettings.AdaptiveLowBatteryPercent)] = 60,
                    [nameof(AppSettings.AdaptiveBatterySaver)] = true, [nameof(AppSettings.AdaptiveIdleReduce)] = true, [nameof(AppSettings.BatteryLowPercent)] = 25
                }.ToJsonString(Opts);
        }
        return "{}";
    }
}

/// <summary>Profiles stored as one JSON file each under a folder (default %AppData%\PCDynamicIsland\profiles). Built-ins are virtual (not files).</summary>
public sealed class ProfileStore
{
    private readonly string _dir;
    public ProfileStore(string? dir = null) => _dir = dir ?? Path.Combine(Logger.Dir, "profiles");

    private string FileFor(string safe) => Path.Combine(_dir, safe + ".json");

    public IReadOnlyList<string> List()
    {
        var names = new List<string>(ProfileLogic.BuiltInNames);
        try
        {
            if (Directory.Exists(_dir))
                foreach (var f in Directory.GetFiles(_dir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    string n = Path.GetFileNameWithoutExtension(f);
                    if (!names.Contains(n, StringComparer.OrdinalIgnoreCase)) names.Add(n);
                }
        }
        catch (Exception ex) { Logger.Error("Listing profiles failed", ex); }
        return names;
    }

    public bool IsBuiltIn(string name) => ProfileLogic.BuiltInNames.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Saves the current settings as a user profile. Built-in names cannot be overwritten.</summary>
    public bool Save(string name, AppSettings s)
    {
        string safe = ProfileLogic.SafeName(name);
        if (safe.Length == 0 || IsBuiltIn(safe)) return false;
        try
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(FileFor(safe), ProfileLogic.Capture(s));
            return true;
        }
        catch (Exception ex) { Logger.Error("Saving profile failed", ex); return false; }
    }

    public string? Read(string name)
    {
        string safe = ProfileLogic.SafeName(name);
        if (safe.Length == 0) return null;
        var built = ProfileLogic.BuiltInNames.FirstOrDefault(b => b.Equals(safe, StringComparison.OrdinalIgnoreCase));
        if (built != null) return ProfileLogic.BuiltIn(built);
        try { var f = FileFor(safe); return File.Exists(f) ? File.ReadAllText(f) : null; }
        catch (Exception ex) { Logger.Error("Reading profile failed", ex); return null; }
    }

    public bool Delete(string name)
    {
        string safe = ProfileLogic.SafeName(name);
        if (safe.Length == 0 || IsBuiltIn(safe)) return false;
        try { var f = FileFor(safe); if (File.Exists(f)) { File.Delete(f); return true; } }
        catch (Exception ex) { Logger.Error("Deleting profile failed", ex); }
        return false;
    }

    /// <summary>Applies a profile to the live settings, remembers it as active and persists. Returns false if it does not exist.</summary>
    public bool Switch(string name, AppSettings s)
    {
        var json = Read(name);
        if (json == null) return false;
        ProfileLogic.Apply(s, json);
        s.ActiveProfile = ProfileLogic.SafeName(name);
        s.Commit();
        return true;
    }
}
