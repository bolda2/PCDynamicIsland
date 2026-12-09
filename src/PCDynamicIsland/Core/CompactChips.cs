using System;

namespace PCDynamicIsland.Core;

/// <summary>Battery chip of the compact island: text "87%", MDL2 glyph, ARGB colour, and the state flags.</summary>
public sealed record BatteryChip(string Text, string Glyph, uint Argb, bool Charging, bool Low, bool Critical);

/// <summary>Network chip of the compact island: short values ("1.2M", "340K") for download and upload, or Offline.</summary>
/// <summary>Network chip of the compact island: short values ("1.2M", "340K") for download and upload ("" = that side hidden), or Offline.</summary>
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

    /// <summary>Smart chip: appears only while the connection is busy (from 150 KB/s, hides again under 50 KB/s so it never flickers)
    /// and only shows a direction that matters (the quieter side is hidden when it is under a tenth of the busy one).</summary>
    public const double ShowAt = 150 * 1024, HideUnder = 50 * 1024;

    public static NetChip? Network(NetworkSpeed? n, bool enabled, bool smart = false, bool wasVisible = true)
    {
        if (!enabled || n == null) return null;
        if (!n.Online) return new NetChip("", "", true);
        double d = n.DownBytesPerSec, u = n.UpBytesPerSec, total = d + u;
        if (smart && total < (wasVisible ? HideUnder : ShowAt)) return null;
        if (!smart) return new NetChip(Formatters.SpeedShortExact(d), Formatters.SpeedShortExact(u), false);
        double top = Math.Max(d, u);
        return new NetChip(d >= top * 0.1 ? Formatters.SpeedShortExact(d) : "", u >= top * 0.1 ? Formatters.SpeedShortExact(u) : "", false);
    }
}
