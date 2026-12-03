using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace PCDynamicIsland.Core;

/// <summary>Cards for the Mouse and Headphones battery widgets. Shows only what a source really reported - no estimates.</summary>
public static class DeviceCards
{
    private static readonly Color Green = Color.FromRgb(0x30, 0xD1, 0x58), Orange = Color.FromRgb(0xFF, 0x9F, 0x0A), Red = Color.FromRgb(0xFF, 0x45, 0x3A);
    /// <summary>Segoe MDL2 "Mouse" / "Headphone" (code points from memory, listed in docs/TESTING_CHECKLIST.md).</summary>
    public const string MouseGlyph = "\uE962", HeadsetGlyph = "\uE7F6";

    public static IslandKind WidgetKind(DeviceKind k) => k == DeviceKind.Mouse ? IslandKind.MouseBattery : IslandKind.HeadsetBattery;
    public static string KindName(DeviceKind k) => k == DeviceKind.Mouse ? "mouse" : "headphones";
    private static string Glyph(DeviceKind k) => k == DeviceKind.Mouse ? MouseGlyph : HeadsetGlyph;

    public static Color Tint(int percent, int lowPercent) => percent <= Math.Min(10, lowPercent) ? Red : percent <= lowPercent ? Orange : Green;

    /// <summary>One line per device: "Name  82 % - charging", "Name  disconnected", "Name  level not reported".</summary>
    public static string Line(DeviceBatteryReading d)
    {
        if (!d.Connected) return $"{d.Name}  \u00B7  disconnected";
        if (!d.HasLevel) return $"{d.Name}  \u00B7  level not reported";
        return $"{d.Name}  \u00B7  {Levels(d)}{(d.Charging == true ? "  \u00B7  charging" : "")}";
    }

    /// <summary>"82%" or "L 80%  R 76%  Case 90%" - only the parts that were reported.</summary>
    public static string Levels(DeviceBatteryReading d)
    {
        var parts = new List<string>();
        if (d.Percent is { } p) parts.Add($"{p}%");
        if (d.LeftPercent is { } l) parts.Add($"L {l}%");
        if (d.RightPercent is { } r) parts.Add($"R {r}%");
        if (d.CasePercent is { } c) parts.Add($"Case {c}%");
        return string.Join("  ", parts);
    }

    public static IslandRequest Card(DeviceKind kind, IReadOnlyList<DeviceBatteryReading> devices, int lowPercent)
    {
        var wk = WidgetKind(kind);
        string noun = kind == DeviceKind.Mouse ? "wireless mouse" : "Bluetooth headphones";
        if (devices.Count == 0)
            return new IslandRequest(wk, 2, $"dev:{kind}:none", 6, $"No {noun} found",
                kind == DeviceKind.Mouse ? "Plug in the receiver / pair the mouse, or start Logitech G HUB" : "Connect headphones or earbuds in Windows Bluetooth settings",
                Glyph: Glyph(kind));

        // Headline device: the connected one with the lowest known level (that is the one that needs attention); else any connected; else the first.
        var withLevel = devices.Where(d => d.Available).OrderBy(d => d.WarningLevel ?? 101).ToList();
        var head = withLevel.FirstOrDefault() ?? devices.FirstOrDefault(d => d.Connected) ?? devices[0];

        string title, sub;
        double progress = -1;
        string glyph = Glyph(kind);
        Color? tint = null;
        if (!head.Connected)
        {
            title = head.Name; sub = "Disconnected";
        }
        else if (!head.HasLevel)
        {
            title = head.Name;
            sub = head.Detail.Length > 0 ? head.Detail : "Connected \u00B7 battery level not available";
        }
        else
        {
            int? level = head.WarningLevel;
            title = head.Percent.HasValue || (head.LeftPercent == null && head.RightPercent == null)
                ? $"{head.Name} \u00B7 {Levels(head)}" : head.Name;
            var bits = new List<string>();
            if (head.Charging == true) bits.Add("Charging");
            else if (head.Charging == false) bits.Add("On battery");
            if (head.Percent == null && (head.LeftPercent != null || head.RightPercent != null || head.CasePercent != null)) bits.Add(Levels(head));
            if (head.Source.Length > 0) bits.Add(head.Source);
            if (head.Detail.Length > 0) bits.Add(head.Detail);
            sub = string.Join(" \u00B7 ", bits);
            if (level is { } lv)
            {
                progress = lv / 100.0;
                tint = Tint(lv, lowPercent);
                glyph = WidgetCards.BatteryGlyph(lv, head.Charging == true);
            }
        }

        string body = devices.Count > 1 ? string.Join("\n", devices.Select(Line)) : "";
        string key = $"dev:{kind}:{string.Join("|", devices.Select(d => $"{d.Id}:{d.Connected}:{d.Percent}:{d.LeftPercent}:{d.RightPercent}:{d.CasePercent}:{d.Charging}"))}";
        return new IslandRequest(wk, 2, key, 10, title, sub, Glyph: glyph, Body: body, Progress: progress, Tint: tint, Expandable: devices.Count > 2);
    }

    /// <summary>Shown until the first scan has finished (never a fake level).</summary>
    public static IslandRequest Checking(DeviceKind kind) =>
        new(WidgetKind(kind), 1, $"dev:{kind}:checking", 4,
            kind == DeviceKind.Mouse ? "Looking for wireless mouse\u2026" : "Looking for Bluetooth headphones\u2026", "Reading battery levels", Glyph: Glyph(kind));

    public static IslandRequest Alert(DeviceBatteryAlert a)
    {
        var d = a.Device;
        var wk = WidgetKind(d.Kind);
        string noun = d.Kind == DeviceKind.Mouse ? "Mouse" : "Headphones";
        switch (a.Type)
        {
            case DeviceAlertType.Low:
                int lv = d.WarningLevel ?? 0;
                return new IslandRequest(wk, 3, $"devlow:{d.Id}:{lv}", 6, $"{noun} battery low",
                    $"{d.Name} \u00B7 {Levels(d)} \u00B7 charge it soon", Glyph: WidgetCards.BatteryGlyph(lv, false),
                    Progress: lv / 100.0, Tint: lv <= 10 ? Red : Orange);
            case DeviceAlertType.Connected:
                return new IslandRequest(wk, 2, $"devconn:{d.Id}", 4, $"{d.Name} connected",
                    d.HasLevel ? Levels(d) : "Battery level not reported", Glyph: Glyph(d.Kind));
            default:
                return new IslandRequest(wk, 2, $"devdisc:{d.Id}", 4, $"{d.Name} disconnected", noun, Glyph: Glyph(d.Kind));
        }
    }
}
