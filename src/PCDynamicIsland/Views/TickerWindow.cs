using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;

namespace PCDynamicIsland.Views;

/// <summary>
/// The edge ticker: a slim strip on the bottom (or top) edge of the work area, half its width beside the island or all of it, with one live
/// match at a time ("● 67'  Al Ahly 1 – 0 Zamalek") that turns to the next every few seconds. Pages, not a scroll: it moves for a moment and
/// then rests, so it costs nothing in between. The mouse goes through it (like the island with click-through on); rest it on the strip and it
/// takes a click, which opens the match. A goal lights it gold. It is only up while a match is on.
/// </summary>
public sealed class TickerWindow : Window
{
    private readonly StackPanel _row;
    private readonly TextBlock _status, _homeName, _awayName, _score, _tag;
    private readonly Border _scoreCap;
    private readonly Crest _homeCrest = new(), _awayCrest = new();
    private readonly Border _body;
    private readonly TranslateTransform _move = new();
    private readonly DispatcherTimer _page = new(), _peekTimer = new(), _flashTimer = new();
    private readonly PeekGesture _peek = new();
    private IReadOnlyList<TickerItem> _items = Array.Empty<TickerItem>();
    private int _idx = -1, _flashIdx = -1;
    private IntPtr _hwnd;
    private bool _bottom = true, _half = true, _wanted;
    private int _hz = 1;
    private (int L, int T, int R, int B, double Scale) _area;
    private string _shown = "";

