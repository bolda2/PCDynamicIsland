using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>Sets a card's text so its numbers stand out: bold, a size bigger and white, the units after them smaller and quiet, the words
/// untouched. Text without a number (or with the option off) is set plainly.</summary>
public static class StatBlock
{
    private static readonly Brush NumberBrush = Frozen(Brushes.White);
    private static readonly Brush UnitBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)));

    private static Brush Frozen(Brush b) { if (b.CanFreeze) b.Freeze(); return b; }

    public static void Set(TextBlock tb, string? text, bool on)
    {
        text ??= "";
        if (!on || !TextRuns.HasNumber(text))
        {
            if (tb.Inlines.Count > 1 || tb.Text != text) tb.Text = text;
            return;
        }
        tb.Inlines.Clear();
        var num = StatFormat.Gold ? StatFormat.GoldBrush : NumberBrush;      // card titles are white text: gold when gold numbers are on
        var unit = StatFormat.Gold ? StatFormat.GoldUnit : UnitBrush;
        foreach (var (start, length, kind) in TextRuns.Segments(text))
        {
            var run = new Run(text.Substring(start, length));
            if (kind == RunKind.Number)
            {
                run.FontWeight = FontWeights.Bold; run.FontSize = tb.FontSize * StatLook.NumberScale; run.Foreground = num;
            }
            else if (kind == RunKind.Unit)
            {
                run.FontWeight = FontWeights.Normal; run.FontSize = tb.FontSize * StatLook.UnitScale; run.Foreground = unit;
            }
            tb.Inlines.Add(run);
        }
    }

    /// <summary>Cards whose headline is made of figures the island itself produced ("CPU 11%", "19°C Overcast"). Not a message, a clipboard text,
    /// a meeting's or a device's name: there a number is just part of a name or a sentence.</summary>
    public static bool IsStatTitle(IslandKind k) => k is IslandKind.Weather or IslandKind.Battery or IslandKind.SystemStats or IslandKind.GpuStats
        or IslandKind.Thermal or IslandKind.Timer or IslandKind.Focus or IslandKind.Brightness or IslandKind.Football or IslandKind.Summary or IslandKind.Update;

    /// <summary>Their line of detail: also a device's battery and a meeting's time, but never the network's adapter name ("Ethernet 2").</summary>
    public static bool IsStatSub(IslandKind k) => IsStatTitle(k) || k is IslandKind.MouseBattery or IslandKind.HeadsetBattery or IslandKind.Device or IslandKind.Calendar;
}
