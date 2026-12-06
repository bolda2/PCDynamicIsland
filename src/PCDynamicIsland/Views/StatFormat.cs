using System;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The number / unit look for text the island draws itself (rolling chips, the football boards, "Your day"): numbers bold, a size bigger and
/// brighter, their units ("PM", "%", "m") smaller and quieter, the words untouched. <see cref="Enabled"/> is the one switch behind
/// Settings > Highlight text and numbers for everything drawn this way.
/// </summary>
public static class StatFormat
{
    /// <summary>Set from the settings by the island window; the drawn views read it each time they build a piece of text.</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>On black marble the highlighted numbers can be polished gold instead of white (Settings > Gold numbers). Set by the island window.</summary>
    public static bool Gold { get; set; }

    /// <summary>A gold foil for numbers: light gold at the top, deeper at the bottom. Units get a quiet gold-grey.</summary>
    public static readonly Brush GoldBrush = MakeGold();
    public static readonly Brush GoldUnit = FrozenBrush(new SolidColorBrush(Color.FromArgb(0xC0, 0xB3, 0x9A, 0x5E)));

    private static Brush MakeGold() => FrozenBrush(new LinearGradientBrush(new GradientStopCollection
    {
        new(Color.FromRgb(0xF6, 0xE2, 0xA0), 0), new(Color.FromRgb(0xE0, 0xB6, 0x4E), 0.55), new(Color.FromRgb(0xB9, 0x8A, 0x2C), 1)
    }, 90));

    private static Brush FrozenBrush(Brush b) { b.Freeze(); return b; }

    /// <summary>The gold foil for a number when gold numbers are on and its text is neutral (white, grey, champagne); null otherwise, so
    /// the usual brighter colour is used and a coloured number (a battery level) keeps its own colour.</summary>
    public static Brush? NumberBrushOver(uint textArgb, bool gold) => gold && StatLook.IsNeutral(textArgb) ? GoldBrush : null;

    /// <summary>The same for the unit after the number.</summary>
    public static Brush? UnitBrushOver(uint textArgb, bool gold) => gold && StatLook.IsNeutral(textArgb) ? GoldUnit : null;

    /// <summary>The weight a number gets over the text around it (a notch heavier, 700 at least) and the weight of its unit (lighter, 400 to 600).</summary>
    public static int NumberWeight(int baseWeight) => Math.Clamp(baseWeight + 100, 700, 900);
    public static int UnitWeight(int baseWeight) => Math.Clamp(baseWeight - 200, 400, 600);

    /// <summary>Restyles the numbers and units of <paramref name="ft"/> (built from <paramref name="text"/>) in place; <paramref name="kinds"/> says
    /// which characters are which (it may be the kinds of a longer text this one is a prefix of).</summary>
    public static void Apply(FormattedText ft, string text, RunKind[] kinds, double size, int baseWeight, Brush number, Brush unit)
    {
        int i = 0;
        while (i < text.Length)
        {
            var kd = i < kinds.Length ? kinds[i] : RunKind.Word;
            int j = i + 1;
            while (j < text.Length && (j < kinds.Length ? kinds[j] : RunKind.Word) == kd) j++;
            if (kd == RunKind.Number)
            {
                ft.SetFontWeight(FontWeight.FromOpenTypeWeight(NumberWeight(baseWeight)), i, j - i);
                ft.SetFontSize(size * StatLook.NumberScale, i, j - i);
                ft.SetForegroundBrush(number, i, j - i);
            }
            else if (kd == RunKind.Unit)
            {
                ft.SetFontWeight(FontWeight.FromOpenTypeWeight(UnitWeight(baseWeight)), i, j - i);
                ft.SetFontSize(size * StatLook.UnitScale, i, j - i);
                ft.SetForegroundBrush(unit, i, j - i);
            }
            i = j;
        }
    }

    /// <summary>The same, working out the kinds from the text.</summary>
    public static void Apply(FormattedText ft, string text, double size, int baseWeight, Brush number, Brush unit) =>
        Apply(ft, text, TextRuns.Classify(text), size, baseWeight, number, unit);
}
