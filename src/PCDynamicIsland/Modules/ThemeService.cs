using System;
using System.Collections.Generic;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

public static class ThemeService
{
    public const string CustomName = "Custom";

    public static readonly IReadOnlyDictionary<string, Color> Themes = new Dictionary<string, Color>
    {
        ["Aurora"] = Color.FromRgb(0x5A, 0xC8, 0xFA),
        ["Sunset"] = Color.FromRgb(0xFF, 0x9F, 0x0A),
        ["Mint"]   = Color.FromRgb(0x30, 0xD1, 0x58),
        ["Violet"] = Color.FromRgb(0xBF, 0x5A, 0xF2),
        ["Rose"]   = Color.FromRgb(0xFF, 0x37, 0x5F),
        ["Mono"]   = Color.FromRgb(0xE5, 0xE5, 0xEA),
    };

    /// <summary>Extra built-in colour presets offered by the colour picker (name, #RRGGBB).</summary>
    public static readonly (string Name, string Hex)[] Presets =
    {
        ("Ocean", "#0A84FF"), ("Coral", "#FF6B6B"), ("Lime", "#A3E635"), ("Gold", "#FFD60A"),
        ("Magenta", "#FF2D95"), ("Teal", "#40E0D0"), ("Lavender", "#B8A9FF"), ("Ice", "#A5F3FC"),
        ("Ember", "#FF5A1F"), ("Forest", "#34A853"), ("Indigo", "#5E5CE6"), ("Graphite", "#98989D"),
    };

    /// <summary>Parses "#RRGGBB" / "RRGGBB" (alpha ignored). Returns false for anything else.</summary>
    public static bool TryParseHex(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        var t = hex.Trim();
        if (!t.StartsWith('#')) t = "#" + t;
        if (t.Length != 7 && t.Length != 9) return false;
        try
        {
            if (ColorConverter.ConvertFromString(t) is Color c) { color = Color.FromRgb(c.R, c.G, c.B); return true; }
        }
        catch { /* malformed colour string */ }
        return false;
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static Color Get(string name, string? customHex = null)
    {
        if (name == CustomName) return TryParseHex(customHex, out var cu) ? cu : Themes["Aurora"];
        return Themes.TryGetValue(name, out var c) ? c : Themes["Aurora"];
    }

    /// <summary>The colour now: the album's while music plays (dynamic themes), else the wallpaper's (colours from the wallpaper), else the theme.</summary>
    public static Color Resolve(AppSettings s, Color? dynamicAccent, Color? wallpaper = null) =>
        s.DynamicThemes && dynamicAccent.HasValue ? dynamicAccent.Value
        : s.WallpaperColors && wallpaper.HasValue ? wallpaper.Value
        : Get(s.ThemeName, s.CustomAccentHex);
}
