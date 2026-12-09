using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// A link taken apart so you can see it for yourself: the verdict, the address with its real domain standing out (swapped letters boxed,
/// decoy sub-names crossed out), the real site's address under it to compare, why, and what Cloudflare said. Used on the island and in
/// the "safe or not" window.
/// </summary>
public sealed class LinkCardView : StackPanel
{
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas");
    private static readonly Brush Ink = DarkUi.Brush(0xFFF3EBDA), Soft = DarkUi.Brush(0xCCF3EBDA), Faint = DarkUi.Brush(0x80F3EBDA),
        Well = DarkUi.Brush(0xE60F0D0A), Green = DarkUi.Brush(0xFF7FD4A0), GreenWash = DarkUi.Brush(0x1C7FD4A0), GreenBox = DarkUi.Brush(0x477FD4A0);

    public static Color Accent(LinkRisk risk) => risk switch
    {
        LinkRisk.Fake => Color.FromRgb(0xFF, 0x6B, 0x6B), LinkRisk.Odd => Color.FromRgb(0xFF, 0xBE, 0x55),
        LinkRisk.Short => Color.FromRgb(0x92, 0xB8, 0xFF), _ => Color.FromRgb(0x7F, 0xD4, 0xA0),
    };

    public static string Glyph(LinkRisk risk) => risk switch { LinkRisk.Fine => "", LinkRisk.Short => "", _ => "" };

