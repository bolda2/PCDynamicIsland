using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;

namespace PCDynamicIsland.Views;

/// <summary>
/// A card that lives on the desktop (below every app window) in the Settings theme: the time and date, the song playing (with
/// prev / play / next and its progress), the weather, and the match that matters (live score with crests, or your next kick-off).
/// Drag it anywhere; right-click for lock / hide. Sections without anything to show fold away.
/// </summary>
public sealed class DesktopWidget : Window
{
    private readonly AppSettings _s;
    private readonly IMediaControl _media;
    private UiPalette _p = UiThemes.Ember;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private MediaInfo _info = MediaInfo.Idle;
    private WeatherSnapshot? _weather;
    private FootballMatch? _match;
    private string _matchStatus = "";
    private IntPtr _hwnd;

    // parts
    private readonly Border _card = new();
    private readonly TextBlock _time = new(), _date = new(), _greet = new();
    private readonly Border _musicBox = new(), _art = new(), _barFill = new(), _barTrack = new();
    private readonly TextBlock _title = new(), _artist = new(), _playGlyph = new();
    private readonly Grid _bar = new() { Height = 4, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Border _weatherBox = new();
    private readonly Image _wxIcon = new() { Width = 38, Height = 38 };
    private readonly TextBlock _wxEmoji = new(), _wxTemp = new(), _wxText = new(), _wxPlace = new();
    private readonly Border _matchBox = new();
    private readonly Image _homeCrest = new() { Width = 22, Height = 22 }, _awayCrest = new() { Width = 22, Height = 22 };
    private readonly TextBlock _homeTag = new(), _awayTag = new(), _score = new(), _mStatus = new(), _league = new();
    private readonly System.Windows.Shapes.Ellipse _liveDot = new() { Width = 7, Height = 7, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    private string _crestKey = "";

    public Action? OpenFootball { get; set; }
    public Action? HideRequested { get; set; }

    [DllImport("user32.dll")] private static extern IntPtr FindWindow(string cls, string? name);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    public DesktopWidget(AppSettings s, IMediaControl media)
    {
        _s = s; _media = media;
        Title = "PC Dynamic Island widget";
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; Topmost = false; ResizeMode = ResizeMode.NoResize; ShowActivated = false;
        Width = 336; SizeToContent = SizeToContent.Height;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        Content = Build();
        SourceInitialized += (_, _) => { _hwnd = new WindowInteropHelper(this).Handle; StayOnDesktop(); };
        Activated += (_, _) => SendToBack();
        Loaded += (_, _) => Place();
        _tick.Tick += (_, _) => Tick();
        _tick.Start();
        ApplyTheme(UiThemes.Resolve(_s.SettingsTheme, UiThemes.WindowsLight()));
        Tick();
    }

    // ------------------------------------------------------------------ desktop layering
    /// <summary>Owned by the desktop (Progman): stays visible on "show desktop" and sits under every normal window.</summary>
    private void StayOnDesktop()
    {
        try
        {
            NativeMethods.AddExStyle(_hwnd, NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);
            var progman = FindWindow("Progman", null);
            if (progman != IntPtr.Zero) SetWindowLongPtr(_hwnd, -8, progman);
        }
        catch { }
        SendToBack();
    }

    private void SendToBack()
    {
        if (_hwnd == IntPtr.Zero) return;
        SetWindowPos(_hwnd, new IntPtr(1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);   // HWND_BOTTOM, no size / move / activate
    }

    private void Place()
    {
        var wa = SystemParameters.WorkArea;
        double x = _s.WidgetX, y = _s.WidgetY;
        if (x <= -99998 || x > System.Windows.SystemParameters.VirtualScreenLeft + System.Windows.SystemParameters.VirtualScreenWidth - 60 || x < System.Windows.SystemParameters.VirtualScreenLeft - 200) x = wa.Right - Width - 24;
        if (y <= -99998 || y < System.Windows.SystemParameters.VirtualScreenTop - 50 || y > System.Windows.SystemParameters.VirtualScreenTop + System.Windows.SystemParameters.VirtualScreenHeight - 60) y = wa.Top + 24;
        Left = x; Top = y;
        SendToBack();
    }

    // ------------------------------------------------------------------ layout
    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }
    private static SolidColorBrush B(uint a) => Frozen(new SolidColorBrush(Color.FromArgb((byte)(a >> 24), (byte)(a >> 16), (byte)(a >> 8), (byte)a)));
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");

    private FrameworkElement Build()
    {
        var stack = new StackPanel();
        // header: time, date, greeting
        var head = new Grid();
        var left = new StackPanel();
        _time.FontFamily = Display; _time.FontSize = 40; _time.FontWeight = FontWeights.Bold;
        _date.FontSize = 13; _date.Margin = new Thickness(1, -2, 0, 0);
        left.Children.Add(_time); left.Children.Add(_date);
        head.Children.Add(left);
        _greet.FontSize = 12; _greet.FontWeight = FontWeights.SemiBold; _greet.HorizontalAlignment = HorizontalAlignment.Right; _greet.VerticalAlignment = VerticalAlignment.Top; _greet.Margin = new Thickness(0, 8, 0, 0);
        head.Children.Add(_greet);
        stack.Children.Add(head);

        // music
        var mg = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        mg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
        mg.ColumnDefinitions.Add(new ColumnDefinition());
        mg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _art.Width = 48; _art.Height = 48; _art.CornerRadius = new CornerRadius(10);
        mg.Children.Add(_art);
        var mt = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
        _title.FontSize = 14; _title.FontWeight = FontWeights.SemiBold; _title.TextTrimming = TextTrimming.CharacterEllipsis;
        _artist.FontSize = 12; _artist.TextTrimming = TextTrimming.CharacterEllipsis; _artist.Margin = new Thickness(0, 1, 0, 0);
        mt.Children.Add(_title); mt.Children.Add(_artist);
        Grid.SetColumn(mt, 1); mg.Children.Add(mt);
        var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        btns.Children.Add(MediaButton("", () => _media.PreviousAsync(), 28));
        var play = MediaButton("", () => _media.PlayPauseAsync(), 34, true);
        btns.Children.Add(play);
        btns.Children.Add(MediaButton("", () => _media.NextAsync(), 28));
        Grid.SetColumn(btns, 2); mg.Children.Add(btns);
        _barTrack.CornerRadius = new CornerRadius(2); _barFill.CornerRadius = new CornerRadius(2); _barFill.HorizontalAlignment = HorizontalAlignment.Left;
        _bar.Children.Add(_barTrack); _bar.Children.Add(_barFill);
        var music = new StackPanel(); music.Children.Add(mg); music.Children.Add(_bar);
        _musicBox.Child = music;
        stack.Children.Add(Section(_musicBox));

        // weather
        var wg = new Grid();
        wg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        wg.ColumnDefinitions.Add(new ColumnDefinition());
        wg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = new Grid(); _wxEmoji.FontSize = 28; _wxEmoji.FontFamily = new FontFamily("Segoe UI Emoji"); _wxEmoji.VerticalAlignment = VerticalAlignment.Center;
        icon.Children.Add(_wxIcon); icon.Children.Add(_wxEmoji);
        wg.Children.Add(icon);
        var wt = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        _wxText.FontSize = 13.5; _wxText.FontWeight = FontWeights.SemiBold; _wxPlace.FontSize = 12;
        wt.Children.Add(_wxText); wt.Children.Add(_wxPlace);
        Grid.SetColumn(wt, 1); wg.Children.Add(wt);
        _wxTemp.FontFamily = Display; _wxTemp.FontSize = 28; _wxTemp.FontWeight = FontWeights.SemiBold; _wxTemp.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_wxTemp, 2); wg.Children.Add(_wxTemp);
        _weatherBox.Child = wg;
        stack.Children.Add(Section(_weatherBox));

        // match
        var mm = new StackPanel { Cursor = Cursors.Hand, Background = Brushes.Transparent };
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        top.Children.Add(_liveDot);
        _league.FontSize = 11.5; _league.FontWeight = FontWeights.SemiBold;
        top.Children.Add(_league);
        mm.Children.Add(top);
        var sg = new Grid();
        sg.ColumnDefinitions.Add(new ColumnDefinition()); sg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); sg.ColumnDefinitions.Add(new ColumnDefinition());
        var home = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        home.Children.Add(CrestDisc(_homeCrest)); _homeTag.FontSize = 15; _homeTag.FontWeight = FontWeights.Bold; _homeTag.Margin = new Thickness(8, 0, 0, 0); _homeTag.VerticalAlignment = VerticalAlignment.Center;
        home.Children.Add(_homeTag);
        sg.Children.Add(home);
        _score.FontFamily = Display; _score.FontSize = 24; _score.FontWeight = FontWeights.Bold; _score.HorizontalAlignment = HorizontalAlignment.Center;
        var mid = new StackPanel(); mid.Children.Add(_score);
        _mStatus.FontSize = 11.5; _mStatus.HorizontalAlignment = HorizontalAlignment.Center; mid.Children.Add(_mStatus);
        Grid.SetColumn(mid, 1); sg.Children.Add(mid);
        var away = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        _awayTag.FontSize = 15; _awayTag.FontWeight = FontWeights.Bold; _awayTag.Margin = new Thickness(0, 0, 8, 0); _awayTag.VerticalAlignment = VerticalAlignment.Center;
        away.Children.Add(_awayTag); away.Children.Add(CrestDisc(_awayCrest));
        Grid.SetColumn(away, 2); sg.Children.Add(away);
        mm.Children.Add(sg);
        mm.MouseLeftButtonUp += (_, e) => { if (!_moved) { e.Handled = true; OpenFootball?.Invoke(); } };
        _matchBox.Child = mm;
        stack.Children.Add(Section(_matchBox));

        _card.CornerRadius = new CornerRadius(20); _card.Padding = new Thickness(20, 16, 20, 16); _card.BorderThickness = new Thickness(1);
        _card.Child = stack;
        _card.Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Direction = 270, Opacity = 0.32, Color = Colors.Black };
        var host = new Border { Padding = new Thickness(14, 10, 14, 22), Child = _card };

