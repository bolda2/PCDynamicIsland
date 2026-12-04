using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The control center inside the island, like the phone's: four round tiles (Wi-Fi, Bluetooth, Focus, Quiet) that light up in the
/// accent colour, and two thick sliders (volume, brightness) you drag or scroll. Raises <see cref="Action"/> for every change.
/// </summary>
public sealed class ControlCenterView : Grid
{
    public const double W = 348, H = 214;
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private readonly (Border Disc, TextBlock Glyph, TextBlock Label, string Id)[] _tiles;
    private readonly PillSlider _volume, _bright;
    private Brush _accent = Brushes.DeepSkyBlue;
    private ControlState? _state;

    /// <summary>("wifi" | "bluetooth" | "focus" | "quiet" | "mute", 0) or ("volume" | "brightness", 0..1).</summary>
    public event Action<string, double>? Action;

    public ControlCenterView()
    {
        Width = W; Height = H;
        HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Top;
        var root = new StackPanel { Margin = new Thickness(18, 16, 18, 14) };
        var tiles = new UniformGrid4();
        _tiles = new[]
        {
            Tile("wifi", "", "Wi-Fi"), Tile("bluetooth", "", "Bluetooth"),
            Tile("focus", "", "Focus"), Tile("quiet", "", "Quiet"),
        };
        foreach (var t in _tiles) tiles.Add(t.Disc.Parent as FrameworkElement ?? t.Disc);
        root.Children.Add(tiles.Panel);
        _volume = new PillSlider("") { Margin = new Thickness(0, 14, 0, 0) };
        _volume.ValueChanged += v => Action?.Invoke("volume", v);
        _volume.IconClicked += () => Action?.Invoke("mute", 0);
        _bright = new PillSlider("") { Margin = new Thickness(0, 10, 0, 0) };
        _bright.ValueChanged += v => Action?.Invoke("brightness", v);
        root.Children.Add(_volume); root.Children.Add(_bright);
        Children.Add(root);
    }

    /// <summary>Four equal columns.</summary>
    private sealed class UniformGrid4
    {
        public readonly Grid Panel = new();
        private int _n;
        public UniformGrid4() { for (int i = 0; i < 4; i++) Panel.ColumnDefinitions.Add(new ColumnDefinition()); }
        public void Add(FrameworkElement e) { Grid.SetColumn(e, _n++); Panel.Children.Add(e); }
    }

    private (Border, TextBlock, TextBlock, string) Tile(string id, string glyph, string label)
    {
        var g = new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 18, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var disc = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(26), Background = new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)), Child = g, Cursor = Cursors.Hand,
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1) };
        var l = new TextBlock { Text = label, FontSize = 10.5, Foreground = new SolidColorBrush(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 74 };
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(disc); stack.Children.Add(l);
        disc.MouseLeftButtonDown += (_, e) => { e.Handled = true; Squish(disc, 0.9); };
        disc.MouseLeftButtonUp += (_, e) => { e.Handled = true; Squish(disc, 1); Action?.Invoke(id, 0); };
        disc.MouseLeave += (_, _) => Squish(disc, 1);
        return (disc, g, l, id);
    }

    private static void Squish(Border b, double to)
    {
        var st = (ScaleTransform)b.RenderTransform;
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(to < 1 ? 90 : 380)) { EasingFunction = to < 1 ? new QuadraticEase() : new ElasticEase { Oscillations = 1, Springiness = 5 } };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, a); st.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    public void SetAccent(Brush accent) { _accent = accent; if (_state != null) Set(_state); _volume.Fill = Brushes.White; _bright.Fill = Brushes.White; }

    public void Set(ControlState s)
    {
        _state = s;
        void T(int i, bool? on, string label)
        {
            var (disc, glyph, lab, _) = _tiles[i];
            disc.Background = on == true ? _accent : new SolidColorBrush(Color.FromArgb(on == null ? (byte)0x14 : (byte)0x2E, 0xFF, 0xFF, 0xFF));
            glyph.Opacity = on == null ? 0.35 : 1;
            lab.Text = label;
        }
        T(0, s.Wifi, ControlCenter.RadioLabel(s.Wifi, s.Network, "Wi-Fi"));
        T(1, s.Bluetooth, ControlCenter.RadioLabel(s.Bluetooth, "", "Bluetooth"));
        T(2, s.FocusRunning, s.FocusRunning && s.FocusText.Length > 0 ? s.FocusText : "Focus");
        T(3, s.Quiet, s.Quiet ? "Quiet on" : "Quiet");
        _volume.Glyph = ControlCenter.VolumeGlyph(s.Volume, s.Muted);
        _volume.SetValue(s.Muted ? 0 : s.Volume, s.Muted ? "Muted" : null);
        _bright.IsEnabled = s.Brightness != null;
        _bright.SetValue(s.Brightness is { } b ? b / 100.0 : 0, s.Brightness == null ? "Brightness not adjustable on this screen" : null);
    }

    /// <summary>Content entrance: tiles pop in one after another, the sliders slide up.</summary>
    public void PlayEntrance()
    {
        for (int i = 0; i < _tiles.Length; i++)
        {
            var d = _tiles[i].Disc; var st = (ScaleTransform)d.RenderTransform;
            var a = new DoubleAnimation(0.4, 1, TimeSpan.FromMilliseconds(420)) { BeginTime = TimeSpan.FromMilliseconds(120 + i * 50), EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 } };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, a); st.BeginAnimation(ScaleTransform.ScaleYProperty, a);
            d.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)) { BeginTime = TimeSpan.FromMilliseconds(120 + i * 50) });
        }
        int k = 0;
        foreach (var sl in new[] { _volume, _bright })
        {
            var tr = new TranslateTransform(0, 14); sl.RenderTransform = tr;
            tr.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(380)) { BeginTime = TimeSpan.FromMilliseconds(300 + k * 60), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            sl.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(280)) { BeginTime = TimeSpan.FromMilliseconds(300 + k++ * 60) });
        }
    }
}

