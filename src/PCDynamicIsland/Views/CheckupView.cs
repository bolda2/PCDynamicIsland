using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// A check-up card made to be understood at a glance (right to left): how many things need you in a ring, then one calm row each with a
/// coloured icon, a few big words, one short line, the number that matters and a button for the fix; what's fine in a quiet line below.
/// Used in the island and in "Ask your PC".
/// </summary>
public sealed class CheckupView : StackPanel
{
    private static readonly FontFamily Arabic = new("Segoe UI");

    public CheckupView(CheckCard card, Action<string> open, string primaryLabel = "", Action? primary = null, bool entrance = false, bool roomy = false)
    {
        FlowDirection = FlowDirection.RightToLeft;
        var accent = Color(card.Accent);

        // the headline: a ring with the count (or an icon) on the right, the words beside it
        var head = new DockPanel { Margin = new Thickness(2, 0, 2, 10) };
        var ring = new Grid { Width = 46, Height = 46, Margin = new Thickness(0, 0, 12, 0) };
        ring.Children.Add(new Ellipse { Stroke = new SolidColorBrush(accent), StrokeThickness = 3.2, Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x22, accent.R, accent.G, accent.B)) });
        ring.Children.Add(card.Count < 0
            ? Icon(card.Icon, 20, new SolidColorBrush(accent))
            : new TextBlock
            {
                Text = card.Count == 0 ? "✓" : card.Count.ToString(), FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight,
            });
        DockPanel.SetDock(ring, Dock.Left);                          // "left" in a right-to-left panel is the right edge
        head.Children.Add(ring);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Text(card.Title, 17, Brushes.White, FontWeights.Bold));
        words.Children.Add(Text(card.Subtitle, 12.5, new SolidColorBrush(System.Windows.Media.Color.FromArgb(0xC4, 0xFF, 0xFF, 0xFF)), FontWeights.Normal));
        head.Children.Add(words);
        Children.Add(head);

        int order = 0;
        foreach (var row in card.Rows)
        {
            var element = Row(row, open, roomy);
            Children.Add(element);
            if (entrance) Enter(element, order++);
        }

        if (card.Fine.Count > 0 || primary != null)
        {
            var foot = new DockPanel { Margin = new Thickness(2, 8, 2, 0), LastChildFill = card.Fine.Count > 0 };
            if (primary != null)
            {
                var b = DarkUi.Button(primaryLabel, primary, primary: true);
                b.Height = 28; b.Margin = new Thickness(0);
                DockPanel.SetDock(b, Dock.Right);                     // the left edge of the card
                foot.Children.Add(b);
            }
            if (card.Fine.Count > 0)
            {
                var fine = new TextBlock { FontFamily = Arabic, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                fine.Inlines.Add(new System.Windows.Documents.Run("✓ ") { Foreground = DarkUi.Good, FontWeight = FontWeights.Bold });
                fine.Inlines.Add(new System.Windows.Documents.Run("تمام: " + string.Join("  ·  ", card.Fine)) { Foreground = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)) });
                foot.Children.Add(fine);
            }
            Children.Add(foot);
        }
    }

    private static UIElement Row(CheckRow row, Action<string> open, bool roomy)
    {
        var colour = Color(row.Argb);
        var grid = new Grid();
        foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w });

        // the icon in its colour (a step number for a fix step)
        var tile = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(10), VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x30, colour.R, colour.G, colour.B)), Margin = new Thickness(0, 0, 11, 0),
            Child = row.Icon.Length == 1 && char.IsDigit(row.Icon[0])
                ? new TextBlock { Text = row.Icon, FontSize = 15, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(colour), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                : Icon(row.Icon, 17, new SolidColorBrush(colour)),
        };
        grid.Children.Add(tile);

        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = Text(row.Title, 13.5, Brushes.White, FontWeights.SemiBold);
        title.TextWrapping = TextWrapping.Wrap;
        middle.Children.Add(title);
        if (row.Detail.Length > 0)
        {
            var detail = Text(row.Detail, 11.5, new SolidColorBrush(System.Windows.Media.Color.FromArgb(0xA6, 0xFF, 0xFF, 0xFF)), FontWeights.Normal);
            detail.TextWrapping = TextWrapping.Wrap;
            detail.MaxHeight = roomy ? 160 : 34;
            // a list of program names reads left to right (and still sits on the right)
            if (!Summarizer.IsArabic(row.Detail)) { detail.FlowDirection = FlowDirection.LeftToRight; detail.HorizontalAlignment = HorizontalAlignment.Left; }
            middle.Children.Add(detail);
        }
        if (row.Bar >= 0)
        {
            var bar = new Grid { Height = 4, Margin = new Thickness(0, 5, 8, 0) };
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = DarkUi.Brush(0x26FFFFFF) });
            var fill = new Grid();
            fill.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Clamp(row.Bar, 0.02, 1), GridUnitType.Star) });
            fill.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, 1 - row.Bar), GridUnitType.Star) });
            fill.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(colour) });
            bar.Children.Add(fill);
            middle.Children.Add(bar);
        }
        Grid.SetColumn(middle, 1);
        grid.Children.Add(middle);

        if (row.Value.Length > 0)
        {
            var value = new TextBlock
            {
                Text = row.Value, FontFamily = DarkUi.Display, FontSize = 19, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(colour),
                FlowDirection = Summarizer.IsArabic(row.Value) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 4, 0),
            };
            Grid.SetColumn(value, 2);
            grid.Children.Add(value);
        }
        if (row.Button.Length > 0)
        {
            var b = DarkUi.Button(row.Button, () => open(row.Open), minWidth: 48);
            b.Height = 26; b.Margin = new Thickness(8, 0, 0, 0); b.VerticalAlignment = VerticalAlignment.Center; b.Focusable = false;
            Grid.SetColumn(b, 3);
            grid.Children.Add(b);
        }
        return new Border { Child = grid, CornerRadius = new CornerRadius(13), Background = DarkUi.Brush(0x12FFFFFF), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 6) };
    }

    private static void Enter(UIElement e, int order)
    {
        var move = new TranslateTransform(0, 10);
        e.RenderTransform = move;
        e.Opacity = 0;
        var begin = TimeSpan.FromMilliseconds(160 + order * 110);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        e.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { BeginTime = begin });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(320)) { BeginTime = begin, EasingFunction = ease });
    }

    private static readonly FontFamily EmojiFont = new("Segoe UI Emoji");
    /// <summary>An icon-font glyph (private use area) or an emoji.</summary>
    private static bool IsEmoji(string g) => g.Length > 0 && !(g[0] >= '\uE000' && g[0] <= '\uF8FF');

    private static TextBlock Icon(string glyph, double size, Brush ink) => new()
    {
        Text = glyph, FontFamily = IsEmoji(glyph) ? EmojiFont : DarkUi.Icons, FontSize = size, Foreground = ink, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight,
    };

    private static TextBlock Text(string s, double size, Brush ink, FontWeight weight) => new()
    {
        Text = s, FontFamily = Arabic, FontSize = size, Foreground = ink, FontWeight = weight, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static Color Color(uint argb) => System.Windows.Media.Color.FromRgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
}