        // drag anywhere, right-click menu
        host.MouseLeftButtonDown += (_, e) => { _moved = false; _down = e.GetPosition(this); };
        host.MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || _s.WidgetLocked) return;
            var p = e.GetPosition(this);
            if (Math.Abs(p.X - _down.X) + Math.Abs(p.Y - _down.Y) < 6) return;
            _moved = true;
            try { DragMove(); } catch { }
            _s.WidgetX = Left; _s.WidgetY = Top; _s.Commit();
            SendToBack();
        };
        var menu = new ContextMenu();
        var lockItem = new MenuItem { Header = "Lock position", IsCheckable = true, IsChecked = _s.WidgetLocked };
        lockItem.Click += (_, _) => { _s.WidgetLocked = lockItem.IsChecked; _s.Commit(); };
        var hide = new MenuItem { Header = "Hide widget" };
        hide.Click += (_, _) => HideRequested?.Invoke();
        menu.Items.Add(lockItem); menu.Items.Add(hide);
        host.ContextMenu = menu;
        return host;
    }

    private bool _moved;
    private Point _down;
    private readonly System.Collections.Generic.List<Border> _dividers = new();
    private readonly System.Collections.Generic.List<(Border Bd, TextBlock Tb, bool Main)> _buttons = new();

    private FrameworkElement Section(Border content)
    {
        var line = new Border { Height = 1, Margin = new Thickness(0, 12, 0, 12) };
        _dividers.Add(line);
        var sp = new StackPanel(); sp.Children.Add(line); sp.Children.Add(content);
        content.Tag = sp;
        return sp;
    }

    private FrameworkElement CrestDisc(Image img)
    {
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        return new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = B(0xF5FFFFFF), Child = img, VerticalAlignment = VerticalAlignment.Center };
    }

    private Button MediaButton(string glyph, Func<System.Threading.Tasks.Task> act, double size, bool main = false)
    {
        var tb = new TextBlock { Text = glyph, FontFamily = Icons, FontSize = main ? 13 : 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (main) _playGlyph.Text = "";
        var bd = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Child = main ? _playGlyph : tb, Margin = new Thickness(2, 0, 2, 0) };
        if (main) { _playGlyph.FontFamily = Icons; _playGlyph.FontSize = 13; _playGlyph.HorizontalAlignment = HorizontalAlignment.Center; _playGlyph.VerticalAlignment = VerticalAlignment.Center; }
        _buttons.Add((bd, main ? _playGlyph : tb, main));
        var b = new Button { Content = bd, Focusable = false, Cursor = Cursors.Hand, Template = Bare() };
        b.Click += (_, _) => _ = System.Threading.Tasks.Task.Run(async () => { try { await act(); } catch (Exception ex) { Logger.Error("Widget media command failed", ex); } });
        b.MouseEnter += (_, _) => bd.Opacity = 0.8; b.MouseLeave += (_, _) => bd.Opacity = 1;
        return b;
    }

    private static ControlTemplate Bare() { var t = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) }; return t; }

    // ------------------------------------------------------------------ theme + data
    public void ApplyTheme(UiPalette p)
    {
        _p = p;
        _card.Background = p.Glass ? Frozen(new LinearGradientBrush(Color.FromArgb(0xEE, 0x12, 0x17, 0x2C), Color.FromArgb(0xEE, 0x24, 0x1C, 0x48), 45)) : B(p.Window);
        _card.BorderBrush = p.Glass ? B(0x33FFFFFF) : B(p.CardBorder);
        _card.Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Direction = 270, Opacity = p.Dark ? 0.45 : 0.18, Color = Colors.Black };
        var text = B(p.Text); var muted = B(p.Muted);
        Brush accent = p.Accent2 != 0 ? Frozen(new LinearGradientBrush(Color.FromArgb(0xFF, (byte)(p.Accent >> 16), (byte)(p.Accent >> 8), (byte)p.Accent), Color.FromArgb(0xFF, (byte)(p.Accent2 >> 16), (byte)(p.Accent2 >> 8), (byte)p.Accent2), 0)) : B(p.Accent);
        foreach (var t in new[] { _time, _title, _wxText, _wxTemp, _homeTag, _awayTag, _score }) t.Foreground = text;
        foreach (var t in new[] { _date, _artist, _wxPlace, _mStatus, _league }) t.Foreground = muted;
        _greet.Foreground = accent;
        foreach (var d in _dividers) d.Background = B(p.Divider);
        _barTrack.Background = B(p.SwitchOff); _barFill.Background = accent;
        foreach (var (bd, tb, main) in _buttons)
        {
            bd.Background = main ? accent : B(p.Dark ? 0x1AFFFFFFu : 0x0F000000u);
            tb.Foreground = main ? B(p.Name == "Sand" ? 0xFFFFFFFFu : p.OnAccent == 0xFF2A1A12 ? 0xFF24160Fu : 0xFFFFFFFFu) : text;
        }
        _art.Background = B(p.Dark ? 0x22FFFFFFu : 0x14000000u);
        _liveDot.Fill = B(0xFFFF375F);
        Refresh();
    }

    public void SetMedia(MediaInfo info) { _info = info; Refresh(); }
    public void SetWeather(WeatherSnapshot? w) { if (w == null && _weather != null) return; if (w != null && _weather == null) Logger.Info($"Desktop widget: weather {Math.Round(w.TempC)}° {w.Place}"); _weather = w; Refresh(); }
    public void SetMatch(FootballMatch? m, string status) { _match = m; _matchStatus = status; Refresh(); }

    private void Tick()
    {
        var (t, d) = DesktopWidgetLogic.Clock(DateTime.Now);
        _time.Text = t; _date.Text = d; _greet.Text = DesktopWidgetLogic.Greeting(DateTime.Now);
        if (_info.HasSession && _info.Duration > TimeSpan.Zero)
        {
            double r = Math.Clamp(_info.PositionNow.TotalSeconds / _info.Duration.TotalSeconds, 0, 1);
            double w = Math.Max(0, _bar.ActualWidth * r);
            _barFill.BeginAnimation(WidthProperty, new DoubleAnimation(w, TimeSpan.FromMilliseconds(900)));
        }
    }

    private void Refresh()
    {
        // music
        bool music = _s.WidgetMusic && _info.HasSession;
        ((FrameworkElement)_musicBox.Tag).Visibility = music ? Visibility.Visible : Visibility.Collapsed;
        if (music)
        {
            _title.Text = string.IsNullOrEmpty(_info.Title) ? _info.SourceName : _info.Title;
            _artist.Text = string.IsNullOrEmpty(_info.Artist) ? _info.SourceName : _info.Artist;
            _playGlyph.Text = _info.IsPlaying ? "" : "";
            if (_info.Art != null) { var ib = new ImageBrush(_info.Art) { Stretch = Stretch.UniformToFill }; ib.Freeze(); _art.Background = ib; }
            else _art.Background = B(_p.Dark ? 0x22FFFFFFu : 0x14000000u);
            _bar.Visibility = _info.Duration > TimeSpan.Zero ? Visibility.Visible : Visibility.Collapsed;
        }
        // weather
        bool wx = _s.WidgetWeather && _weather != null;
        ((FrameworkElement)_weatherBox.Tag).Visibility = wx ? Visibility.Visible : Visibility.Collapsed;
        if (wx)
        {
            var w = _weather!;
            double t = _s.WeatherFahrenheit ? w.TempC * 9 / 5 + 32 : w.TempC;
            _wxTemp.Text = $"{Math.Round(t):0}°";
            _wxText.Text = w.Condition; _wxPlace.Text = w.Place;
            var img = w.Code >= 0 ? WeatherIcons.Get(WeatherCodes.IconKey(w.Code, w.IsDay)) : null;
            _wxIcon.Source = img; _wxEmoji.Text = img == null ? w.Icon : "";
        }
        // football
        bool fb = _s.WidgetMatch && _match != null;
        ((FrameworkElement)_matchBox.Tag).Visibility = fb ? Visibility.Visible : Visibility.Collapsed;
        if (fb)
        {
            var m = _match!;
            _homeTag.Text = m.HomeTag; _awayTag.Text = m.AwayTag;
            _score.Text = m.State == "pre" ? "vs" : $"{m.HomeScore} - {m.AwayScore}";
            _mStatus.Text = _matchStatus;
            _league.Text = (m.Live ? "LIVE · " : "") + Leagues.Find(m.LeagueId).Name.ToUpperInvariant();
            _league.Foreground = m.Live ? B(0xFFFF375F) : B(_p.Muted);
            _liveDot.Visibility = m.Live ? Visibility.Visible : Visibility.Collapsed;
            if (m.Live && !_liveDot.HasAnimatedProperties)
                _liveDot.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.3, TimeSpan.FromSeconds(0.9)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            string key = m.HomeId + "|" + m.AwayId;
            if (key != _crestKey)
            {
                _crestKey = key; _homeCrest.Source = null; _awayCrest.Source = null;
                async void Load(string id, Image target) { try { if (await FootballImages.LogoAsync(id) is { } b && _crestKey == key) target.Source = b; } catch { } }
                Load(m.HomeId, _homeCrest); Load(m.AwayId, _awayCrest);
            }
        }
    }
}
