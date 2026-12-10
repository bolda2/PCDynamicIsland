using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;

namespace PCDynamicIsland.Views;

/// <summary>
/// Settings window, built in code with a premium dark design: a sidebar of pages with icons and search, a live mini island, and settings
/// grouped in cards (title + description on the left, switch / slider / menu on the right). Every change is saved immediately and applied live.
/// </summary>
public sealed class SettingsWindow : Window
{
    // theme colours (from the chosen UiPalette; rebuilt when the theme changes)
    private Brush WindowBg = Brushes.Black, SidebarBg = Brushes.Black, CardBg = Brushes.Black, CardBorder = Brushes.Gray, Divider = Brushes.Gray;
    private Brush Muted = Brushes.Gray, Faint = Brushes.Gray, TextBrush = Brushes.White, AccentBrush = Brushes.White;
    private UiPalette _p = UiThemes.Ember;
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }
    private static SolidColorBrush B(uint argb) => Frozen(new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)));
    private static Color C(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private sealed class Page
    {
        public required string Title;
        public required RadioButton Nav;
        public required StackPanel Panel;
        public readonly List<(FrameworkElement Row, Border Card, string Text)> Rows = new();
        public readonly List<Border> Cards = new();
    }

    private readonly AppSettings _s;
    private readonly EventBus _bus;
    private readonly List<Page> _pages = new();
    private readonly List<Page> _history = new();
    private int _historyAt = -1;
    private StackPanel _nav = new();
    private StackPanel _content = new();
    private ScrollViewer _scroll = new();
    private TextBox _search = new();
    private Page _page = null!;
    private Border _card = null!;
    private StackPanel _section = null!;
    private Color _accent;

    /// <summary>RGB lighting: which devices are connected, and a test run (set by the app).</summary>
    public static Func<string>? LightsStatus;
    public static Func<string>? FpsStatus;
    public static Func<string>? SpotifyStatus;
    public static Action? SpotifyDisconnect;
    public static Action? TestLights;
    public static Func<string>? ClaudeStatus;
    public static Func<string>? ClaudeConnect;
    public static Func<string>? ClaudeDisconnect;
    public static Action? ForgetMemory;

    public SettingsWindow(AppSettings s, EventBus bus)
    {
        _s = s; _bus = bus;
        Title = "PC Dynamic Island";
        Width = 1060; Height = 760; MinWidth = 860; MinHeight = 560;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = 13;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        SourceInitialized += (_, _) => ApplyFrame();
        StateChanged += (_, _) => { if (Content is FrameworkElement root) root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0); };
        Compose(null);
    }

    /// <summary>Builds the whole window in the current theme; <paramref name="keepPage"/> reopens that page (theme switch).</summary>
    private void Compose(string? keepPage)
    {
        _p = UiThemes.Resolve(_s.SettingsTheme, UiThemes.WindowsLight());
        WindowBg = _p.Glass ? Brushes.Transparent : B(_p.Window);
        SidebarBg = B(_p.Sidebar); CardBg = B(_p.Card); CardBorder = B(_p.CardBorder); Divider = B(_p.Divider);
        Muted = B(_p.Muted); Faint = B(_p.Faint); TextBrush = B(_p.Text);
        AccentBrush = _p.Accent2 != 0 ? Frozen(new LinearGradientBrush(C(_p.Accent), C(_p.Accent2), 0)) : B(_p.Accent);
        Background = WindowBg; Foreground = TextBrush;
        Resources.MergedDictionaries.Clear();
        Resources.MergedDictionaries.Add(SettingsTheme.Create(_p));
        _accent = C(_p.Accent);
        ApplyAccentResources();

        // a seamless window: our own title bar, Windows still draws the rounded corners, shadow and resize edges
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
        {
            CaptionHeight = 44, ResizeBorderThickness = new Thickness(6), UseAeroCaptionButtons = false,
            GlassFrameThickness = _p.Glass ? new Thickness(-1) : new Thickness(0), CornerRadius = new CornerRadius(0)
        });

        _pages.Clear(); _history.Clear(); _historyAt = -1;
        _nav = new StackPanel();
        _content = new StackPanel { Margin = new Thickness(36, 6, 36, 40), MaxWidth = 900 };
        _search = new TextBox { Margin = new Thickness(0, 0, 0, 14) };
        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _content };

        var grid = new Grid { Background = _p.Glass ? B(_p.Window) : WindowBg };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(252) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
        grid.RowDefinitions.Add(new RowDefinition());
        var sidebarBack = new Border { Background = SidebarBg, BorderBrush = Divider, BorderThickness = new Thickness(0, 0, 1, 0) };
        Grid.SetRowSpan(sidebarBack, 2);
        grid.Children.Add(sidebarBack);
        var nav = BuildNavButtons();
        grid.Children.Add(nav);
        var caption = BuildCaptionButtons();
        Grid.SetColumn(caption, 1);
        grid.Children.Add(caption);
        var sidebar = BuildSidebar();
        Grid.SetRow(sidebar, 1);
        grid.Children.Add(sidebar);
        Grid.SetColumn(_scroll, 1); Grid.SetRow(_scroll, 1);
        grid.Children.Add(_scroll);
        Content = grid;

        Build();
        Select(_pages.FirstOrDefault(p => p.Title == keepPage) ?? _pages[0]);
        if (IsLoaded) ApplyFrame();
    }

    /// <summary>Draws the window as it opens, then every page in full (not only what fits in the window) into pictures, from the window's own
    /// visuals: for the catalogue of looks. <paramref name="pathFor"/> gives the file for a page title (called with "" for the whole window).</summary>
    public async System.Threading.Tasks.Task SavePagesAsync(Func<string, string> pathFor, double k = 1.25)
    {
        UpdateLayout();
        Stills.SaveWindow(this, pathFor(""), k);
        foreach (var p in _pages.ToList())
        {
            Select(p, false);
            await System.Threading.Tasks.Task.Delay(450);
            p.Panel.BeginAnimation(OpacityProperty, null); p.Panel.Opacity = 1; p.Panel.RenderTransform = Transform.Identity;
            _content.UpdateLayout();
            Stills.SaveElement(_content, pathFor(p.Title), k, (Content as Grid)?.Background);
        }
    }

    /// <summary>Switch the window to another theme in place (keeps the page you're on).</summary>
    private void Retheme()
    {
        string? page = _pages.FirstOrDefault(p => p.Nav.IsChecked == true)?.Title;
        var off = _scroll.VerticalOffset;
        Compose(page);
        Dispatcher.BeginInvoke(new Action(() => _scroll.ScrollToVerticalOffset(off)), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // ------------------------------------------------------------------ shell
    private void ApplyAccentResources()
    {
        Resources["Accent"] = AccentBrush;
        Resources["AccentSoft"] = new SolidColorBrush(Color.FromArgb(0x26, _accent.R, _accent.G, _accent.B));
        Resources["NavSel"] = _p.Accent2 != 0
            ? new LinearGradientBrush(Color.FromArgb(0xCC, _accent.R, _accent.G, _accent.B), Color.FromArgb(0x99, (byte)(_p.Accent2 >> 16), (byte)(_p.Accent2 >> 8), (byte)_p.Accent2), 0)
            : (Brush)B(_p.NavSelected);
    }

    private Button ChromeButton(string glyph, string tip, Action click, bool close = false)
    {
        var tb = new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 10.5, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var bd = new Border { Width = 44, Height = 32, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Child = tb };
        var b = new Button { Content = bd, ToolTip = tip, Focusable = false, Cursor = Cursors.Hand, Template = BareTemplate() };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        b.MouseEnter += (_, _) => { bd.Background = close ? B(0xFFE5484D) : B(_p.Dark ? 0x1AFFFFFFu : 0x12000000u); tb.Foreground = close ? Brushes.White : TextBrush; };
        b.MouseLeave += (_, _) => { bd.Background = Brushes.Transparent; tb.Foreground = Muted; };
        b.Click += (_, _) => click();
        return b;
    }

    private static ControlTemplate BareTemplate()
    {
        var t = new ControlTemplate(typeof(Button));
        t.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
        return t;
    }

    private FrameworkElement BuildCaptionButtons()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        row.Children.Add(ChromeButton("", "Theme", () => { CycleTheme(); }));
        row.Children.Add(ChromeButton("", "Minimize", () => WindowState = WindowState.Minimized));
        row.Children.Add(ChromeButton("", "Maximize", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized));
        row.Children.Add(ChromeButton("", "Close", Close, close: true));
        return row;
    }

    /// <summary>The hamburger button in the title bar flips through the themes.</summary>
    private void CycleTheme()
    {
        var names = UiThemes.All.Select(p => p.Name).ToList();
        int i = names.IndexOf(_p.Name);
        _s.SettingsTheme = names[(i + 1) % names.Count];
        _s.Commit();
        Retheme();
    }

    /// <summary>Back / forward through the pages you visited, beside the brand.</summary>
    private FrameworkElement BuildNavButtons()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        var back = ChromeButton("", "Back", () => Go(-1)); var fwd = ChromeButton("", "Forward", () => Go(1));
        ((FrameworkElement)back.Content).Width = 32; ((FrameworkElement)fwd.Content).Width = 32;
        row.Children.Add(back); row.Children.Add(fwd);
        var pill = new Border
        {
            Width = 26, Height = 12, CornerRadius = new CornerRadius(6), Background = B(_p.Dark ? 0xFF000000u : 0xFF2B2722u), Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new Ellipse(4, AccentBrush) { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 3, 0) }.Shape
        };
        row.Children.Add(pill);
        row.Children.Add(new TextBlock { Text = "PC Dynamic Island", FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private void Go(int dir)
    {
        int to = _historyAt + dir;
        if (to < 0 || to >= _history.Count) return;
        _historyAt = to;
        Select(_history[to], record: false);
    }

    private Border BuildSidebar()
    {
        var dock = new DockPanel { Margin = new Thickness(14, 6, 14, 14) };

        // search with a magnifier
        var searchHost = new Grid();
        _search.Padding = new Thickness(32, 7, 10, 7);
        searchHost.Children.Add(_search);
        searchHost.Children.Add(new TextBlock { Text = "", FontFamily = Icons, FontSize = 13, Foreground = Muted, Margin = new Thickness(12, 0, 0, 14), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false });
        var hint = new TextBlock { Text = "Search", Foreground = Faint, Margin = new Thickness(34, 0, 0, 14), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        searchHost.Children.Add(hint);
        _search.TextChanged += (_, _) => { hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; ApplySearch(); };
        DockPanel.SetDock(searchHost, Dock.Top);
        dock.Children.Add(searchHost);

        // live mini island + version at the bottom
        var foot = new StackPanel { Margin = new Thickness(4, 12, 4, 0) };
        foot.Children.Add(MiniIsland());
        foot.Children.Add(new TextBlock { Text = $"v{UpdateModule.CurrentVersion}", Foreground = Faint, FontSize = 11.5, Margin = new Thickness(2, 10, 0, 0) });
        DockPanel.SetDock(foot, Dock.Bottom);
        dock.Children.Add(foot);

        dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _nav });
        return new Border { Child = dock };
    }

    /// <summary>A tiny version of the island with a breathing accent dot and moving bars, so the window feels alive.</summary>
    private FrameworkElement MiniIsland()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
        var dot = new System.Windows.Shapes.Ellipse { Width = 16, Height = 16, Fill = new LinearGradientBrush(_accent, Color.FromRgb(0xBF, 0x5A, 0xF2), 45) };
        row.Children.Add(dot);
        row.Children.Add(new TextBlock { Text = "Now playing", Foreground = B(0xCCFFFFFF), FontSize = 11.5, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Width = 96 });
        var bars = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var rnd = new Random(3);
        for (int i = 0; i < 4; i++)
        {
            var b = new Border { Width = 3, Height = 12, CornerRadius = new CornerRadius(1.5), Background = AccentBrush, Margin = new Thickness(1.5, 0, 1.5, 0), VerticalAlignment = VerticalAlignment.Center };
            b.BeginAnimation(HeightProperty, new DoubleAnimation(4, 14, TimeSpan.FromMilliseconds(380 + rnd.Next(320)))
                { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
            bars.Children.Add(b);
        }
        row.Children.Add(bars);
        dot.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, 1, TimeSpan.FromSeconds(1.6)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        return new Border { Height = 36, CornerRadius = new CornerRadius(18), Background = B(0xFF0B0B0D), BorderBrush = CardBorder, BorderThickness = new Thickness(1), Child = row };
    }

    /// <summary>Title bar colours, rounded corners and (Aurora Glass) the translucent acrylic backdrop of Windows 11.</summary>
    private void ApplyFrame()
    {
        try
        {
            var h = new WindowInteropHelper(this).Handle;
            if (h == IntPtr.Zero) return;
            int dark = _p.Dark ? 1 : 0; DwmSetWindowAttribute(h, 20, ref dark, 4);
            int corner = 2; DwmSetWindowAttribute(h, 33, ref corner, 4);
            int border = (int)(((_p.CardBorder >> 16) & 0xFF) | (_p.CardBorder & 0xFF00) | ((_p.CardBorder & 0xFF) << 16)); DwmSetWindowAttribute(h, 34, ref border, 4);
            int backdrop = _p.Glass ? 3 : 1; DwmSetWindowAttribute(h, 38, ref backdrop, 4);    // 3 = acrylic, 1 = none
            if (HwndSource.FromHwnd(h)?.CompositionTarget is { } ct) ct.BackgroundColor = _p.Glass ? Colors.Transparent : C(_p.Window);
        }
        catch { /* older Windows: plain frame */ }
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private void Select(Page p, bool record = true)
    {
        if (record && (_historyAt < 0 || _history[_historyAt] != p))
        {
            if (_historyAt < _history.Count - 1) _history.RemoveRange(_historyAt + 1, _history.Count - _historyAt - 1);
            _history.Add(p); _historyAt = _history.Count - 1;
        }
        if (_search.Text.Length > 0) _search.Text = "";
        foreach (var x in _pages) x.Panel.Visibility = x == p ? Visibility.Visible : Visibility.Collapsed;
        p.Nav.IsChecked = true;
        _scroll.ScrollToTop();
        p.Panel.Opacity = 0;
        p.Panel.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
        var tr = new TranslateTransform(0, 8); p.Panel.RenderTransform = tr;
        tr.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    /// <summary>Search: every page is shown with only the matching rows; empty cards and pages are hidden.</summary>
    private void ApplySearch()
    {
        string q = _search.Text.Trim();
        if (q.Length == 0) { foreach (var p in _pages) foreach (var r in p.Rows) r.Row.Visibility = Visibility.Visible; foreach (var p in _pages) foreach (var c in p.Cards) c.Visibility = Visibility.Visible; Select(_pages.First(p => p.Nav.IsChecked == true)); return; }
        foreach (var p in _pages)
        {
            bool any = false;
            foreach (var c in p.Cards) c.Visibility = Visibility.Collapsed;
            foreach (var (row, card, text) in p.Rows)
            {
                bool hit = text.Contains(q, StringComparison.OrdinalIgnoreCase) || p.Title.Contains(q, StringComparison.OrdinalIgnoreCase);
                row.Visibility = hit ? Visibility.Visible : Visibility.Collapsed;
                if (hit) { card.Visibility = Visibility.Visible; any = true; }
            }
            p.Panel.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            p.Panel.BeginAnimation(OpacityProperty, null); p.Panel.Opacity = 1;
        }
    }

    // ------------------------------------------------------------------ builders
    /// <summary>Starts a page (sidebar entry + title) and its first card.</summary>
    private void Section(string title, string icon, string description)
    {
        var panel = new StackPanel { Visibility = Visibility.Collapsed };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 32, FontWeight = FontWeights.Bold, FontFamily = Display });
        panel.Children.Add(new TextBlock { Text = description, Foreground = Muted, FontSize = 13.5, Margin = new Thickness(0, 2, 0, 18), TextWrapping = TextWrapping.Wrap });
        _content.Children.Add(panel);

        var navContent = new StackPanel { Orientation = Orientation.Horizontal };
        navContent.Children.Add(new TextBlock { Text = icon, FontFamily = Icons, FontSize = 15, Width = 22, VerticalAlignment = VerticalAlignment.Center });
        navContent.Children.Add(new TextBlock { Text = title, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var nav = new RadioButton { Content = navContent, GroupName = "nav", Style = (Style)Resources["Nav"] };
        var page = new Page { Title = title, Nav = nav, Panel = panel };
        nav.Checked += (_, _) => { if (_search.Text.Length == 0 && page.Panel.Visibility != Visibility.Visible) Select(page); };
        _nav.Children.Add(nav);
        _pages.Add(page);
        _page = page;
        Group(null);
    }

    /// <summary>Starts a new card on the current page, with an optional small heading above it.</summary>
    private void Group(string? heading)
    {
        if (heading != null)
            _page.Panel.Children.Add(new TextBlock { Text = heading, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Muted, Margin = new Thickness(4, 14, 0, 8) });
    }

    /// <summary>"Weather widget (downloads from ...)" becomes the title "Weather widget" and the description "Downloads from ...".</summary>
    private static (string Title, string Desc) Split(string label)
    {
        int p = label.IndexOf(" (", StringComparison.Ordinal);
        if (p > 0 && label.EndsWith(")"))
        {
            string d = label.Substring(p + 2, label.Length - p - 3);
            return (label[..p], d.Length > 0 ? char.ToUpperInvariant(d[0]) + d[1..] : d);
        }
        int c = label.IndexOf(": ", StringComparison.Ordinal);
        if (c > 0 && c < 48 && label.Length > 60) return (label[..c], char.ToUpperInvariant(label[c + 2]) + label[(c + 3)..]);
        return (label, "");
    }

    /// <summary>Adds a setting row: title + description on the left, the control on the right (or below, for wide controls).</summary>
    private Grid Row(string label, FrameworkElement? control, bool below = false, string? icon = null, Brush? iconBrush = null)
    {
        var (title, desc) = Split(label);
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (icon != null)
        {
            var ic = new TextBlock { Text = icon, FontFamily = icon.Length == 1 && icon[0] >= '' ? Icons : new FontFamily("Segoe UI Emoji"), FontSize = 16, Width = 30,
                Foreground = iconBrush ?? Muted, VerticalAlignment = VerticalAlignment.Center };
            g.Children.Add(ic);
        }
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 24, 0) };
        text.Children.Add(new TextBlock { Text = title, FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        if (desc.Length > 0) text.Children.Add(new TextBlock { Text = desc, Foreground = Muted, FontSize = 12.5, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(text, 1);
        g.Children.Add(text);
        if (control != null)
        {
            if (below)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                control.Margin = new Thickness(0, 10, 0, 0);
                Grid.SetRow(control, 1); Grid.SetColumn(control, 1); Grid.SetColumnSpan(control, 2);
            }
            else { control.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(control, 2); }
            g.Children.Add(control);
        }
        AddRow(g, label);
        return g;
    }

    private void AddRow(FrameworkElement row, string searchText)
    {
        // every setting is its own card, like the phone's settings
        if (row.Margin.Top > 6) row.Margin = new Thickness(row.Margin.Left, 0, row.Margin.Right, 0);
        var card = new Border { Background = CardBg, BorderBrush = CardBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(18, 12, 16, 12), Margin = new Thickness(0, 0, 0, 8), Child = row };
        if (!_p.Dark) card.BorderThickness = new Thickness(1, 1, 1, 1.6);
        card.MouseEnter += (_, _) => card.BorderBrush = B(UiThemes.Mix(_p.CardBorder, _p.Accent, 0.35));
        card.MouseLeave += (_, _) => card.BorderBrush = CardBorder;
        _page.Panel.Children.Add(card);
        _page.Cards.Add(card);
        _page.Rows.Add((row, card, searchText));
    }

    /// <summary>Adds any element as its own row of the current card.</summary>
    private void Raw(FrameworkElement e, string searchText = "")
    {
        if (e.Margin == default) e.Margin = new Thickness(0, 12, 0, 12);
        AddRow(e, searchText);
    }

    private CheckBox Toggle(string label, Func<bool> get, Action<bool> set, string? icon = null, Brush? iconBrush = null)
    {
        var cb = new CheckBox { IsChecked = get(), Style = (Style)Resources["Switch"] };
        cb.Click += (_, _) => { set(cb.IsChecked == true); _s.Commit(); };
        var row = Row(label, cb, icon: icon, iconBrush: iconBrush);
        row.Cursor = Cursors.Hand;
        row.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is not CheckBox && !IsInside(e.OriginalSource, cb)) { cb.IsChecked = !cb.IsChecked; set(cb.IsChecked == true); _s.Commit(); } };
        return cb;
    }

    private static bool IsInside(object src, DependencyObject parent)
    {
        for (var d = src as DependencyObject; d != null; d = VisualTreeHelper.GetParent(d)) if (d == parent) return true;
        return false;
    }

    private void Slider(string label, double min, double max, double step, Func<double> get, Action<double> set, string fmt)
    {
        var val = new TextBlock { Text = string.Format(fmt, get()), FontSize = 12, Foreground = TextBrush, HorizontalAlignment = HorizontalAlignment.Center };
        var chip = new Border { Background = Resources["Field"] as Brush, BorderBrush = Resources["FieldBorder"] as Brush, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7), Padding = new Thickness(8, 4, 8, 4), MinWidth = 64, Margin = new Thickness(12, 0, 0, 0), Child = val };
        var sl = new System.Windows.Controls.Slider { Minimum = min, Maximum = max, Value = get(), TickFrequency = step, IsSnapToTickEnabled = true, Width = 220,
            VerticalAlignment = VerticalAlignment.Center };
        sl.ValueChanged += (_, _) => { set(sl.Value); val.Text = string.Format(fmt, sl.Value); };
        sl.PreviewMouseLeftButtonUp += (_, _) => _s.Commit();
        sl.LostMouseCapture += (_, _) => _s.Commit();
        var host = new StackPanel { Orientation = Orientation.Horizontal };
        host.Children.Add(sl); host.Children.Add(chip);
        Row(label, host);
    }

    private ComboBox Combo(string label, List<string> items, int selected, Action<int> set)
    {
        var cb = new ComboBox { ItemsSource = items, SelectedIndex = selected, Width = 300 };
        cb.SelectionChanged += (_, _) => { if (cb.SelectedIndex >= 0) { set(cb.SelectedIndex); _s.Commit(); } };
        Row(label, cb);
        return cb;
    }

    private void Note(string text)
    {
        var tb = new TextBlock { Text = text, Foreground = Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
        var row = new DockPanel { Margin = new Thickness(0, 14, 0, 14) };
        var ic = new TextBlock { Text = "", FontFamily = Icons, FontSize = 14, Foreground = Faint, Width = 26, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) };
        DockPanel.SetDock(ic, Dock.Left);
        row.Children.Add(ic); row.Children.Add(tb);
        AddRow(row, text);
    }

    private void TextField(string label, Func<string> get, Action<string> set, bool password)
    {
        Control box;
        Func<string> read;
        if (password) { var pb = new PasswordBox { Password = get(), Width = 320 }; box = pb; read = () => pb.Password; }
        else { var tb = new TextBox { Text = get(), Width = 320 }; box = tb; read = () => tb.Text; }
        void Save() { set(read()); _s.Commit(); }
        box.LostFocus += (_, _) => Save();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };
        Row(label, box);
    }

    private TextBox AddBox(string label)
    {
        var tb = new TextBox { Width = 320 };
        Row(label, tb);
        return tb;
    }

    private void Button(string text, Action click, bool save = true)
    {
        var b = new System.Windows.Controls.Button { Content = text, Style = (Style)Resources["Pill"], HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += (_, _) => { click(); if (save) _s.Commit(); };
        Raw(b, text);
    }

    /// <summary>Theme tiles: a tiny preview of each look (sidebar, a selected item, cards); click one to switch live.</summary>
    private void ThemePicker()
    {
        var wrap = new WrapPanel();
        var light = UiThemes.WindowsLight();
        foreach (var name in UiThemes.Names)
        {
            var pal = UiThemes.Resolve(name, light);
            bool on = string.Equals(_s.SettingsTheme, name, StringComparison.OrdinalIgnoreCase);
            var mini = new Grid { Width = 128, Height = 76 };
            mini.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
            mini.ColumnDefinitions.Add(new ColumnDefinition());
            var win = new Border { CornerRadius = new CornerRadius(9), ClipToBounds = true, Background = pal.Glass ? new LinearGradientBrush(C(0xFF1B2140), C(0xFF2A1F4A), 45) : B(pal.Window) };
            Grid.SetColumnSpan(win, 2); mini.Children.Add(win);
            var side = new StackPanel { Margin = new Thickness(5, 8, 4, 0) };
            side.Children.Add(new Border { Height = 7, CornerRadius = new CornerRadius(3.5), Background = pal.Accent2 != 0 ? new LinearGradientBrush(C(pal.Accent), C(pal.Accent2), 0) : B(pal.NavSelected), Margin = new Thickness(0, 0, 0, 5) });
            for (int i = 0; i < 3; i++) side.Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = B(pal.Faint), Opacity = 0.6, Margin = new Thickness(0, 0, 6, 5) });
            var sideBg = new Border { Background = B(pal.Sidebar), CornerRadius = new CornerRadius(9, 0, 0, 9), Child = side };
            mini.Children.Add(sideBg);
            var cards = new StackPanel { Margin = new Thickness(6, 8, 6, 0) };
            for (int i = 0; i < 3; i++)
            {
                var row = new Grid { Height = 16, Margin = new Thickness(0, 0, 0, 4) };
                row.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = B(pal.Card), BorderBrush = B(pal.CardBorder), BorderThickness = new Thickness(0.8) });
                row.Children.Add(new Border { Width = 14, Height = 7, CornerRadius = new CornerRadius(3.5), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 4, 0),
                    Background = i == 1 ? B(pal.SwitchOff) : pal.Accent2 != 0 ? new LinearGradientBrush(C(pal.Accent), C(pal.Accent2), 0) : B(pal.Accent) });
                cards.Children.Add(row);
            }
            Grid.SetColumn(cards, 1); mini.Children.Add(cards);
            var label = new TextBlock { Text = name, FontSize = 12, Margin = new Thickness(2, 6, 0, 0), Foreground = on ? TextBrush : Muted, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal };
            var tile = new StackPanel();
            tile.Children.Add(new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(11), BorderBrush = on ? AccentBrush : Brushes.Transparent, Padding = new Thickness(2), Child = mini });
            tile.Children.Add(label);
            var host = new Border { Margin = new Thickness(0, 0, 12, 4), Cursor = Cursors.Hand, Background = Brushes.Transparent, Child = tile, ToolTip = name };
            string n = name;
            host.MouseLeftButtonUp += (_, _) => { if (_s.SettingsTheme == n) return; _s.SettingsTheme = n; _s.Commit(); Retheme(); };
            wrap.Children.Add(host);
        }
        var box = new StackPanel();
        box.Children.Add(new TextBlock { Text = "Settings & menu theme", FontSize = 14.5, FontWeight = FontWeights.SemiBold });
        box.Children.Add(new TextBlock { Text = "Sand, Ember, Aurora Glass or Midnight for this window and the tray menu; the island skin can follow it too", Foreground = Muted, FontSize = 12.5, Margin = new Thickness(0, 2, 0, 12), TextWrapping = TextWrapping.Wrap });
        box.Children.Add(wrap);
        Raw(box, "theme sand ember aurora glass midnight settings menu look");
    }

    // ------------------------------------------------------------------ pages
    private void Build()
    {
        // ---------------- Appearance
        Section("Appearance", "", "How the island looks, moves and changes over time.");
        ThemePicker();
        Toggle("12-hour clock (8:30 PM instead of 20:30: kick-off times, meetings, reminders and the in-game bar)", () => _s.Clock12h, v => _s.Clock12h = v);
        Toggle("Colours from my wallpaper (the island takes a soft colour from your desktop picture and changes with it; the album's colour still wins while music plays)", () => _s.WallpaperColors, v => _s.WallpaperColors = v);
        Toggle("Liquid glass (a glassy island with light catching its edges)", () => _s.LiquidGlass, v => _s.LiquidGlass = v);
        Toggle("Black marble (the island and its cards in black marble with thin gold veins and a gold rim; it takes the place of the glass body)", () => _s.MarbleFinish, v => _s.MarbleFinish = v);
        Toggle("Calm warm islands (the resting islands in warm marble with cream and soft gold; the wave shows how far the song is)", () => _s.WarmLook, v => _s.WarmLook = v);
        Toggle("Highlight text and numbers (scores, times and percentages bold and bright with small quiet units; on marble the stone darkens softly behind the letters)", () => _s.HighlightText, v => _s.HighlightText = v);
        Toggle("Gold numbers (on black marble the highlighted numbers are polished gold instead of white; coloured ones, like a battery level, keep their colour)", () => _s.GoldNumbers, v => _s.GoldNumbers = v);
        Toggle("Glowing veins (on black marble the gold veins light up in the colour of the moment: a team's colour on its goal, the app's colour on a notification, green while charging, a light running along them when a download finishes)", () => _s.VeinGlow, v => _s.VeinGlow = v);
        Toggle("Dancing veins (on black marble the veins flare with every kick of the bass while music plays, in the album's colour)", () => _s.VeinDance, v => _s.VeinDance = v);
        Toggle("Veins across the screen (your team scores: the veins break out of the island and run over the screen for two seconds; clicks pass through, never over a game)", () => _s.ScreenVeins, v => _s.ScreenVeins = v);
        Toggle("Gold dust (a download, a timer or a focus session finishes: a burst of gold out of the island)", () => _s.GoldDust, v => _s.GoldDust = v);
        Toggle("Shape shifting (the resting island turns into a spinning ball for a goal and a ringing bell for a reminder, then opens)", () => _s.ShapeShift, v => _s.ShapeShift = v);
        Toggle("Night sky (from midnight to dawn the marble becomes a galaxy and its veins trails of stars)", () => _s.GalaxyNights, v => _s.GalaxyNights = v);
        Toggle("Colour line on top of cards (a thin line in each card's colour: blue for weather, green for batteries, the team's colour for a goal...)", () => _s.CardTopBar, v => _s.CardTopBar = v);
        Toggle("Occasions (once a day, a short moment for the season: snow in winter, lanterns in Ramadan, Eid, New Year, Champions League nights)", () => _s.Occasions, v => _s.Occasions = v);
        Combo("Island skin (the resting bar while music plays: artwork, a live wave and a progress ring you can click to play / pause)", IslandSkins.Names.ToList(),
            Math.Clamp(_s.IslandSkinMode, 0, IslandSkins.Names.Count - 1), i => _s.IslandSkinMode = i);
        var lookItems = new List<string> { "A new look with every song", "A new look every hour", "A new look every day" };
        lookItems.AddRange(Looks.Names.Select(n => "Always: " + n));
        int lookSel = _s.LookMode switch
        {
            LookRotationMode.EveryTrack => 0, LookRotationMode.Hourly => 1, LookRotationMode.Daily => 2,
            _ => 3 + Math.Clamp(_s.LookIndex, 0, Looks.All.Length - 1)
        };
        Combo("Island look (visualizer shape, player background, opening animation; tray > \"New look\" tries the next one)", lookItems, lookSel, i =>
        {
            if (i <= 2) _s.LookMode = i == 0 ? LookRotationMode.EveryTrack : i == 1 ? LookRotationMode.Hourly : LookRotationMode.Daily;
            else { _s.LookMode = LookRotationMode.Fixed; _s.LookIndex = i - 3; }
        });
        var styleItems = new List<string> { $"A new style every {CompactStyles.PeriodMinutes} minutes" };
        styleItems.AddRange(CompactStyles.Names.Select(n => "Always: " + n));
        Combo("Resting pill style (glass, neon ring, capsules, aurora, minimal)", styleItems, Math.Clamp(_s.CompactStyleMode + 1, 0, styleItems.Count - 1),
            i => _s.CompactStyleMode = i - 1);
        Toggle("App-aware look (the island takes the colour and style of the app you are using)", () => _s.AppAwareLook, v => _s.AppAwareLook = v);
        Toggle("Time-of-day light (a soft glow on the island: gold morning, warm afternoon, violet dusk, blue night)", () => _s.Ambience, v => _s.Ambience = v);
        Toggle("Live Activities (a second thing going on - match, timer, call - splits off as a bubble beside the island)", () => _s.LiveBubble, v => _s.LiveBubble = v);
        Toggle("Real music bars (the bars follow the song's bass, mids and treble; the sound is analysed in memory, never recorded or sent)", () => _s.SpectrumVisualizer, v => _s.SpectrumVisualizer = v);
        Toggle("Beat glow (a light in the album's colour breathes with the bass while music plays)", () => _s.BeatGlow, v => _s.BeatGlow = v);
        Toggle("Drop-in notifications (the app's icon drops into the island before it opens)", () => _s.DropIn, v => _s.DropIn = v);
        Toggle("Morphing island (volume becomes a circle with a ring, short glances a small card)", () => _s.MorphingUI, v => _s.MorphingUI = v);
        Toggle("A different entrance per notification (mail slides in, reminders ring, warnings shake, done pops)", () => _s.NoticeMotions, v => _s.NoticeMotions = v);
        Toggle("Secret animations (try clicking the island three times...)", () => _s.SecretAnimations, v => _s.SecretAnimations = v);
        Toggle("Smart Glow (a soft light per activity, a flash for notifications, a calm breath while charging, a sweep when a download is done)", () => _s.SmartGlowEnabled, v => _s.SmartGlowEnabled = v);
        Toggle("Depth (soft shadow, glass sheen and a light edge that drift with the cursor)", () => _s.DepthEffects, v => _s.DepthEffects = v);
        Toggle("Match the screen's refresh rate (up to 120 fps while plugged in; 60 on battery)", () => _s.MatchRefreshRate, v => _s.MatchRefreshRate = v);
        Toggle("Make way (dragging or selecting across the island, or holding Ctrl over it, fades it and lets clicks through)", () => _s.MakeWay, v => _s.MakeWay = v);
        Toggle("Calm look (soft border, dimmed island while idle or paused, smoother visualizer)", () => _s.CalmLook, v => _s.CalmLook = v);
        Slider("Animation speed", 0.5, 2.0, 0.1, () => _s.AnimationSpeed, v => _s.AnimationSpeed = v, "{0:0.0}×");
        Combo("Motion (how much the island moves: Comfortable adds soft, small touches, Expressive moves more, Off keeps the plain motion; always off while a game runs or Windows shows no animations)",
            new List<string> { "Off", "Comfortable (recommended)", "Expressive" }, Math.Clamp(_s.MotionLevel, 0, 2), i => _s.MotionLevel = i);
        Group("Colour");
        Toggle("Match the album artwork (colours from the playing song's cover)", () => _s.DynamicThemes, v => _s.DynamicThemes = v);
        var themeNames = ThemeService.Themes.Keys.Append(ThemeService.CustomName).ToList();
        var themeCombo = Combo("Accent theme (used when the artwork colour is off or there is no artwork)", themeNames,
            Math.Max(0, themeNames.IndexOf(_s.ThemeName)), i => _s.ThemeName = themeNames[i]);
        ThemeService.TryParseHex(_s.CustomAccentHex, out var startColor);
        var picker = new ColorPickerControl(_s, startColor);
        picker.Committed += c =>
        {
            _s.CustomAccentHex = ThemeService.ToHex(c);
            _s.ThemeName = ThemeService.CustomName;
            int idx = themeNames.IndexOf(ThemeService.CustomName);
            if (themeCombo.SelectedIndex != idx) themeCombo.SelectedIndex = idx;
            _s.Commit();
        };
        Raw(picker, "custom accent colour picker");

        // ---------------- Island & position
        Section("Island & position", "", "Where the island rests on your screen and how it reacts to the mouse.");
        var posNames = new List<string> { "Bottom right, above the clock (quiet)", "Bottom left, above the taskbar", "Bottom centre, above the taskbar", "Top right", "Top left", "Top centre" };
        Combo("Where the island rests (bottom positions open upward)", posNames, (int)_s.Position, i =>
        {
            if ((int)_s.Position != i) { _s.Position = (IslandPosition)i; _s.OffsetX = _s.OffsetY = 0; }   // a dragged offset belongs to the old corner
        });
        var screens = System.Windows.Forms.Screen.AllScreens;
        var names = new List<string> { "Primary monitor" };
        names.AddRange(screens.Select((sc, i) => $"Monitor {i + 1} ({sc.Bounds.Width}×{sc.Bounds.Height})"));
        Combo("Monitor", names, Math.Clamp(_s.MonitorIndex + 1, 0, names.Count - 1), i => _s.MonitorIndex = i - 1);
        Slider("Island size", 0.7, 1.6, 0.05, () => _s.IslandScale, v => _s.IslandScale = v, "{0:0.00}×");
        Combo("Card size (open cards only; the resting island keeps its size)", new List<string> { "Small", "Normal", "Large" }, Math.Clamp(_s.CardSize, 0, 2), i => _s.CardSize = i);
        Toggle("Notch style (top centre only: attach the island to the top edge of the screen)", () => _s.DockToTop, v => _s.DockToTop = v);
        Toggle("Stick to the right screen edge (a slim tab; the island slides out for goals, cards and when you rest the mouse on the tab, then slides back. Pick the monitor below; drag it up or down)",
            () => _s.EdgeDock, v => { if (_s.EdgeDock != v) { _s.EdgeDock = v; _s.OffsetX = _s.OffsetY = 0; } });
        Toggle("Corner light (corner positions): the island rests as a thin L of light hugging the screen's corner and unfolds out of it for a card. Not with the right-edge dock", () => _s.CornerL, v => { if (_s.CornerL != v) { _s.CornerL = v; _s.OffsetX = _s.OffsetY = 0; } });
        Toggle("Step aside (click-through on): a click that goes through the resting island onto the app under it tucks it onto the edge, and it comes back 4 seconds after you stop", () => _s.Sidestep, v => _s.Sidestep = v);
        Toggle("Allow drag to reposition (drag the island)", () => _s.AllowDrag, v => _s.AllowDrag = v);
        Button("Reset position", () => { _s.OffsetX = 0; _s.OffsetY = 0; });
        Group("Mouse");
        Toggle("Expand when hovering", () => _s.HoverExpand, v => _s.HoverExpand = v);
        Slider("Hover delay before expanding", 0, 1000, 50, () => _s.HoverDelayMs, v => _s.HoverDelayMs = (int)Math.Round(v), "{0:0} ms");
        Toggle("Click-through (the mouse goes through the island; rest it there for a moment to open the island and click it)", () => _s.ClickThrough, v => _s.ClickThrough = v);
        Group("Visibility");
        Toggle("Always on top", () => _s.AlwaysOnTop, v => _s.AlwaysOnTop = v);
        Toggle("Hide while nothing is playing (notifications still appear)", () => _s.HideWhenIdle, v => _s.HideWhenIdle = v);
        Toggle("Hide during fullscreen games and videos", () => _s.HideInFullscreen, v => _s.HideInFullscreen = v);

        // ---------------- Media & lyrics
        Section("Media & lyrics", "", "Which players the island follows, lyrics, artwork and the visualizer.");
        Toggle("Synced lyrics (the line being sung, from lrclib.net; only the title, artist and length are sent)", () => _s.LyricsEnabled, v => _s.LyricsEnabled = v, "");
        Toggle("Show album artwork", () => _s.ShowArtwork, v => _s.ShowArtwork = v, "");
        Toggle("Cover look (the song's artwork fills the resting island, with its title and a gold progress line)", () => _s.CoverLook, v => _s.CoverLook = v);
        Toggle("Mini audio visualizer", () => _s.ShowVisualizer, v => _s.ShowVisualizer = v, "");
        Toggle("Visualizer follows the playing app (falls back to the system level)", () => _s.PerAppVisualizer, v => _s.PerAppVisualizer = v);
        Toggle("Global media hotkeys (Ctrl+Alt+Space / Left / Right)", () => _s.MediaHotkeys, v => _s.MediaHotkeys = v, "");
        Group("Sources");
        Note("The island follows whichever enabled source starts playing, keeps it while it plays, and sends Play / Pause / Next / Previous only to that source.");
        Toggle("Spotify", () => _s.SrcSpotify, v => _s.SrcSpotify = v);
        Toggle("YouTube Music (desktop app / installed web app; the browser tab is covered by Chrome / Brave)", () => _s.SrcYouTubeMusic, v => _s.SrcYouTubeMusic = v);
        Toggle("Google Chrome (tabs that publish media controls)", () => _s.SrcChrome, v => _s.SrcChrome = v);
        Toggle("Brave (tabs that publish media controls)", () => _s.SrcBrave, v => _s.SrcBrave = v);
        Toggle("VLC media player", () => _s.SrcVlc, v => _s.SrcVlc = v);
        Toggle("Other apps (Edge, Firefox and anything that publishes Windows media controls)", () => _s.SrcOther, v => _s.SrcOther = v);
        Group("VLC and Brave");
        Toggle("VLC web interface (needed for VLC 3.x)", () => _s.VlcWebEnabled, v => _s.VlcWebEnabled = v);
        Note("VLC > Tools > Preferences > Show settings: All > Interface > Main interfaces: tick \"Web\"; then Main interfaces > Lua: set a \"Lua HTTP\" password and enter it here. The password is stored encrypted (Windows DPAPI) for your user account.");
        TextField("VLC web interface port", () => _s.VlcPort.ToString(), v => { if (int.TryParse(v, out var p) && p is > 0 and < 65536) _s.VlcPort = p; }, false);
        TextField("VLC web interface password", () => _s.VlcSecret, v => _s.VlcSecret = v, true);
        Toggle("Brave extension bridge (richer than Windows media controls; 127.0.0.1 only, token protected)", () => _s.BraveBridgeEnabled, v => _s.BraveBridgeEnabled = v);
        TextField("Bridge port", () => _s.BraveBridgePort.ToString(), v => { if (int.TryParse(v, out var p) && p is >= 1024 and < 65536) _s.BraveBridgePort = p; }, false);
        Button("Copy bridge token", () => { if (string.IsNullOrEmpty(_s.BraveToken)) _s.BraveToken = BraveBridgeLogic.NewToken(); try { Clipboard.SetText(_s.BraveToken); } catch { } });
        Button("Generate a new bridge token (the extension must be updated)", () => _s.BraveToken = BraveBridgeLogic.NewToken());
        Button("Open extension folder", () =>
        {
            try
            {
                string dir = System.IO.Path.Combine(AppContext.BaseDirectory, "extension", "brave");
                if (System.IO.Directory.Exists(dir)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true })?.Dispose();
            }
            catch { }
        }, false);

        // ---------------- Football
        Section("Football", "", "Live scores, goal scorers and tables of the competitions you follow.");
        Toggle("Live football (scores from ESPN's public feed)", () => _s.FootballEnabled, v => _s.FootballEnabled = v, "⚽");
        Toggle("Edge ticker: a slim strip on the edge of the screen with the live matches, one at a time (only while a match is on; not over fullscreen or while a game is played). Rest the mouse on it and click a match to open it", () => _s.TickerEnabled, v => _s.TickerEnabled = v);
        Toggle("Edge ticker on the top edge (off: the bottom edge, just above the taskbar)", () => _s.TickerTop, v => _s.TickerTop = v);
        Toggle("Edge ticker at half width, on the side the island is not on (off: the whole edge)", () => _s.TickerHalf, v => _s.TickerHalf = v);
        Toggle("Edge ticker also when no match is live (today's kick-offs and what just finished)", () => _s.TickerAlways, v => _s.TickerAlways = v);
        Slider("Edge ticker: seconds per match", 2, 12, 1, () => _s.TickerSeconds, v => _s.TickerSeconds = (int)v, "{0:0} s");
        Toggle("Fast goals (a goal is also read from ESPN's play-by-play, which has it some seconds before the scoreboard: the card comes first, with the scorer)", () => _s.FootballFastGoals, v => _s.FootballFastGoals = v);
        Toggle("Alert for every match in my competitions (off = only my teams below)", () => _s.FootballAlertAll, v => _s.FootballAlertAll = v);
        TextField("My teams (comma separated, e.g. Liverpool, Real Madrid, Al Ahly)", () => _s.FootballTeams, v => _s.FootballTeams = v.Trim(), false);
        Toggle("Pre-match countdown with the starting line-ups (my teams; every match when no team is set)", () => _s.FootballPrematch, v => _s.FootballPrematch = v);
        Toggle("Big matches (clasicos, derbies, Egypt, giants meeting, top-four clashes: a reminder before kick-off even when your team isn't playing, and an evening card of tonight's big games)", () => _s.FootballBigMatches, v => _s.FootballBigMatches = v);
        Toggle("Derby day (El Clásico, the Cairo derby and the other great rivalries: a face-to-face card with the countdown and the last meetings, in the morning and again two hours before)", () => _s.ClasicoMode, v => _s.ClasicoMode = v);
        Toggle("Danger alerts (my team's live matches: a corner, a free kick in range or a penalty pulses the island before it's taken)", () => _s.DangerAlerts, v => _s.DangerAlerts = v);
        Slider("Countdown starts before kick-off", 5, 60, 5, () => _s.FootballPrematchMinutes, v => _s.FootballPrematchMinutes = (int)Math.Round(v), "{0:0} min");
        Toggle("Scorer photo on goal cards (Wikipedia, else the shirt with their number)", () => _s.FootballPhotos, v => _s.FootballPhotos = v);
        Toggle("Full-time stats (the full-time card turns over to possession, shots, corners and fouls)", () => _s.MatchStatsFlip, v => _s.MatchStatsFlip = v);
        Toggle("Goal replay (right after a goal, the move is replayed under the card on a 3D pitch: pass by pass with a camera on the ball, the finish into the net and a view from behind the shooter that shows where the ball went in the goal and which way the keeper dived)", () => _s.GoalDrawing, v => _s.GoalDrawing = v);
        Toggle("Replay sounds (a knock for each pass, the shot and the net; only with the island sounds on)", () => _s.GoalSounds, v => _s.GoalSounds = v);
        Toggle("My team's centre (position, form, next matches, headlines; a match-day card two hours before kick-off; tray > Widgets > My team)", () => _s.TeamCenter, v => _s.TeamCenter = v);
        Toggle("Live scores in the resting island (your match and the other live matches of the league take turns; the minute ticks)", () => _s.FootballTicker, v => _s.FootballTicker = v);
        Toggle("TV score look for the match (team colours, the score in a gold box; with music it gets its own island beside)", () => _s.TvScore, v => _s.TvScore = v);
        Group("Competitions I follow");
        foreach (var lg in Leagues.All)
        {
            var id = lg.Id;
            var dot = new SolidColorBrush(Color.FromRgb((byte)(lg.Argb >> 16), (byte)(lg.Argb >> 8), (byte)lg.Argb));
            Toggle(lg.Name, () => _s.FootballLeagues.Contains(id), v =>
            {
                var set = new HashSet<string>(_s.FootballLeagues);
                if (v) set.Add(id); else set.Remove(id);
                _s.FootballLeagues = Leagues.All.Select(l => l.Id).Where(set.Contains).ToList();   // keep a stable order
            }, "●", dot);
        }
        Note("The Egyptian Premier League is not in the free feed; Al Ahly and Zamalek appear in the CAF competitions. Goals celebrate in the competition's colour: confetti for leagues, stars for European and African club nights, fireworks for international tournaments. Tray > Widgets > Preview all effects shows them.");

        // ---------------- Discord
        Section("Discord", "", "See who is talking in your voice channel, mute and deafen from the island.");
        Toggle("Discord voice card", () => _s.DiscordEnabled, v => _s.DiscordEnabled = v);
        Note("Discord only lets apps see voice channels through an application you own. One-time setup (2 minutes): open discord.com/developers/applications > New Application (any name) > OAuth2: copy the Client ID, press \"Reset Secret\" and copy the secret, and under Redirects add http://localhost and save. Paste both below, then approve the window Discord shows. The secret and the tokens stay encrypted on this PC and are only sent to Discord.");
        TextField("Client ID (Application ID)", () => _s.DiscordClientId, v => _s.DiscordClientId = new string(v.Where(char.IsDigit).ToArray()), false);
        TextField("Client secret", () => _s.DiscordSecret, v => _s.DiscordSecret = v.Trim(), true);
        Button("Connect / authorize again", () => _bus.Publish(new PCDynamicIsland.Modules.DiscordConnectRequested()), false);

        // ---------------- Spotify up next
        Section("Spotify", "", "The next song in your queue, on the music card when you hover it.");
        Toggle("Show what's up next (hover the music card; click the line to skip to it)", () => _s.SpotifyUpNext, v => _s.SpotifyUpNext = v);
        Note("Spotify only shares your queue with an app you own. One-time setup (2 minutes): open developer.spotify.com/dashboard > Create app (any name and description); under Redirect URIs add exactly " + PCDynamicIsland.Modules.SpotifyQueueModule.RedirectUri + " and tick Web API; save, open Settings and copy the Client ID. Paste it below and press Connect: Spotify asks you to agree in your browser. No password or secret is stored; the sign-in stays encrypted on this PC and is only sent to Spotify.");
        TextField("Spotify Client ID", () => _s.SpotifyClientId, v => _s.SpotifyClientId = new string(v.Trim().Where(char.IsLetterOrDigit).ToArray()), false);
        Button("Connect Spotify", () => _bus.Publish(new PCDynamicIsland.Modules.SpotifyConnectRequested()), false);
        Button("Disconnect Spotify", () => SpotifyDisconnect?.Invoke(), false);
        Note(SpotifyStatus?.Invoke() ?? "");

        // ---------------- Widgets
        Section("Widgets", "", "Cards you can open with the mouse wheel over the island or from the tray menu.");
        Toggle("Control center (pull the island down - or up, for bottom corners - for volume, brightness, Wi-Fi, Bluetooth, Focus and Quiet)", () => _s.ControlCenter, v => _s.ControlCenter = v);
        Toggle("Weather (from open-meteo.com, animated rain, snow, storms, sun and stars)", () => _s.WeatherWidget, v => _s.WeatherWidget = v, "");
        TextField("Weather city (empty = Windows location, if allowed)", () => _s.WeatherLocation, v => _s.WeatherLocation = v.Trim(), false);
        Toggle("Show °F instead of °C", () => _s.WeatherFahrenheit, v => _s.WeatherFahrenheit = v);
        Toggle("The PC's mood in one word in the resting island (مرتاح، مشغول، سخن، مخنوق، تعبان); a click says why. A dot only while music plays", () => _s.DeviceMood, v => _s.DeviceMood = v);
        Toggle("How it really feels and what to wear (the felt temperature, humidity and a line on clothes, rain and dust)", () => _s.WeatherAdvice, v => _s.WeatherAdvice = v);
        Toggle("The line on what to wear in Egyptian Arabic (off: English)", () => _s.WeatherTipArabic, v => _s.WeatherTipArabic = v);
        Toggle("A morning line, once a day: how hot the day will feel and what to wear", () => _s.WeatherMorningTip, v => _s.WeatherMorningTip = v);
        Toggle("Rain and dust storm alerts (rain coming in the next hour, a thunderstorm, a dust storm, and when it's over; the island itself shows the rain or the dust while it lasts)", () => _s.SkyWatch, v => _s.SkyWatch = v);
        Slider("Weather refresh every", 10, 180, 10, () => _s.WeatherIntervalMinutes, v => _s.WeatherIntervalMinutes = (int)v, "{0:0} min");
        Toggle("Coloured weather icons", () => _s.ColoredWeatherIcons, v => _s.ColoredWeatherIcons = v);
        Group("PC");
        Toggle("Temperatures (CPU / GPU from Argus Monitor: its Data API, or on older versions Settings > Logging > log measurements to CSV every 10 s)", () => _s.ThermalWidget, v => _s.ThermalWidget = v, "");
        Slider("Warn when CPU or GPU stays above", 60, 105, 1, () => _s.ThermalAlertC, v => _s.ThermalAlertC = (int)v, "{0:0} °C");
        Toggle("System (CPU / RAM; sampled only while shown)", () => _s.SystemWidget, v => _s.SystemWidget = v, "");
        Toggle("GPU (load and video memory; sampled only while shown)", () => _s.GpuWidget, v => _s.GpuWidget = v);
        Toggle("Brightness (external monitors via DDC/CI)", () => _s.BrightnessWidget, v => _s.BrightnessWidget = v, "");
        Slider("Brightness step", 5, 25, 5, () => _s.BrightnessStep, v => _s.BrightnessStep = (int)v, "{0:0} %");
        Toggle("Network speed", () => _s.NetworkWidget, v => _s.NetworkWidget = v, "");
        Toggle("Live network speed in the compact island (samples once per second while on)", () => _s.NetworkLiveChip, v => _s.NetworkLiveChip = v);
        Toggle("Smart network chip (only while something is downloading or uploading, and only the busy direction)", () => _s.NetChipSmart, v => _s.NetChipSmart = v);
        Toggle("Network connect / disconnect notifications", () => _s.NetworkNotifications, v => _s.NetworkNotifications = v);
        Group("Battery");
        Toggle("Battery (with a charging animation when you plug in)", () => _s.BatteryWidget, v => _s.BatteryWidget = v, "");
        Toggle("Battery notifications (plugged / unplugged / low)", () => _s.BatteryNotifications, v => _s.BatteryNotifications = v);
        Toggle("Always show the battery percentage (hidden on PCs without a battery)", () => _s.AlwaysShowBattery, v => _s.AlwaysShowBattery = v);
        Slider("Low battery warning at", 5, 50, 5, () => _s.BatteryLowPercent, v => _s.BatteryLowPercent = (int)v, "{0:0} %");
        Group("Handy");
        Toggle("File shelf (drop files on the island, drag them out anywhere; nothing is copied or moved)", () => _s.ShelfEnabled, v => _s.ShelfEnabled = v, "");
        Toggle("Quick timer (tray > Timer, or PCDynamicIsland.exe --timer 10m)", () => _s.QuickTimerEnabled, v => _s.QuickTimerEnabled = v, "");
        Toggle("Clipboard preview (text only; memory only; passwords and tokens are hidden)", () => _s.ClipboardPreview, v => _s.ClipboardPreview = v, "");
        Toggle("Notification history (last 20, memory only)", () => _s.NotificationHistoryEnabled, v => _s.NotificationHistoryEnabled = v, "");
        Toggle("Show the app's own icon on notifications (WhatsApp, Discord, Teams...)", () => _s.AppIconsInNotices, v => _s.AppIconsInNotices = v);
        Toggle("Verification codes (a notification with a one-time code gets a big Copy button; the code stays out of Windows' clipboard history)", () => _s.OtpCodes, v => _s.OtpCodes = v);
        Toggle("Microphone / camera in-use indicator", () => _s.PrivacyIndicator, v => _s.PrivacyIndicator = v, "");
        Combo("Tray icon", new List<string> { "Island (the little black island)", "Gem (marble with a gold vein)", "Gold ring" }, Math.Clamp(_s.TrayIconStyle, 0, 2), i => _s.TrayIconStyle = i);
        Toggle("Animate the tray icon (a spark round the rim, bars with the music, a ball for a goal, a dot for a notification)", () => _s.TrayAnimation, v => _s.TrayAnimation = v);
        Toggle("The tray icon's rim follows the PC (orange battery low, red critical, grey hidden)", () => _s.ColoredTrayIcon, v => _s.ColoredTrayIcon = v);

        // ---------------- Calendar
        Section("Calendar", "", "Your next meeting with a countdown and a Join button.");
        Note("Google Calendar: Settings > your calendar > \"Secret address in iCal format\". Outlook: Settings > Calendar > Shared calendars > Publish > ICS link. The link is stored encrypted for your Windows account and only that address is contacted (every 10 minutes). Leave it empty to turn the calendar off.");
        TextField("iCal link", () => _s.CalendarUrl, v => _s.CalendarUrl = v.Trim(), true);
        Slider("Alert before a meeting", 0, 30, 1, () => _s.CalendarAlertMinutes, v => _s.CalendarAlertMinutes = (int)v, "{0:0} min");

        // ---------------- Focus & reminders
        Section("Focus & reminders", "", "Pomodoro focus sessions and quick reminders.");
        Toggle("Focus timer", () => _s.FocusTimer, v => _s.FocusTimer = v);
        Toggle("Focus hotkey Ctrl+Alt+F (start / pause)", () => _s.FocusHotkey, v => _s.FocusHotkey = v);
        Slider("Work session", 1, 120, 1, () => _s.FocusWorkMinutes, v => _s.FocusWorkMinutes = (int)v, "{0:0} min");
        Slider("Short break", 1, 30, 1, () => _s.FocusBreakMinutes, v => _s.FocusBreakMinutes = (int)v, "{0:0} min");
        Slider("Long break", 5, 60, 5, () => _s.FocusLongBreakMinutes, v => _s.FocusLongBreakMinutes = (int)v, "{0:0} min");
        Slider("Long break after", 2, 8, 1, () => _s.FocusSessionsBeforeLong, v => _s.FocusSessionsBeforeLong = (int)v, "{0:0} sessions");
        Toggle("Start the next phase automatically", () => _s.FocusAutoStartNext, v => _s.FocusAutoStartNext = v);
        Toggle("Play a sound when a phase ends", () => _s.FocusSound, v => _s.FocusSound = v);
        Group("Reminders");
        Note("Type e.g. \"10m stretch\", \"1h30m call mum\" or \"14:30 stand-up\" (a bare number means minutes; up to 7 days ahead). From a terminal: PCDynamicIsland.exe --remind 10m \"stretch\".");
        var reminderBox = AddBox("New reminder");
        void AddReminder()
        {
            if (string.IsNullOrWhiteSpace(reminderBox.Text)) return;
            _bus.Publish(new ReminderRequested(reminderBox.Text.Trim()));
            reminderBox.Clear();
        }
        reminderBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) AddReminder(); };
        Button("Add reminder", AddReminder, false);

        // ---------------- Devices
        Section("Devices", "", "Battery of your wireless mouse and headphones.");
        Note("Mouse: Logitech G HUB and direct HID++ (G305 on its LIGHTSPEED receiver) plus Bluetooth. Headphones: the battery value Windows exposes for paired Bluetooth devices. Nothing is estimated: if a level is not reported, the card says so.");
        Toggle("Mouse battery", () => _s.MouseBatteryWidget, v => _s.MouseBatteryWidget = v, "");
        Toggle("Mouse notifications (low battery, connect / disconnect)", () => _s.MouseBatteryNotifications, v => _s.MouseBatteryNotifications = v);
        Slider("Mouse low battery at", 5, 50, 5, () => _s.MouseLowPercent, v => _s.MouseLowPercent = (int)v, "{0:0} %");
        Toggle("Source: Logitech HID++ (direct, receiver)", () => _s.MouseUseHidpp, v => _s.MouseUseHidpp = v);
        Toggle("Source: Logitech G HUB (if running)", () => _s.MouseUseGHub, v => _s.MouseUseGHub = v);
        Toggle("Source: Windows Bluetooth", () => _s.MouseUseBluetooth, v => _s.MouseUseBluetooth = v);
        Group("Headphones");
        Toggle("Headphones battery", () => _s.HeadsetBatteryWidget, v => _s.HeadsetBatteryWidget = v, "");
        Toggle("Headphones notifications (low battery, connect / disconnect)", () => _s.HeadsetBatteryNotifications, v => _s.HeadsetBatteryNotifications = v);
        Toggle("Connect animation (when Bluetooth headphones connect: a connect ring, then their battery if Windows reports it)", () => _s.HeadphonesCard, v => _s.HeadphonesCard = v);
        Slider("Headphones low battery at", 5, 50, 5, () => _s.HeadsetLowPercent, v => _s.HeadsetLowPercent = (int)v, "{0:0} %");

        Group("RGB lighting");
        Toggle("Light up my keyboard, mouse and PC (your team's moments: a goal sweeps its colours, a yellow or red card rises in the middle of the keys, a penalty beats on the spot then flies into the corner, full time waves for a win; a ping spike blinks red, heat breathes orange, a finished download sweeps green; your own lighting comes back after)", () => _s.RgbLighting, v => _s.RgbLighting = v);
        Toggle("Volume and brightness fill the keys like a slider when you change them", () => _s.RgbVolume, v => _s.RgbVolume = v);
        Toggle("Lights breathe with the music (album colour, with the bass; not while you play a game)", () => _s.RgbMusic, v => _s.RgbMusic = v);
        Toggle("Notifications flash their app's colour (never at quiet hours)", () => _s.RgbNotifications, v => _s.RgbNotifications = v);
        Note(LightsStatus?.Invoke() ?? "");
        Note("Works with OpenRGB (free, almost every brand: motherboard, RAM, graphics card, keyboards, mice, strips) - open it, turn on SDK Server (port 6742), and let it start with Windows. Logitech devices also work through G HUB (Settings > \"Allow games and applications to control my lighting\").");
        Button("Test the lights", () => TestLights?.Invoke(), false);

        // ---------------- Smart features
        Section("Smart features", "", "When the island opens by itself, notifications and battery-friendly behaviour.");
        Toggle("Gaming center (notices your games: ping, temperatures and GPU load while you play, a heat warning, and a report when you quit)", () => _s.GameCenter, v => _s.GameCenter = v);
        Toggle("Boost while gaming (Windows' High performance power plan while a game runs; your own plan comes back when you quit)", () => _s.GameBoost, v => _s.GameBoost = v);
        Toggle("Who's eating the internet (when your ping jumps in a game: which app is downloading - Steam, Windows Update... - or whether it's your home network or the internet; Ctrl+Alt+P pauses it until you quit)", () => _s.NetHogAlerts, v => _s.NetHogAlerts = v);
        Toggle("Pause downloaders by themselves while I play (Steam, Epic, torrents, OneDrive...; never the launcher your game needs; they carry on afterwards)", () => _s.AutoPauseDownloads, v => _s.AutoPauseDownloads = v);
        Toggle("Game dashboard (while a game runs, big FPS, heat, ping, Discord and scores on your second screen; the × closes it for that game)", () => _s.GameDashboard, v => _s.GameDashboard = v);
        Toggle("Crash help (a game crashes: why, from Windows' event log, and what to try, in Arabic)", () => _s.CrashHelp, v => _s.CrashHelp = v);
        Toggle("In-game bar (a slim capsule over fullscreen games: FPS, CPU and GPU load and heat, ping, who's talking on Discord, the time; goals and a low mouse battery slide in. The island itself rests while you play)", () => _s.GameBar, v => _s.GameBar = v);
        Combo("In-game bar corner", GameBarLogic.CornerNames.ToList(), Math.Clamp(_s.GameBarCorner, 0, 4), i => _s.GameBarCorner = i);
        Note(FpsStatus?.Invoke() ?? "");
        Toggle("Important game alerts over fullscreen games (ping and heat; a few seconds, never takes the focus)", () => _s.GameAlertsOverGames, v => _s.GameAlertsOverGames = v);
        Toggle("Island IQ (learns which cards you open and which you ignore: what opens, what only glances, what just drops in, how long it stays, which button comes first; kept on this PC)", () => _s.IslandIQ, v => _s.IslandIQ = v);
        var learned = IslandIQ.Current?.Explain() ?? new List<string>();
        Note(learned.Count > 0 ? "Island IQ has learned:\n" + string.Join("\n", learned) : "Island IQ is still learning - it needs a few cards from each app first.");
        Button("Forget what Island IQ learned", () => _bus.Publish(new IQResetRequested()), false);
        Toggle("Smart Awareness (games: only what matters, the rest waits for after the game; films: small glances; deep work: waits for a pause in your typing)", () => _s.SmartAwareness, v => _s.SmartAwareness = v);
        Toggle("Appointments in messages (\"tomorrow at 8\", \"الخميس الساعة 9\") offer Add to calendar / Remind me", () => _s.AppointmentSuggest, v => _s.AppointmentSuggest = v);
        Toggle("Island sounds (goal, reminder, timer, download, welcome back; quiet during calls, focus and at night)", () => _s.SoundCues, v => _s.SoundCues = v);
        Toggle("Weekly doctor (once a week: start-up programs, disk space, heat and dust, crashes, with a report in Arabic)", () => _s.WeeklyDoctor, v => _s.WeeklyDoctor = v);
        Toggle("Ask your PC on Ctrl+Alt+Q (questions in Arabic or English, answered from this PC)", () => _s.AskHotkey, v => _s.AskHotkey = v);
        Toggle("Sum up the article on Ctrl+Alt+S (the page in the browser, or the copied link or text)", () => _s.SummarizeHotkey, v => _s.SummarizeHotkey = v);
        Toggle("Summaries written by the model on this PC (with Ollama installed; nothing leaves the PC; never during a game)", () => _s.LocalAiSummaries, v => _s.LocalAiSummaries = v);
        Toggle("Let that model answer questions Ask your PC doesn't know", () => _s.LocalAiAnswers, v => _s.LocalAiAnswers = v);
        Slider("Sound volume", 0, 100, 5, () => _s.SoundVolume, v => _s.SoundVolume = (int)Math.Round(v), "{0:0}%");
        Slider("Night starts (only timers / reminders sound)", 18, 24, 1, () => _s.QuietHoursStart, v => _s.QuietHoursStart = (int)Math.Round(v) % 24, "{0:00}:00");
        Slider("Night ends", 5, 11, 1, () => _s.QuietHoursEnd, v => _s.QuietHoursEnd = (int)Math.Round(v), "{0:00}:00");
        Toggle("Away mode (screen locked or no input: nothing pops up; one summary of what happened when you're back)", () => _s.AwayDigest, v => _s.AwayDigest = v);
        Slider("Away after no input for", 2, 30, 1, () => _s.AwayMinutes, v => _s.AwayMinutes = (int)Math.Round(v), "{0:0} min");
        Toggle("Quiet during calls (while the microphone is in use only meetings, timers, reminders and warnings pop up)", () => _s.AutoQuietOnCall, v => _s.AutoQuietOnCall = v);
        Toggle("Lower music and videos during calls (the call itself is never touched), restore afterwards", () => _s.CallDucking, v => _s.CallDucking = v);
        Toggle("Smart clipboard (copied codes, meeting links, tracking numbers and prices get a helpful card; on this PC only)", () => _s.SmartClipboard, v => _s.SmartClipboard = v);
        Toggle("Translate copied English sentences to Arabic (sends the copied sentence to the MyMemory translation service)", () => _s.ClipTranslate, v => _s.ClipTranslate = v);
        Toggle("Learn my habits (usual apps at this time, my focus hour, late nights, hotter than usual - kept on this PC)", () => _s.HabitTips, v => _s.HabitTips = v);
        Toggle("Internet doctor (when the connection drops: router or provider? and when it's back)", () => _s.NetDoctor, v => _s.NetDoctor = v);
        Toggle("Warn before a drive fills up", () => _s.DiskWatch, v => _s.DiskWatch = v);
        Slider("Suggest a break after (0 = never)", 0, 120, 5, () => _s.BreakMinutes, v => _s.BreakMinutes = (int)Math.Round(v), "{0:0} min");
        Toggle("Morning brief (first use each morning: weather, meetings, matches, reminders)", () => _s.MorningBriefEnabled, v => _s.MorningBriefEnabled = v);
        Toggle("Finished downloads (open, show in folder, or drag the file straight out of the island)", () => _s.DownloadCards, v => _s.DownloadCards = v);
        Toggle("Quick note / reminder box (Ctrl+Alt+N: \"10m stretch\", \"18:30 call mum\" or just a note)", () => _s.QuickInput, v => _s.QuickInput = v);
        Toggle("Fix the keyboard language (select text typed on the wrong layout, press Ctrl+Alt+K: \"hgsghl\" becomes \"السلام\" and the other way round; Arabic digits become 0-9)", () => _s.LayoutFixHotkey, v => _s.LayoutFixHotkey = v);
        Toggle("Free games on Epic (a card when the week's free games change)", () => _s.EpicFreeGames, v => _s.EpicFreeGames = v);
        Group("Two screens and games");
        Toggle("Keep the mouse on the game's screen (a game that fills its screen holds the mouse there; Ctrl+Alt+L lets go and takes it back)", () => _s.MouseLock, v => _s.MouseLock = v);
        Toggle("My games in the island (open it and your installed games are in a row under the player; one click starts one)", () => _s.GamesInIsland, v => _s.GamesInIsland = v);
        Toggle("Game wheel on Ctrl+Alt+G (your Steam, Epic, Riot, EA and Ubisoft games on a wheel; a click starts one)", () => _s.GameWheelHotkey, v => _s.GameWheelHotkey = v);
        Group("Safety and memory");
        Toggle("Warn about fake links (a copied or received link that imitates a known site, hides its address or is shortened; right-click the island, drag a link onto it or press Ctrl+Alt+U to check any link; with clipboard preview on, a copied link is answered by itself)", () => _s.LinkCheck, v => _s.LinkCheck = v);
        Toggle("Also ask Cloudflare (its free security DNS knows phishing and virus sites; only the site's name is sent, never the full link; no account needed)", () => _s.LinkCheckCloudflare, v => _s.LinkCheckCloudflare = v);
        Toggle("Your PC's memory (messages the island showed, links you copied and downloads, for 30 days, encrypted on this PC; ask with Ctrl+Alt+M)", () => _s.DeviceMemory, v => _s.DeviceMemory = v);
        Button("Forget everything in the memory", () => ForgetMemory?.Invoke(), false);
        Group("Claude Code");
        var claude = new TextBlock { Text = ClaudeStatus?.Invoke() ?? "", Foreground = Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap, FlowDirection = FlowDirection.RightToLeft, HorizontalAlignment = HorizontalAlignment.Left };
        Note("Get a card when Claude Code finishes or waits for you while you're doing something else. Connect adds two hooks (Stop and Notification) to your Claude Code settings file; they only tell the island, and a copy of the file as it was is kept beside it.");
        Raw(claude, "claude code status");
        Button("Connect Claude Code", () => claude.Text = ClaudeConnect?.Invoke() ?? "", false);
        Button("Disconnect Claude Code", () => claude.Text = ClaudeDisconnect?.Invoke() ?? "", false);
        Group("More");
        Toggle("Tell me when someone downloads this app (checks the GitHub release counts every 3 hours; for whoever publishes it)", () => _s.DownloadCounter, v => _s.DownloadCounter = v);
        Toggle("Iftar cannon in Ramadan (countdown in the island, the cannon at maghrib, a suhoor reminder; times for your weather city, else Cairo)", () => _s.RamadanCannon, v => _s.RamadanCannon = v);
        Slider("Ramadan starts, against the calculated calendar", -1, 1, 1, () => _s.RamadanDayShift, v => _s.RamadanDayShift = (int)Math.Round(v), "{0:+0;-0;0} day");
        Toggle("Focus garden (a palm grows with every finished focus session)", () => _s.FocusGarden, v => _s.FocusGarden = v);
        Toggle("Open the match room by itself (two or more live matches and a free second screen)", () => _s.MatchRoomAuto, v => _s.MatchRoomAuto = v);
        Toggle("Focus guard (one gentle nudge when a chat or game app opens during a focus session)", () => _s.FocusGuardEnabled, v => _s.FocusGuardEnabled = v);
        Toggle("Evening recap (time per app and focus sessions; counted only on this PC)", () => _s.UsageSummary, v => _s.UsageSummary = v);
        Slider("Recap time", 17, 23, 1, () => _s.SummaryHour, v => _s.SummaryHour = (int)Math.Round(v), "{0:00}:00");
        Toggle("Smart expansion (open by itself for new songs, notifications and alerts)", () => _s.SmartExpansion, v => _s.SmartExpansion = v);
        Slider("Auto-collapse after", 2, 15, 1, () => _s.AutoCollapseSeconds, v => _s.AutoCollapseSeconds = v, "{0:0} s");
        Toggle("Volume notifications", () => _s.VolumeNotifications, v => _s.VolumeNotifications = v);
        Toggle("Audio device notifications", () => _s.DeviceNotifications, v => _s.DeviceNotifications = v);
        Toggle("Windows notifications (experimental; may need the MSIX package)", () => _s.WindowsNotifications, v => _s.WindowsNotifications = v);
        Slider("Notification duration", 2, 12, 1, () => _s.NotificationSeconds, v => _s.NotificationSeconds = v, "{0:0} s");
        Button("Send test notification", () =>
            _bus.Publish(new NotificationPosted("Test notification", "Sent from the settings window", "settings", _s.NotificationSeconds)), save: false);
        Group("Adaptive");
        Toggle("On battery: hide the visualizer and shorten animations", () => _s.AdaptiveEffects, v => _s.AdaptiveEffects = v);
        Slider("...when the battery is at or below", 10, 60, 5, () => _s.AdaptiveLowBatteryPercent, v => _s.AdaptiveLowBatteryPercent = (int)v, "{0:0} %");
        Toggle("Reduce effects while Windows Battery Saver is on", () => _s.AdaptiveBatterySaver, v => _s.AdaptiveBatterySaver = v);
        Toggle("Reduce effects after a period without keyboard / mouse input", () => _s.AdaptiveIdleReduce, v => _s.AdaptiveIdleReduce = v);
        Slider("...idle minutes", 1, 60, 1, () => _s.AdaptiveIdleMinutes, v => _s.AdaptiveIdleMinutes = (int)v, "{0:0} min");
        Toggle("Dim the island at night", () => _s.AdaptiveNightDim, v => _s.AdaptiveNightDim = v);
        Slider("...night starts at", 0, 23, 1, () => _s.AdaptiveNightStartHour, v => _s.AdaptiveNightStartHour = (int)v, "{0:0}:00");
        Slider("...night ends at", 0, 23, 1, () => _s.AdaptiveNightEndHour, v => _s.AdaptiveNightEndHour = (int)v, "{0:0}:00");
        Group("Performance");
        Note("Animations are time-based (durations stay constant under load; frames may drop). \"Run performance diagnostics\" measures real frame times, CPU and memory for about 20 seconds and saves a report in the log folder.");
        TextField("Animation frame-rate cap (0 = default 60; 30-240; restart required)", () => _s.AnimationFrameRate.ToString(), v => { if (int.TryParse(v, out var f) && (f == 0 || f is >= 30 and <= 240)) _s.AnimationFrameRate = f; }, false);
        Button("Run performance diagnostics", () => _bus.Publish(new PerfRequested()), false);

        // ---------------- Launcher & profiles
        Section("Launcher & profiles", "", "Start your apps from the island and switch whole setups at once.");
        Toggle("App launcher (tray > Launcher, island page, --launch \"Name\")", () => _s.LauncherEnabled, v => _s.LauncherEnabled = v);
        Note("Only the apps you add here can ever be started. Add the full path of the .exe (or a shortcut) and optional arguments.");
        var launchList = new TextBlock { Foreground = Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var launchRemove = new ComboBox { Width = 300 };
        void RefreshLaunch()
        {
            launchList.Text = _s.LauncherItems.Count == 0 ? "No apps added yet." : string.Join("\n", _s.LauncherItems.Select(i => $"• {i.Name}  →  {i.Path}"));
            launchRemove.ItemsSource = _s.LauncherItems.Select(i => i.Name).ToList();
        }
        Raw(launchList, "launcher apps");
        var lName = AddBox("Name"); var lPath = AddBox("Path to .exe / shortcut"); var lArgs = AddBox("Arguments (optional)");
        var launchMsg = new TextBlock { Foreground = Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        Button("Add app", () =>
        {
            string? err = LauncherLogic.Add(_s.LauncherItems, new LauncherItem { Name = lName.Text, Path = lPath.Text, Arguments = lArgs.Text }, System.IO.File.Exists);
            launchMsg.Text = err ?? "Added.";
            if (err == null) { lName.Clear(); lPath.Clear(); lArgs.Clear(); }
            RefreshLaunch();
        });
        Raw(launchMsg);
        Row("Remove an app", launchRemove);
        Button("Remove selected app", () => { if (launchRemove.SelectedItem is string n) LauncherLogic.Remove(_s.LauncherItems, n); RefreshLaunch(); });
        RefreshLaunch();
        Group("Profiles");
        Note("A profile stores your widget / animation / notification settings (not your position, paths or tokens). Switch here, from the tray (Profiles) or a terminal: PCDynamicIsland.exe --profile \"Gaming\".");
        var store = new ProfileStore();
        var profCombo = new ComboBox { Width = 300 };
        var profMsg = new TextBlock { Foreground = Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        void RefreshProfiles() { profCombo.ItemsSource = store.List().ToList(); profCombo.SelectedItem = _s.ActiveProfile; profMsg.Text = _s.ActiveProfile.Length > 0 ? $"Active profile: {_s.ActiveProfile}" : "No profile applied."; }
        Row("Profile", profCombo);
        Button("Switch to selected profile", () => { if (profCombo.SelectedItem is string n) store.Switch(n, _s); RefreshProfiles(); }, false);
        var pName = AddBox("Save the current settings as");
        Button("Save current settings as profile", () =>
        {
            string n = ProfileLogic.SafeName(pName.Text);
            profMsg.Text = n.Length == 0 ? "Enter a name." : store.Save(n, _s) ? $"Saved \"{n}\"." : "Could not save (built-in names cannot be overwritten).";
            RefreshProfiles();
        }, false);
        Button("Delete selected profile", () => { if (profCombo.SelectedItem is string n) profMsg.Text = store.Delete(n) ? "Deleted." : "Built-in profiles cannot be deleted."; RefreshProfiles(); }, false);
        Raw(profMsg);
        Toggle("Automatic switching (fullscreen game -> Gaming, low battery -> Battery saver; restored afterwards)", () => _s.AutoProfileSwitch, v => _s.AutoProfileSwitch = v);
        RefreshProfiles();

        // ---------------- General & updates
        Section("General & updates", "", "Startup, tray icon and automatic updates from GitHub.");
        Toggle("Start with Windows", () => _s.StartWithWindows, v => _s.StartWithWindows = v, "");
        Toggle("Show the tray icon (relaunch the app to reopen settings if hidden)", () => _s.ShowTrayIcon, v => _s.ShowTrayIcon = v);
        Group("Updates");
        Note("New versions are built automatically on GitHub; the island downloads, verifies (SHA-256) and installs them by itself, so you never reinstall by hand.");
        TextField("GitHub repository (owner/repo)", () => _s.UpdateRepo, v => _s.UpdateRepo = v.Trim(), false);
        Note("The repository is private, so the island needs a read-only token: github.com > Settings > Developer settings > Fine-grained tokens > Generate new token > Repository access: only PCDynamicIsland > Permissions: Contents = Read-only. Paste it below; it is stored encrypted for your Windows account and only sent to api.github.com.");
        TextField("GitHub token (read-only)", () => _s.UpdateToken, v => _s.UpdateToken = v.Trim(), true);
        Toggle("Install updates automatically (the island restarts by itself)", () => _s.UpdateAutoInstall, v => _s.UpdateAutoInstall = v);
        Toggle("Check for updates automatically", () => _s.UpdateCheckOnStart, v => _s.UpdateCheckOnStart = v);
        Toggle("Include pre-releases", () => _s.UpdateIncludePrereleases, v => _s.UpdateIncludePrereleases = v);
        Slider("Check for updates every", 1, 168, 1, () => _s.UpdateCheckIntervalHours, v => _s.UpdateCheckIntervalHours = (int)v, "{0:0} h");
        Button("Check for updates now", () => _bus.Publish(new UpdateRequested()), false);
    }

    /// <summary>Tiny helper so a filled circle can be declared inline.</summary>
    private readonly struct Ellipse
    {
        public readonly System.Windows.Shapes.Ellipse Shape;
        public Ellipse(double size, Brush fill) => Shape = new System.Windows.Shapes.Ellipse { Width = size, Height = size, Fill = fill, VerticalAlignment = VerticalAlignment.Center };
        public HorizontalAlignment HorizontalAlignment { init => Shape.HorizontalAlignment = value; }
        public Thickness Margin { init => Shape.Margin = value; }
    }
}
