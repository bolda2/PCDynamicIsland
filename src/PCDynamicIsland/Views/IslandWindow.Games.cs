using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PCDynamicIsland.Views;

/// <summary>A game in the island's row: its name, its picture, and whether the picture is a cover (fills the tile) or an icon.</summary>
public sealed record GameTile(string Name, ImageSource? Art, bool Cover);

/// <summary>The games on this PC, in a row under the player when the island is open: one click starts one.</summary>
public partial class IslandWindow
{
    private const double MediaHeight = 148, GamesHeight = 52;
    private IReadOnlyList<GameTile> _gameTiles = Array.Empty<GameTile>();

    public event Action<string>? GameClicked;
    public event Action? AllGamesClicked;

    private bool GamesStripOn => _s.GamesInIsland && _gameTiles.Count > 0;

    private double OpenMediaHeight => MediaHeight + (GamesStripOn ? GamesHeight : 0);

    public void SetGames(IReadOnlyList<GameTile> games)
    {
        _gameTiles = games;
        BuildGamesRow();
    }

    private void BuildGamesRow()
    {
        GamesStrip.Children.Clear();
        if (GamesStripOn)
        {
            foreach (var g in _gameTiles.Take(6)) GamesStrip.Children.Add(Tile(g.Name, Face(g), () => GameClicked?.Invoke(g.Name)));
            var all = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16, Foreground = DarkUi.Soft, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            GamesStrip.Children.Add(Tile("كل الألعاب (Ctrl+Alt+G)", all, () => AllGamesClicked?.Invoke()));
        }
        GamesRow.Visibility = GamesStripOn ? Visibility.Visible : Visibility.Collapsed;
        MediaPanel.Height = OpenMediaHeight;
        MediaBody.Margin = new Thickness(18, 14, 18, 8 + (GamesStripOn ? GamesHeight : 0));
        if (_mode == IslandMode.Media) Transition(IslandMode.Media);
    }

    private static UIElement Face(GameTile g)
    {
        if (g.Art != null)
        {
            var picture = new ImageBrush(g.Art) { Stretch = g.Cover ? Stretch.UniformToFill : Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            return new Border { CornerRadius = new CornerRadius(9), Background = picture, Margin = new Thickness(g.Cover ? 0 : 4) };
        }
        // no picture: the first letters of the name
        string letters = string.Concat(g.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => w[0]));
        return new TextBlock { Text = letters.ToUpperInvariant(), FontSize = 13, FontWeight = FontWeights.Bold, Foreground = DarkUi.GoldInk, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>A square button that lifts a little and gets a gold edge under the mouse.</summary>
    private Button Tile(string tip, UIElement face, Action click)
    {
        var edge = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
        var scale = new ScaleTransform(1, 1);
        var frame = new Border
        {
            Width = 38, Height = 38, CornerRadius = new CornerRadius(10), Background = DarkUi.Brush(0xB314110D), BorderBrush = edge, BorderThickness = new Thickness(1.2),
            Child = face, RenderTransform = scale, RenderTransformOrigin = new Point(0.5, 0.5),
        };
        var template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        var button = new Button { Content = frame, Template = template, Margin = new Thickness(4, 0, 4, 0), Cursor = Cursors.Hand, ToolTip = tip, Focusable = false };
        void Lift(bool up)
        {
            edge.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(up ? Color.FromRgb(0xF2, 0xCE, 0x6B) : Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF), TimeSpan.FromMilliseconds(140)));
            var to = new DoubleAnimation(up ? 1.12 : 1, TimeSpan.FromMilliseconds(140)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, to);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, to);
        }
        button.MouseEnter += (_, _) => Lift(true);
        button.MouseLeave += (_, _) => Lift(false);
        button.Click += (_, _) => click();
        return button;
    }
}
