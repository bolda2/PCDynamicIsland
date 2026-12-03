using System;

namespace PCDynamicIsland.Core;

/// <summary>Battery chip of the compact island: text "87%", MDL2 glyph, ARGB colour, and the state flags.</summary>
public sealed record BatteryChip(string Text, string Glyph, uint Argb, bool Charging, bool Low, bool Critical);

/// <summary>Network chip of the compact island: short values ("1.2M", "340K") for download and upload, or Offline.</summary>
public sealed record NetChip(string Down, string Up, bool Offline);

/// <summary>Pure decisions for the always-visible chips. A PC without a battery (desktop) never gets a battery chip.</summary>
public static class CompactChips
{
    public const uint White = 0xFFFFFFFF, Green = 0xFF30D158, Orange = 0xFFFF9F0A, Red = 0xFFFF453A;

    public static BatteryChip? Battery(BatterySnapshot? b, bool enabled, int lowPercent)
    {
        if (!enabled || b is not { HasBattery: true }) return null;
        int pct = Math.Clamp(b.Percent, 0, 100);
        int critical = Math.Max(3, lowPercent / 2);
        bool onBattery = !b.PluggedIn;
        bool crit = onBattery && pct <= critical, low = onBattery && pct <= lowPercent;
        uint colour = crit ? Red : low ? Orange : (b.Charging || b.PluggedIn) ? Green : White;
        return new BatteryChip($"{pct}%", WidgetCards.BatteryGlyph(pct, b.Charging || b.PluggedIn), colour, b.Charging, low, crit);
    }

    public static NetChip? Network(NetworkSpeed? n, bool enabled)
    {
        if (!enabled || n == null) return null;
        if (!n.Online) return new NetChip("", "", true);
        return new NetChip(Formatters.SpeedShort(n.DownBytesPerSec), Formatters.SpeedShort(n.UpBytesPerSec), false);
    }
}
