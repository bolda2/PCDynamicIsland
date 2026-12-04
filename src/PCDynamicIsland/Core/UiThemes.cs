using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>
/// A look for the Settings window and the tray menu. Colours are ARGB so both WPF and WinForms can use them.
/// <see cref="Accent2"/> != 0 makes the accent a gradient (Aurora Glass).
/// </summary>
public sealed record UiPalette(
    string Name, bool Dark, bool Glass,
    uint Window, uint Sidebar, uint Card, uint CardBorder, uint Divider,
    uint Text, uint Muted, uint Faint,
    uint Accent, uint Accent2, uint OnAccent, uint NavSelected, uint NavSelectedText,
    uint Field, uint FieldBorder, uint FieldHover, uint SwitchOff, uint Thumb,
    uint MenuBg, uint MenuBorder, uint MenuHover, uint Danger,
    IslandSkin PairedSkin);

/// <summary>Settings / tray themes: Sand (light, sage), Ember (warm dark, copper), Aurora Glass (translucent navy, violet-cyan),
/// Midnight (the original black). "Follow Windows" picks Sand or Ember from the Windows light / dark setting. Pure data.</summary>
public static class UiThemes
{
    public const string FollowWindows = "Follow Windows";

    public static readonly UiPalette Sand = new("Sand", false, false,
        0xFFF4EFE6, 0xFFEFE8DC, 0xFFFBF8F2, 0xFFE4DBCC, 0xFFE9E1D3,
        0xFF2B2722, 0xFF6F675C, 0xFF9A9183,
        0xFF6F927F, 0, 0xFFFFFFFF, 0xFFC9D9CC, 0xFF23302A,
        0xFFF7F2E9, 0xFFDCD2C1, 0xFFF0E9DC, 0xFFD5CCBD, 0xFFFFFFFF,
        0xFFF6F1E8, 0xFFDDD3C3, 0xFFE6DED0, 0xFFB5503C,
        IslandSkin.NordFrost);

    public static readonly UiPalette Ember = new("Ember", true, false,
        0xFF1D1916, 0xFF191613, 0xFF25201C, 0xFF3A322B, 0xFF2E2823,
        0xFFF2EAE2, 0xFFA99B8D, 0xFF7C7065,
        0xFFE3976E, 0, 0xFF2A1A12, 0xFFE3976E, 0xFF24160F,
        0xFF2A2420, 0xFF41372F, 0xFF332C27, 0xFF4A413A, 0xFFF6EFE9,
        0xFF221D19, 0xFF4A3E34, 0xFF352D27, 0xFFF08A6A,
        IslandSkin.Mocha);

    public static readonly UiPalette Aurora = new("Aurora Glass", true, true,
        0xE00C1020, 0x99090C18, 0x1AFFFFFF, 0x26FFFFFF, 0x14FFFFFF,
        0xFFEEF1FF, 0xFF98A2C8, 0xFF6B7499,
        0xFF8B7BFF, 0xFF3DD5F3, 0xFFFFFFFF, 0xFF8B7BFF, 0xFFFFFFFF,
        0x26FFFFFF, 0x33FFFFFF, 0x33FFFFFF, 0x40FFFFFF, 0xFFFFFFFF,
        0xFF141A2E, 0xFF2E3758, 0xFF232B47, 0xFFFF6B8B,
        IslandSkin.NeoGlass);

    public static readonly UiPalette Midnight = new("Midnight", true, false,
        0xFF0B0B0D, 0xFF101013, 0x0BFFFFFF, 0x14FFFFFF, 0x0FFFFFFF,
        0xFFFFFFFF, 0x99FFFFFF, 0x66FFFFFF,
        0xFF5AC8FA, 0, 0xFFFFFFFF, 0x265AC8FA, 0xFFFFFFFF,
        0xFF16161A, 0xFF2A2A31, 0xFF1B1B20, 0xFF3A3A42, 0xFFFFFFFF,
        0xFF1C1C21, 0xFF33333B, 0xFF2A2A31, 0xFFFF453A,
        IslandSkin.TechMinimal);

    public static readonly UiPalette[] All = { Sand, Ember, Aurora, Midnight };
    public static IReadOnlyList<string> Names => new[] { FollowWindows }.Concat(All.Select(p => p.Name)).ToList();

    /// <summary>The palette for a setting value; "Follow Windows" (or unknown) uses the Windows app mode.</summary>
    public static UiPalette Resolve(string? name, bool windowsLight) =>
        All.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? (windowsLight ? Sand : Ember);

    /// <summary>Windows "app mode" is light (registry; dark when unknown).</summary>
    public static bool WindowsLight()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 1;
        }
        catch { return false; }
    }

    public static string Hex(uint argb) => $"#{argb:X8}";

    /// <summary>The colour halfway between two (for hover tints and gradients).</summary>
    public static uint Mix(uint a, uint b, double t)
    {
        byte C(int shift) => (byte)Math.Round(((a >> shift) & 0xFF) * (1 - t) + ((b >> shift) & 0xFF) * t);
        return ((uint)C(24) << 24) | ((uint)C(16) << 16) | ((uint)C(8) << 8) | C(0);
    }
}