    private static SolidColorBrush Wash(Color c, byte a) { var b = new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B)); b.Freeze(); return b; }

    public LinkCardView(LinkShow show, string primary = "", Action? primaryAct = null, string secondary = "", Action? secondaryAct = null, bool header = true)
    {
        FlowDirection = FlowDirection.RightToLeft;
        if (header) Margin = new Thickness(16, 14, 16, 14);
        var v = show.Verdict;
        var accent = Accent(v.Risk);
        if (header) Children.Add(Header(v, show, accent));
        Children.Add(Address(v, accent));
        if (v.Imitates.Length > 0) Children.Add(Original(v));
        foreach (var reason in v.Reasons.Take(3)) Children.Add(Line("•", reason, Wash(accent, 0xFF), Soft));
        // a block or a missing site is already among the reasons: this line is for what the reasons don't say
        if (show.Cloud == CloudSays.NotListed || (show.Cloud == CloudSays.NoSuchSite && v.Risk < LinkRisk.Odd))
            Children.Add(Line("", show.Cloud == CloudSays.NoSuchSite ? "Cloudflare: العنوان ده مش موجود" : "Cloudflare: مش في قايمة المواقع الخطرة", Faint, Faint, icon: true));

        if (primaryAct == null && secondaryAct == null) return;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        if (primaryAct != null && primary.Length > 0)
        {
            var main = DarkUi.Button(primary, primaryAct, true, 96);
            main.Background = Wash(accent, 0xFF);
            main.Height = 30;
            buttons.Children.Add(main);
        }
        if (secondaryAct != null && secondary.Length > 0)
        {
            var other = DarkUi.Button(secondary, secondaryAct, false, 72);
            other.Height = 30;
            other.Margin = new Thickness(buttons.Children.Count > 0 ? 8 : 0, 0, 0, 0);
            buttons.Children.Add(other);
        }
        Children.Add(buttons);
    }

    private static UIElement Header(LinkVerdict v, LinkShow show, Color accent)
    {
        var badge = new Grid { Width = 40, Height = 40, Margin = new Thickness(0, 0, 12, 0) };
        badge.Children.Add(new Ellipse { Fill = Wash(accent, 0x26), Stroke = Wash(accent, 0xCC), StrokeThickness = 1.6 });
        badge.Children.Add(new TextBlock { Text = Glyph(v.Risk), FontFamily = DarkUi.Icons, FontSize = 17, Foreground = Wash(accent, 0xFF), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(DarkUi.T(v.Headline, 17, Ink, FontWeights.Bold, true));
        words.Children.Add(DarkUi.T(show.Label.Length > 0 ? show.Label : show.From.Length > 0 ? "وصلك من " + Formatters.Truncate(show.From, 24) : "اللينك اللي نسخته", 12, Faint));
        var row = new DockPanel();
        DockPanel.SetDock(badge, Dock.Left);                 // the right-hand side in a right-to-left panel
        row.Children.Add(badge);
        row.Children.Add(words);
        return row;
    }

    /// <summary>The address, left to right, with only the part that decides where you land standing out.</summary>
    private static UIElement Address(LinkVerdict v, Color accent)
    {
        var text = new TextBlock { FlowDirection = FlowDirection.LeftToRight, TextWrapping = TextWrapping.Wrap, FontFamily = Mono, FontSize = 12.5, Foreground = Faint, MaxHeight = 66, TextTrimming = TextTrimming.CharacterEllipsis };
        text.Inlines.Add(new Run(v.Scheme));
        if (v.Before.Length > 0)
        {
            var before = new Run(Short(v.Before, 38));
            // crossed out only when it is a decoy: a name before @, or another site's name in front of the real one
            if (v.Before.Contains('@') || v.Imitates.Length > 0) before.TextDecorations = TextDecorations.Strikethrough;
            text.Inlines.Add(before);
        }
        var ink = v.Risk == LinkRisk.Fine ? Ink : Wash(accent, 0xFF);
        int at = v.Copy.Length > 0 ? v.Domain.IndexOf(v.Copy, StringComparison.OrdinalIgnoreCase) : -1;
        var (start, wrong, _) = at >= 0 ? LinkCheck.Differ(v.Copy, v.CopyOf) : (0, "", "");
        if (at >= 0 && wrong.Length > 0) Marked(text, v.Domain, at + start, wrong.Length, ink, Wash(accent, 0x5C));
        else text.Inlines.Add(Big(v.Domain, ink));
        if (v.Rest.Length > 0) text.Inlines.Add(new Run(Short(v.Rest, 34)));
        return new Border
        {
            Background = Well, BorderBrush = Wash(accent, 0x59), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 8, 12, 9), Margin = new Thickness(0, 11, 0, 0), Child = text,
        };
    }

    /// <summary>The real site, to read against the one above.</summary>
    private static UIElement Original(LinkVerdict v)
    {
        var text = new TextBlock { FlowDirection = FlowDirection.LeftToRight, FontFamily = Mono, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        // an unseen "https://" so the two domains stand one under the other, letter for letter
        text.Inlines.Add(new Run(v.Scheme) { Foreground = Brushes.Transparent });
        int at = v.CopyOf.Length > 0 ? v.Imitates.IndexOf(v.CopyOf, StringComparison.OrdinalIgnoreCase) : -1;
        var (start, _, right) = at >= 0 ? LinkCheck.Differ(v.Copy, v.CopyOf) : (0, "", "");
        if (at >= 0 && right.Length > 0) Marked(text, v.Imitates, at + start, right.Length, Ink, GreenBox);
        else text.Inlines.Add(Big(v.Imitates, Ink));
        var label = DarkUi.T("الأصلي", 12, Green, FontWeights.SemiBold);
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(label, Dock.Left);                 // the right-hand end of the row
        label.Margin = new Thickness(0, 0, 12, 0);
        row.Children.Add(label);
        text.HorizontalAlignment = HorizontalAlignment.Right;      // the panel is mirrored: this is the left, under the address above
        row.Children.Add(text);
        return new Border { Background = GreenWash, CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 7, 12, 8), Margin = new Thickness(0, 6, 0, 0), Child = row };
    }

    private static Run Big(string s, Brush ink) => new(s) { FontSize = 16, FontWeight = FontWeights.Bold, Foreground = ink };

    /// <summary>The domain with a box round some of its letters.</summary>
    private static void Marked(TextBlock text, string domain, int from, int length, Brush ink, Brush box)
    {
        from = Math.Clamp(from, 0, domain.Length);
        length = Math.Clamp(length, 0, domain.Length - from);
        text.Inlines.Add(Big(domain[..from], ink));
        var marked = Big(domain.Substring(from, length), Brushes.White);
        marked.Background = box;
        text.Inlines.Add(marked);
        text.Inlines.Add(Big(domain[(from + length)..], ink));
    }

    private static string Short(string s, int most) => s.Length <= most ? s : s[..(most - 1)] + "…";

    private static UIElement Line(string mark, string words, Brush markInk, Brush ink, bool icon = false)
    {
        var bullet = new TextBlock { Text = mark, FontSize = icon ? 12 : 13, Foreground = markInk, Width = 18, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, icon ? 2 : 0, 0, 0) };
        if (icon) bullet.FontFamily = DarkUi.Icons;
        var text = DarkUi.T(words, 12.5, ink);
        text.TextWrapping = TextWrapping.Wrap;
        var row = new DockPanel { Margin = new Thickness(2, 7, 0, 0) };
        DockPanel.SetDock(bullet, Dock.Left);
        row.Children.Add(bullet);
        row.Children.Add(text);
        return row;
    }
}
