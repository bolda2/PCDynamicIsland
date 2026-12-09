using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PCDynamicIsland.Views;

/// <summary>
/// Ctrl+Alt+N: a small dark field that rises just above the island. "10m stretch" or "18:30 call mum" becomes a reminder,
/// anything else is kept as a note. Enter sends, Esc or clicking elsewhere closes. It is the only island window that takes the keyboard.
/// </summary>
public sealed class QuickInputWindow : Window
{
    private readonly TextBox _box;
    private readonly TextBlock _hint;
    private bool _closing;

    /// <summary>The text typed (trimmed, never empty) when Enter is pressed.</summary>
    public event Action<string>? Submitted;

    public QuickInputWindow(Rect islandScreenDips, bool islandAtBottom, Rect workDips = default, int horizontal = 1)
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;

        _box = new TextBox
        {
            Width = 300, FontSize = 14, Foreground = Brushes.White, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            CaretBrush = new SolidColorBrush(Color.FromRgb(0x5A, 0xC8, 0xFA)), VerticalContentAlignment = VerticalAlignment.Center,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), Margin = new Thickness(0)
        };
        _hint = new TextBlock
        {
            Text = "10m stretch  ·  18:30 call mum  ·  or just a note", Foreground = new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)),
            FontSize = 13.5, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, FontFamily = _box.FontFamily
        };
        var icon = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 15,
            Foreground = new SolidColorBrush(Color.FromRgb(0x5A, 0xC8, 0xFA)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        var field = new Grid(); field.Children.Add(_hint); field.Children.Add(_box);
        var row = new StackPanel { Orientation = Orientation.Horizontal }; row.Children.Add(icon); row.Children.Add(field);
        var pill = new Border
        {
            Child = row, Background = new SolidColorBrush(Color.FromArgb(0xF5, 0x0C, 0x0C, 0x0E)), CornerRadius = new CornerRadius(20),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0x5A, 0xC8, 0xFA)), BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 10, 16, 10), Margin = new Thickness(10),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 0, Opacity = 0.55, Color = Colors.Black },
            RenderTransformOrigin = new Point(horizontal < 0 ? 0.1 : horizontal > 0 ? 0.9 : 0.5, islandAtBottom ? 1 : 0), RenderTransform = new ScaleTransform(0.92, 0.92), Opacity = 0
        };
        Content = pill;

        _box.TextChanged += (_, _) => _hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                string t = _box.Text.Trim();
                if (t.Length > 0) Submitted?.Invoke(t);
                Dismiss();
            }
        };
        Deactivated += (_, _) => Dismiss();
        Loaded += (_, _) =>
        {
            // line up with the island's own edge (or its middle) and sit on its open side: above a bottom island, below a top one
            var r = islandScreenDips;
            (Left, Top) = Core.IslandPlacement.Popup(r.Left, r.Top, r.Right, r.Bottom, ActualWidth, ActualHeight, workDips.Left, workDips.Top, workDips.Right, workDips.Bottom,
                islandAtBottom, horizontal, -6, 10);
            var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
            var st = (ScaleTransform)pill.RenderTransform;
            st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
            st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
            pill.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
            Activate(); _box.Focus(); Keyboard.Focus(_box);
        };
    }

    private void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        try { Close(); } catch (InvalidOperationException) { }
    }
}