    private static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
    private static readonly SolidColorBrush Gold = Frozen(new SolidColorBrush(Color.FromRgb(0xF5, 0xD0, 0x6B))), Dim = Frozen(new SolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xB2))),
        Red = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A))), Rim = Frozen(new SolidColorBrush(Color.FromArgb(0xC8, 0xB9, 0x9A, 0x55))),
        CapBg = Frozen(new SolidColorBrush(Color.FromArgb(0x26, 0xF5, 0xD0, 0x6B))), CapHot = Frozen(new SolidColorBrush(Color.FromArgb(0x55, 0xF5, 0xD0, 0x6B))), CapRim = Frozen(new SolidColorBrush(Color.FromArgb(0x55, 0xF5, 0xD0, 0x6B))),
        Badge = Frozen(new SolidColorBrush(Color.FromArgb(0xEB, 0xFF, 0xFF, 0xFF)));

    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public event Action<string>? MatchClicked;
    public TimeSpan PageEvery { get; set; } = TimeSpan.FromSeconds(4);

    public TickerWindow()
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true; Focusable = false;
        WindowStartupLocation = WindowStartupLocation.Manual; Left = -3000; Top = -3000; Width = 400; Height = 26;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextBlock Txt(double size, FontWeight w, Brush ink) => new() { FontFamily = Display, FontSize = size, FontWeight = w, Foreground = ink, VerticalAlignment = VerticalAlignment.Center };
        _status = Txt(11.5, FontWeights.Normal, Dim); _status.Margin = new Thickness(0, 0, 11, 0);
        _homeName = Txt(12.5, FontWeights.Normal, Brushes.White); _homeName.Margin = new Thickness(6, 0, 0, 0);
        _awayName = Txt(12.5, FontWeights.Normal, Brushes.White); _awayName.Margin = new Thickness(0, 0, 6, 0);
        _score = Txt(12.5, FontWeights.SemiBold, Gold);
        _tag = Txt(11.5, FontWeights.SemiBold, Gold); _tag.Margin = new Thickness(10, 0, 0, 0);
        // the score sits in a small gold-edged capsule between the two crests
        _scoreCap = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 1, 8, 2), Margin = new Thickness(9, 0, 9, 0), Child = _score, BorderThickness = new Thickness(1), Background = CapBg, BorderBrush = CapRim };
        _row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, RenderTransform = _move };
        foreach (UIElement e in new UIElement[] { _status, _homeCrest, _homeName, _scoreCap, _awayName, _awayCrest, _tag }) _row.Children.Add(e);
        _body = new Border { Background = new SolidColorBrush(Color.FromArgb(0xEE, 0, 0, 0)), BorderBrush = Rim, Child = _row, Padding = new Thickness(14, 0, 14, 0), Cursor = System.Windows.Input.Cursors.Hand };
        Content = _body;
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.AddExStyle(_hwnd, NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TRANSPARENT);
        };
        _body.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (_idx >= 0 && _idx < _items.Count) MatchClicked?.Invoke(_items[_idx].Id); };
        _page.Tick += (_, _) => Turn();
        _flashTimer.Tick += (_, _) => { _flashTimer.Stop(); _flashIdx = -1; _body.Background = new SolidColorBrush(Color.FromArgb(0xEE, 0, 0, 0)); Render(_idx, false); };
        _peekTimer.Interval = TimeSpan.FromMilliseconds(150);
        _peekTimer.Tick += (_, _) => PeekTick();
    }

    /// <summary>Where it goes: the bottom or top edge, all of it or half the width. Half takes the side the island is not on (<paramref name="hz"/>: +1 the
    /// island is on the right, -1 on the left), so the two never sit on each other; for a centred island it takes the right half from beside it.</summary>
    public void Configure(bool bottom, bool half, int hz, (int L, int T, int R, int B, double Scale) area)
    {
        bool moved = bottom != _bottom || half != _half || hz != _hz || area != _area;
        _bottom = bottom; _half = half; _hz = hz; _area = area;
        double r = 12;
        int side = !half ? 0 : hz > 0 ? -1 : 1;                      // -1: the strip sits at the left edge, +1: at the right edge; the inner end is rounded
        double tl = side >= 0 && half ? r : 0, tr = side <= 0 && half ? r : 0;
        _body.CornerRadius = half ? (bottom ? new CornerRadius(tl, tr, 0, 0) : new CornerRadius(0, 0, tr, tl)) : new CornerRadius(0);
        _body.BorderThickness = new Thickness(half && side > 0 ? 1 : 0, bottom ? 1 : 0, half && side < 0 ? 1 : 0, bottom ? 0 : 1);
        if (moved && IsVisible) Place();
    }

    /// <summary>The matches to show; an empty list takes the strip down.</summary>
    public void SetItems(IReadOnlyList<TickerItem> items)
    {
        _items = items;
        if (items.Count == 0) { HideTicker(); return; }
        _wanted = true;
        if (!IsVisible) { Show(); Place(); }
        if (_idx < 0 || _idx >= items.Count) _idx = 0;
        Render(_idx, false);
        _page.Interval = PageEvery;
        if (items.Count > 1) { if (!_page.IsEnabled) _page.Start(); } else _page.Stop();
        if (!_peekTimer.IsEnabled) _peekTimer.Start();
    }

    public void HideTicker()
    {
        _wanted = false;
        _page.Stop(); _peekTimer.Stop(); _flashTimer.Stop();
        if (_peek.Open) EndPeek();
        if (IsVisible) Hide();
        _shown = "";
    }

    /// <summary>A goal (or a red card) in this match: the strip goes to it and lights up for a few seconds.</summary>
    public void Flash(string id, string label)
    {
        int i = -1;
        for (int k = 0; k < _items.Count; k++) if (_items[k].Id == id) { i = k; break; }
        if (i < 0 || !IsVisible) return;
        _flashIdx = i; _idx = i;
        _body.Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x3A, 0x2E, 0x0C));
        Render(i, true, label);
        _flashTimer.Stop(); _flashTimer.Interval = TimeSpan.FromSeconds(6); _flashTimer.Start();
        _page.Stop(); if (_items.Count > 1) _page.Start();                  // the turn restarts: the goal gets its whole time
    }

    private void Turn()
    {
        if (_items.Count <= 1 || _peek.Open || _flashIdx >= 0) return;
        _idx = TickerLogic.Next(_idx, _items.Count);
        Render(_idx, true);
    }

    private void Render(int i, bool animate, string tag = "")
    {
        if (i < 0 || i >= _items.Count) return;
        var t = _items[i];
        var (home, away) = TickerLogic.Names(t, _half ? 30 : 60);
        string key = $"{t.Id}|{t.Status}|{t.HomeScore}|{t.AwayScore}|{tag}|{home}|{(i == _flashIdx)}";
        if (key == _shown && !animate) return;
        _shown = key;
        void Fill()
        {
            _status.Inlines.Clear();
            if (t.Live) _status.Inlines.Add(new System.Windows.Documents.Run("\u25CF ") { Foreground = Red });
            _status.Inlines.Add(new System.Windows.Documents.Run(t.Status));
            _homeName.Text = home; _awayName.Text = away;
            _homeName.FontWeight = _awayName.FontWeight = t.Mine ? FontWeights.SemiBold : FontWeights.Normal;
            _score.Text = t.HasScore ? $"{t.HomeScore} \u2013 {t.AwayScore}" : "\u00D7";
            _score.Foreground = t.HasScore ? Gold : Dim;
            _scoreCap.Background = i == _flashIdx ? CapHot : CapBg;
            _tag.Text = tag; _tag.Visibility = tag.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            _homeCrest.Set(t.HomeId, t.HomeArgb); _awayCrest.Set(t.AwayId, t.AwayArgb);
        }
        if (!animate || !IsVisible || !SystemParameters.ClientAreaAnimation) { Fill(); _row.Opacity = 1; _move.Y = 0; return; }
        var outA = new DoubleAnimation(0, TimeSpan.FromMilliseconds(130)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        outA.Completed += (_, _) =>
        {
            Fill();
            _move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(_bottom ? 7 : -7, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            _row.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)));
        };
        _row.BeginAnimation(OpacityProperty, outA);
    }

    /// <summary>A team's crest (a dot in its colour until the picture arrives; a light badge behind a dark crest so it shows on black).</summary>
    private sealed class Crest : Border
    {
        private readonly Image _img = new() { Width = 15, Height = 15, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
        private readonly System.Windows.Shapes.Ellipse _dot = new() { Width = 9, Height = 9, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        private string _id = "";

        public Crest()
        {
            Width = 19; Height = 19; CornerRadius = new CornerRadius(9.5); VerticalAlignment = VerticalAlignment.Center;
            var g = new Grid(); g.Children.Add(_dot); g.Children.Add(_img);
            Child = g;
            RenderOptions.SetBitmapScalingMode(_img, BitmapScalingMode.HighQuality);
        }

        public void Set(string id, uint argb)
        {
            _id = id; _img.Source = null; _img.Visibility = Visibility.Collapsed; Background = Brushes.Transparent;
            _dot.Fill = new SolidColorBrush(Color.FromRgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)); _dot.Visibility = Visibility.Visible;
            if (id.Length == 0) return;
            var task = FootballImages.LogoAsync(id);
            void Apply(System.Windows.Media.Imaging.BitmapSource? bmp)
            {
                if (bmp == null || _id != id) return;
                _img.Source = bmp; _img.Visibility = Visibility.Visible; _dot.Visibility = Visibility.Collapsed;
                Background = FootballImages.IsDarkCrest(bmp) ? Badge : Brushes.Transparent;
            }
            if (task.IsCompletedSuccessfully) Apply(task.Result);
            else task.ContinueWith(x => Dispatcher.BeginInvoke(new Action(() => Apply(x.IsCompletedSuccessfully ? x.Result : null))), System.Threading.Tasks.TaskScheduler.Default);
        }
    }

    /// <summary>Into its place on the edge of the work area (pixels, so it is exact on any scaling).</summary>
    public void Place()
    {
        if (_hwnd == IntPtr.Zero || _area.R <= _area.L) return;
        int full = _area.R - _area.L, h = (int)Math.Round(26 * _area.Scale), w = full, x = _area.L;
        if (_half)
        {
            if (_hz > 0) w = full / 2;                                                       // the island is on the right: the left half
            else if (_hz < 0) { w = full / 2; x = _area.R - w; }                             // on the left: the right half
            else { x = _area.L + full / 2 + (int)(200 * _area.Scale); w = _area.R - x; }     // in the middle: the right part, clear of it
        }
        int y = _bottom ? _area.B - h : _area.T;
        NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_TOPMOST, x, y, w, h, NativeMethods.SWP_NOACTIVATE);
    }

    // the mouse goes through the strip; resting it there for a moment makes the strip take clicks
    private void PeekTick()
    {
        if (!IsVisible || _hwnd == IntPtr.Zero) return;
        var (x, y) = NativeMethods.CursorPos();
        var a = _body.PointToScreen(new Point(0, 0)); var b = _body.PointToScreen(new Point(_body.ActualWidth, _body.ActualHeight));
        bool over = x >= Math.Min(a.X, b.X) && x <= Math.Max(a.X, b.X) && y >= Math.Min(a.Y, b.Y) - 2 && y <= Math.Max(a.Y, b.Y) + 2;
        bool button = NativeMethods.KeyDown(0x01) || NativeMethods.KeyDown(0x02);
        switch (_peek.Tick(DateTime.UtcNow, over, x, y, button))
        {
            case PeekGesture.Step.Open: NativeMethods.SetClickThrough(_hwnd, false); break;
            case PeekGesture.Step.Close: EndPeek(); break;
        }
    }

    private void EndPeek() { _peek.Reset(); if (_hwnd != IntPtr.Zero) NativeMethods.SetClickThrough(_hwnd, true); }
}
