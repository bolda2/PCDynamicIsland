using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;

namespace PCDynamicIsland.Views;

internal static class ColorMath
{
    public static void RgbToHsv(Color c, out double h, out double s, out double v)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        v = max; s = max <= 0 ? 0 : d / max;
        if (d <= 0) h = 0;
        else if (max == r) h = 60 * (((g - b) / d) % 6);
        else if (max == g) h = 60 * ((b - r) / d + 2);
        else h = 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
    }

    public static Color HsvToRgb(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        double c = v * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - c, r, g, b;
        switch ((int)(h / 60) % 6)
        {
            case 0: r = c; g = x; b = 0; break;
            case 1: r = x; g = c; b = 0; break;
            case 2: r = 0; g = c; b = x; break;
            case 3: r = 0; g = x; b = c; break;
            case 4: r = x; g = 0; b = c; break;
            default: r = c; g = 0; b = x; break;
        }
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }
}

/// <summary>
/// Graphical colour picker: saturation/brightness square + hue slider, RGB and HEX inputs, live swatch and mini island preview,
/// built-in presets and user favourites (stored in AppSettings.FavoriteColors, max 12; right-click a favourite to remove it).
/// While dragging only the picker itself updates; the accent is saved/applied (smoothly animated by the island) when the user releases.
/// </summary>
public sealed class ColorPickerControl : StackPanel
{
    private const int MaxFavorites = 12;
    private readonly AppSettings _s;
    private double _h, _sat, _val;
    private readonly Grid _sv = new() { Width = 240, Height = 150, Cursor = Cursors.Cross, ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent };
    private readonly Rectangle _hueRect = new();
    private readonly Canvas _thumbLayer = new() { IsHitTestVisible = false };
    private readonly Ellipse _thumb = new() { Width = 14, Height = 14, Stroke = Brushes.White, StrokeThickness = 2, Fill = Brushes.Transparent };
    private readonly System.Windows.Controls.Slider _hue = new() { Minimum = 0, Maximum = 360, Width = 240, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 8) };
    private readonly Border _swatch = new() { Width = 44, Height = 28, CornerRadius = new CornerRadius(8), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
    private readonly Border _previewPill = new() { Width = 130, Height = 28, CornerRadius = new CornerRadius(14), Background = Brushes.Black, BorderThickness = new Thickness(1.5), Margin = new Thickness(10, 0, 0, 0) };
    private readonly Border _previewBar = new() { Height = 4, CornerRadius = new CornerRadius(2), Width = 64 };
    private readonly TextBox _r = Box(46), _g = Box(46), _b = Box(46), _hex = Box(86);
    private readonly WrapPanel _favPanel = new() { Margin = new Thickness(0, 4, 0, 4) };
    private bool _syncing;

    /// <summary>Raised when the user finishes choosing a colour (mouse up, Enter, preset / favourite click).</summary>
    public event Action<Color>? Committed;

    public Color Current => ColorMath.HsvToRgb(_h, _sat, _val);

    private static TextBox Box(double w) => new() { Width = w, Margin = new Thickness(0, 0, 6, 0) };

    public ColorPickerControl(AppSettings s, Color initial)
    {
        _s = s;
        Margin = new Thickness(0, 6, 0, 8);
        ColorMath.RgbToHsv(initial, out _h, out _sat, out _val);

        // saturation (x) / brightness (y) square over the pure hue
        var white = new Rectangle { Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) };
        var black = new Rectangle { Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) };
        _thumbLayer.Children.Add(_thumb);
        _sv.Children.Add(_hueRect); _sv.Children.Add(white); _sv.Children.Add(black); _sv.Children.Add(_thumbLayer);
        _sv.MouseLeftButtonDown += (_, e) => { _sv.CaptureMouse(); FromPointer(e); };
        _sv.MouseMove += (_, e) => { if (_sv.IsMouseCaptured) FromPointer(e); };
        _sv.MouseLeftButtonUp += (_, _) => { if (_sv.IsMouseCaptured) { _sv.ReleaseMouseCapture(); Commit(); } };
        Children.Add(_sv);

        var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        string[] stops = { "#FF0000", "#FFFF00", "#00FF00", "#00FFFF", "#0000FF", "#FF00FF", "#FF0000" };
        for (int i = 0; i < stops.Length; i++) rainbow.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(stops[i]), i / 6.0));
        _hue.Background = rainbow;
        _hue.ValueChanged += (_, _) => { if (_syncing) return; _h = _hue.Value; Refresh(); };
        _hue.PreviewMouseLeftButtonUp += (_, _) => Commit();
        Children.Add(_hue);

        var prev = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        prev.Children.Add(_swatch);
        _previewPill.Child = _previewBar;
        _previewBar.HorizontalAlignment = HorizontalAlignment.Center; _previewBar.VerticalAlignment = VerticalAlignment.Center;
        prev.Children.Add(_previewPill);
        Children.Add(prev);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (label, box) in new[] { ("R", _r), ("G", _g), ("B", _b), ("HEX", _hex) })
        {
            row.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Gray, FontSize = 11 });
            row.Children.Add(box);
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) FromInputs(); };
            box.LostFocus += (_, _) => FromInputs();
        }
        Children.Add(row);

        Children.Add(Caption("Presets"));
        var presets = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
        foreach (var (name, hex) in ThemeService.Presets)
            presets.Children.Add(Dot(hex, name, () => { if (ThemeService.TryParseHex(hex, out var c)) Apply(c); }, null));
        Children.Add(presets);

        Children.Add(Caption("Favourites (right-click to remove)"));
        Children.Add(_favPanel);
        var add = new Button { Content = "★ Save current colour", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 2, 0, 0) };
        add.Click += (_, _) =>
        {
            string hex = ThemeService.ToHex(Current);
            if (!_s.FavoriteColors.Contains(hex, StringComparer.OrdinalIgnoreCase) && _s.FavoriteColors.Count < MaxFavorites)
            { _s.FavoriteColors.Add(hex); _s.Commit(); BuildFavorites(); }
        };
        Children.Add(add);
        BuildFavorites();
        Refresh();
    }

    private static TextBlock Caption(string t) => new() { Text = t, Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 10, 0, 0) };

    private FrameworkElement Dot(string hex, string tip, Action click, Action? remove)
    {
        ThemeService.TryParseHex(hex, out var c);
        var d = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 8, 6), Cursor = Cursors.Hand,
            Background = new SolidColorBrush(c), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), ToolTip = tip };
        d.MouseLeftButtonUp += (_, _) => click();
        if (remove != null) d.MouseRightButtonUp += (_, _) => remove();
        return d;
    }

    private void BuildFavorites()
    {
        _favPanel.Children.Clear();
        foreach (var hex in _s.FavoriteColors.ToArray())
        {
            string h = hex;
            _favPanel.Children.Add(Dot(h, h, () => { if (ThemeService.TryParseHex(h, out var c)) Apply(c); },
                () => { _s.FavoriteColors.Remove(h); _s.Commit(); BuildFavorites(); }));
        }
    }

    /// <summary>Set the colour from outside (e.g. settings reload) without committing.</summary>
    public void SetColor(Color c) { ColorMath.RgbToHsv(c, out var h, out _sat, out _val); if (_sat > 0.001 && _val > 0.001) _h = h; Refresh(); }

    private void Apply(Color c) { SetColor(c); Commit(); }
    private void Commit() => Committed?.Invoke(Current);

    private void FromPointer(MouseEventArgs e)
    {
        var p = e.GetPosition(_sv);
        _sat = Math.Clamp(p.X / _sv.Width, 0, 1);
        _val = 1 - Math.Clamp(p.Y / _sv.Height, 0, 1);
        Refresh();
    }

    private void FromInputs()
    {
        if (_syncing) return;
        Color c;
        if (ThemeService.TryParseHex(_hex.Text, out var hx) && ToHexOf(hx) != ToHexOf(Current)) c = hx;
        else if (byte.TryParse(_r.Text, out var r) && byte.TryParse(_g.Text, out var g) && byte.TryParse(_b.Text, out var b)) c = Color.FromRgb(r, g, b);
        else { Refresh(); return; }                    // invalid input: restore the displayed values
        if (ToHexOf(c) != ToHexOf(Current)) Apply(c); else Refresh();
    }

    private static string ToHexOf(Color c) => ThemeService.ToHex(c);

    private void Refresh()
    {
        _syncing = true;
        var c = Current;
        _hueRect.Fill = new SolidColorBrush(ColorMath.HsvToRgb(_h, 1, 1));
        Canvas.SetLeft(_thumb, _sat * _sv.Width - 7);
        Canvas.SetTop(_thumb, (1 - _val) * _sv.Height - 7);
        _hue.Value = _h;
        var b = new SolidColorBrush(c);
        _swatch.Background = b;
        _previewPill.BorderBrush = b; _previewBar.Background = b;
        _r.Text = c.R.ToString(); _g.Text = c.G.ToString(); _b.Text = c.B.ToString(); _hex.Text = ThemeService.ToHex(c);
        _syncing = false;
    }
}