// ====================================================================== island skins
/// <summary>The resting bar's skin while music plays: artwork, a live wave and a progress ring with play / pause.</summary>
public enum IslandSkin { Classic, NeoGlass, Cyber, NordFrost, Mocha, TechMinimal }

public enum WaveKind { Neon, Line, Soft, Lens, Scope }

/// <summary>
/// One skin: background gradient, edge, outer glow, the wave's style and colours, the ring and the text colour.
/// Light skins (Nord Frost) use dark text. Pure data.
/// </summary>
public sealed record SkinSpec(string Name, uint BgTop, uint BgBottom, uint Edge, double EdgeWidth, uint Glow,
    WaveKind Wave, uint[] WaveColors, uint Ring, uint RingTrack, uint Text, bool Light, bool Ticks = false);

public static class IslandSkins
{
    public const string MatchSettings = "Match the settings theme";

    public static readonly IReadOnlyDictionary<IslandSkin, SkinSpec> Specs = new Dictionary<IslandSkin, SkinSpec>
    {
        [IslandSkin.NeoGlass] = new("Neo-Glass Dark", 0xF2303A5E, 0xF21A2038, 0x4DFFFFFF, 1, 0x664F7BFF,
            WaveKind.Neon, new[] { 0xFF46D6FFu, 0xFFB46CFFu, 0xFFFF5FD2u }, 0xFFB46CFF, 0x33FFFFFF, 0xFFFFFFFF, false),
        [IslandSkin.Cyber] = new("Cyber-Minimalist", 0xFF26323C, 0xFF1C252D, 0xFF4FD8E8, 1.4, 0x554FD8E8,
            WaveKind.Line, new[] { 0xFF4FD8E8u, 0x664FD8E8u }, 0xFFB8C7D1, 0x40B8C7D1, 0xFFDDE8EE, false),
        [IslandSkin.NordFrost] = new("Nord Frost Calm", 0xFFB4C3D2, 0xFF97A9BC, 0x80FFFFFF, 1, 0x44D8E6F0,
            WaveKind.Soft, new[] { 0xCC9ED8C2u, 0x66B9E6D4u }, 0xFF9ED8C2, 0x66FFFFFF, 0xFF2E3440, true),
        [IslandSkin.TechMinimal] = new("Tech Minimalist", 0xFF2C3034, 0xFF191C1F, 0xFFA7AFB7, 1.3, 0x33E8DCC4,
            WaveKind.Scope, new[] { 0xFFEDE6D6u, 0x59EDE6D6u }, 0xFFE3CFA6, 0x33FFFFFF, 0xFFE6D5B0, false, Ticks: true),
        [IslandSkin.Mocha] = new("Mocha Dusk", 0xF2433429, 0xF22A201B, 0x667E6553, 1, 0x40E6C59A,
            WaveKind.Lens, new[] { 0xFFE9CFA8u, 0x99C9A57Cu }, 0xFFE9CFA8, 0x40E9CFA8, 0xFFF3E6D6, false),
    };

    public static IReadOnlyList<string> Names => new[] { "Classic (the island's own looks)", MatchSettings }
        .Concat(Enum.GetValues<IslandSkin>().Where(k => k != IslandSkin.Classic).Select(k => Specs[k].Name)).ToList();

    /// <summary>Setting index: 0 classic, 1 match settings theme, 2.. the skins in order.</summary>
    public static IslandSkin Resolve(int setting, UiPalette settingsTheme) => setting switch
    {
        <= 0 => IslandSkin.Classic,
        1 => settingsTheme.PairedSkin,
        _ => (IslandSkin)Math.Clamp(setting - 1, 1, 5),
    };

    /// <summary>Wave heights along the bar (0..1) from the music bands: a bell-shaped envelope so the wave swells in the middle and
    /// fades at the ends, each band lifting its own part. <paramref name="t"/> keeps it moving.</summary>
    public static double Height(double x, IReadOnlyList<float> bands, double t, int layer)
    {
        double env = Math.Exp(-Math.Pow((x - 0.5) / 0.26, 2));
        double level = 0.12;
        if (bands.Count > 0)
        {
            double pos = x * (bands.Count - 1);
            int i = (int)Math.Floor(pos); double f = pos - i;
            double a = bands[Math.Clamp(i, 0, bands.Count - 1)], b = bands[Math.Clamp(i + 1, 0, bands.Count - 1)];
            level = 0.15 + 0.85 * (a + (b - a) * f);
        }
        double ripple = 0.55 + 0.45 * Math.Sin(x * Math.PI * (3 + layer) + t * (2.2 + layer * 0.7) + layer * 1.3);
        return Math.Clamp(env * level * ripple, 0, 1);
    }
}
