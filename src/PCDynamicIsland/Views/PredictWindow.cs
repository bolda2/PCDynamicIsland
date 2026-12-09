using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// Guess the score: a small dark capsule just above (or below) the island with both teams and two big numbers. Click the arrows,
/// scroll on a number or use the keyboard (digits fill home then away, ← → pick a side, ↑ ↓ change it); Enter saves, Esc closes.
/// </summary>
public sealed class PredictWindow : Window
{
    private readonly int[] _goals = new int[2];
    private readonly TextBlock[] _nums = new TextBlock[2];
    private readonly Border[] _boxes = new Border[2];
    private int _side;
    private bool _closing;
    private readonly Color _homeC, _awayC;

    /// <summary>The guess (home, away) when saved.</summary>
    public event Action<int, int>? Saved;

    private static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public PredictWindow(FootballMatch m, Prediction? current, Rect islandScreenDips, bool islandAtBottom, Rect workDips = default, int horizontal = 0)
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        _homeC = Lift(m.HomeArgb); _awayC = Lift(m.AwayArgb);
        _goals[0] = current?.HomeGoals ?? 1; _goals[1] = current?.AwayGoals ?? 0;

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(Team(m.HomeTag, _homeC, true));
        row.Children.Add(Number(0));
        row.Children.Add(new TextBlock { Text = ":", FontFamily = Display, FontSize = 26, FontWeight = FontWeights.Bold, Margin = new Thickness(8, -4, 8, 0),
            Foreground = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(Number(1));
        row.Children.Add(Team(m.AwayTag, _awayC, false));
        var save = new Button
        {
            Content = new TextBlock { Text = "", FontFamily = Icons, FontSize = 15, Foreground = Brushes.Black },
            Width = 38, Height = 38, Margin = new Thickness(14, 0, 0, 0), Cursor = Cursors.Hand, ToolTip = "Save (Enter)",
            Template = RoundTemplate(Color.FromRgb(0x30, 0xD1, 0x58))
        };
        save.Click += (_, _) => Commit();
        row.Children.Add(save);

        var hint = new TextBlock
        {
            Text = "Exact score 3 pts · right winner and margin 2 · right winner 1", FontSize = 11, Margin = new Thickness(0, 8, 0, 0),
            Foreground = new SolidColorBrush(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Center,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI")
        };
        var title = new TextBlock
        {
            Text = $"Your guess · {m.Home} v {m.Away}", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8),
            Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Center, FontFamily = Display
        };
        var stack = new StackPanel(); stack.Children.Add(title); stack.Children.Add(row); stack.Children.Add(hint);
        var pill = new Border
        {
            Child = stack, CornerRadius = new CornerRadius(26), Padding = new Thickness(20, 12, 16, 12), Margin = new Thickness(12),
            Background = new LinearGradientBrush(Color.FromArgb(0xF7, 0x22, 0x22, 0x29), Color.FromArgb(0xF7, 0x0C, 0x0C, 0x10), 90),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 0, Opacity = 0.6, Color = Colors.Black },
            RenderTransformOrigin = new Point(horizontal < 0 ? 0.15 : horizontal > 0 ? 0.85 : 0.5, islandAtBottom ? 1 : 0), RenderTransform = new ScaleTransform(0.9, 0.9), Opacity = 0
        };
        Content = pill;

        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => Dismiss();
        Loaded += (_, _) =>
        {
            var r = islandScreenDips;
            (Left, Top) = Core.IslandPlacement.Popup(r.Left, r.Top, r.Right, r.Bottom, ActualWidth, ActualHeight, workDips.Left, workDips.Top, workDips.Right, workDips.Bottom,
                islandAtBottom, horizontal == 0 ? 0 : horizontal, 4, horizontal == 0 ? 0 : 10);
            var ease = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut };
            pill.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
            var st = (ScaleTransform)pill.RenderTransform;
            st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
            st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
            Activate(); Focus();
            Select(0);
        };
    }

    private static Color Lift(uint argb)
    {
        var c = Color.FromRgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        double lum = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
        return lum < 0.16 ? Color.FromRgb((byte)(c.R + (255 - c.R) * 0.45), (byte)(c.G + (255 - c.G) * 0.45), (byte)(c.B + (255 - c.B) * 0.45)) : c;
    }

    private static UIElement Team(string tag, Color c, bool home)
    {
        var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center,
            Margin = home ? new Thickness(0, 0, 8, 0) : new Thickness(8, 0, 0, 0) };
        var t = new TextBlock { Text = tag, FontFamily = Display, FontSize = 17, FontWeight = FontWeights.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = home ? new Thickness(0, 0, 14, 0) : new Thickness(14, 0, 0, 0), MinWidth = 58 };
        if (home) { sp.Children.Add(dot); sp.Children.Add(t); } else { sp.Children.Add(t); sp.Children.Add(dot); }
        return sp;
    }

    private UIElement Number(int side)
    {
        Button Arrow(string glyph, int delta) => MakeArrow(glyph, () => { Select(side); Change(delta); });
        _nums[side] = new TextBlock { FontFamily = Display, FontSize = 30, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
        _boxes[side] = new Border { Width = 50, Height = 46, CornerRadius = new CornerRadius(12), Child = _nums[side], Cursor = Cursors.Hand,
            BorderThickness = new Thickness(1.5), Background = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)) };
        _boxes[side].MouseLeftButtonDown += (_, _) => Select(side);
        _boxes[side].MouseWheel += (_, e) => { Select(side); Change(e.Delta > 0 ? 1 : -1); };
        var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        col.Children.Add(Arrow("", +1)); col.Children.Add(_boxes[side]); col.Children.Add(Arrow("", -1));
        Show(side);
        return col;
    }

    private static Button MakeArrow(string glyph, Action click)
    {
        var b = new Button
        {
            Content = new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 10, Foreground = new SolidColorBrush(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF)) },
            Height = 16, Cursor = Cursors.Hand, Focusable = false, Template = RoundTemplate(Colors.Transparent)
        };
        b.Click += (_, _) => click();
        return b;
    }

    private static ControlTemplate RoundTemplate(Color bg)
    {
        var t = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new SolidColorBrush(bg));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(19));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(cp);
        t.VisualTree = border;
        return t;
    }

    private void Select(int side)
    {
        _side = side;
        for (int i = 0; i < 2; i++)
            _boxes[i].BorderBrush = new SolidColorBrush(i == side ? (i == 0 ? _homeC : _awayC) : Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
    }

    private void Change(int delta) { _goals[_side] = Math.Clamp(_goals[_side] + delta, 0, 20); Show(_side); }

    private void Show(int side)
    {
        _nums[side].Text = _goals[side].ToString(System.Globalization.CultureInfo.InvariantCulture);
        // a little bounce on every change
        var st = new ScaleTransform(1.18, 1.18); _nums[side].RenderTransformOrigin = new Point(0.5, 0.5); _nums[side].RenderTransform = st;
        var a = new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, a); st.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        int digit = e.Key is >= Key.D0 and <= Key.D9 ? e.Key - Key.D0 : e.Key is >= Key.NumPad0 and <= Key.NumPad9 ? e.Key - Key.NumPad0 : -1;
        if (digit >= 0)
        {
            // "21" = 2 home, 1 away
            _goals[_side] = digit; Show(_side);
            if (_side == 0) Select(1);
            e.Handled = true; return;
        }
        switch (e.Key)
        {
            case Key.Left: Select(0); break;
            case Key.Right: case Key.Tab: Select(_side == 0 ? 1 : 0); break;
            case Key.Up: Change(+1); break;
            case Key.Down: Change(-1); break;
            case Key.Enter: Commit(); break;
            case Key.Escape: Dismiss(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Commit()
    {
        if (_closing) return;
        Saved?.Invoke(_goals[0], _goals[1]);
        Dismiss();
    }

    private void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        var anim = new DoubleAnimation(0, TimeSpan.FromMilliseconds(120));
        anim.Completed += (_, _) => Close();
        ((FrameworkElement)Content).BeginAnimation(OpacityProperty, anim);
    }
}