/// <summary>A thick rounded slider like the phone's control center: the fill grows from the left, the icon sits inside, the value
/// shows on the right. Drag, click or scroll; the icon itself is a button (mute).</summary>
public sealed class PillSlider : FrameworkElement
{
    private double _value;
    private string? _note;
    private bool _dragging;
    private readonly Typeface _icon = new(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private readonly Typeface _text = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Brush Track = Frozen(new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush Dark = Frozen(new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)));
    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public string Glyph { get; set; }
    public Brush Fill { get; set; } = Brushes.White;
    public event Action<double>? ValueChanged;
    public event Action? IconClicked;

    public PillSlider(string glyph)
    {
        Glyph = glyph; Height = 38; Cursor = Cursors.Hand;
        IsEnabledChanged += (_, _) => { Opacity = IsEnabled ? 1 : 0.45; InvalidateVisual(); };
    }

    public void SetValue(double v, string? note)
    {
        if (_dragging) return;
        _note = note;
        double to = Math.Clamp(v, 0, 1);
        if (Math.Abs(to - _value) < 0.0005) { InvalidateVisual(); return; }
        _value = to; InvalidateVisual();
    }

    private double FromX(double x) => Math.Clamp((x - 2) / Math.Max(1, ActualWidth - 4), 0, 1);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!IsEnabled) return;
        var p = e.GetPosition(this);
        if (p.X < 40 && IconClicked != null) { IconClicked(); return; }
        _dragging = true; CaptureMouse();
        Set(FromX(p.X));
    }

    protected override void OnMouseMove(MouseEventArgs e) { if (_dragging) Set(FromX(e.GetPosition(this).X)); }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!_dragging) return;
        _dragging = false; ReleaseMouseCapture();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (IsEnabled) Set(ControlCenter.Wheel(_value, e.Delta));
    }

    private void Set(double v)
    {
        if (Math.Abs(v - _value) < 0.004) return;
        _value = v; _note = null; InvalidateVisual();
        ValueChanged?.Invoke(v);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; if (w <= 0) return;
        double r = h / 2;
        dc.DrawRoundedRectangle(Track, null, new Rect(0, 0, w, h), r, r);
        double fw = Math.Max(h, _value * w);
        if (_value > 0.001)
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), r, r));
            dc.DrawRoundedRectangle(Fill, null, new Rect(0, 0, fw, h), r, r);
            dc.Pop();
        }
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        // the icon and the percentage are dark where the white fill is under them and white elsewhere, split exactly at the
        // fill's edge, so they read at every level (a label half on the fill flips colour half way, like on a phone)
        double edge = _value > 0.001 ? fw : 0;
        void Split(string text, Typeface face, double size, Point at)
        {
            var white = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, Brushes.White, dpi);
            var dark = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, Dark, dpi);
            if (at.X == double.MinValue) at = new Point(w - white.Width - 14, (h - white.Height) / 2);
            else at = new Point(at.X, (h - white.Height) / 2);
            if (edge > at.X) { dc.PushClip(new RectangleGeometry(new Rect(0, 0, edge, h))); dc.DrawText(dark, at); dc.Pop(); }
            if (edge < at.X + white.Width) { dc.PushClip(new RectangleGeometry(new Rect(edge, 0, Math.Max(0, w - edge), h))); dc.DrawText(white, at); dc.Pop(); }
        }
        Split(Glyph, _icon, 15, new Point(14, 0));
        Split(_note ?? $"{Math.Round(_value * 100)}%", _text, _note != null ? 11 : 12.5, new Point(double.MinValue, 0));
    }
}
