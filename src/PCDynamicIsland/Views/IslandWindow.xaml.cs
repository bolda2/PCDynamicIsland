using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;

namespace PCDynamicIsland.Views;

public enum IslandMode { Compact, Media, Volume, Notice, Widget }

public partial class IslandWindow : Window, IIslandPresenter
{
    private readonly AppSettings _s;
    private readonly IMediaControl _media;
    private IntPtr _hwnd;
    private IslandMode _mode = IslandMode.Compact;
    private Size _lastTarget = new(0, 0);
    private MediaInfo _info = MediaInfo.Idle;
    private Color? _dynamicAccent;
    private ImageSource? _shownArt;
    private readonly SolidColorBrush _accent = new(Color.FromRgb(0x5A, 0xC8, 0xFA));
    private readonly SolidColorBrush _border = new(Color.FromArgb(0x70, 0x5A, 0xC8, 0xFA));
    private double _winW = 112, _winH = 40;          // window size in DIPs at scale 1.0 (pill + 8)
    private readonly Dictionary<IslandMode, FrameworkElement> _panels;
    private readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _vizTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private DateTime _lastViz = DateTime.UtcNow;
    private Point _downPoint;
    private bool _dragged, _dragging, _dpiGuard, _hovering;
    private IslandKind _widgetKind;
    private IslandRequest? _widgetReq;
    private bool _widgetExpanded;
    private double _widgetH = 68, _widgetW = 380;
    private BatteryChip? _batChip; private NetChip? _netChip;
    private bool _chipsVisible; private double _chipsW;
    private uint _batArgb; private static readonly System.Collections.Generic.Dictionary<uint, SolidColorBrush> ChipBrushes = new();
    private IslandKind? _reportedWidget;
    private string? _badge;
    private readonly SolidColorBrush _barBrush = new(Color.FromRgb(0x5A, 0xC8, 0xFA));

    private IslandLook _look = Looks.All[0];
    private double _ambientLevel = 0.75;
    private Brush? _backdropBrush;
    private IReadOnlyList<LrcLine>? _lyrics;
    private string _lyricsKey = "";
    private int _lyricIdx = -2;
    private bool _dragOut, _tileArmed;
    private Point _tileDown;

    public IslandMode Mode => _mode;
    public IslandLook Look => _look;
    /// <summary>Files are being dragged over the island (shelf drop target).</summary>
    public event Action? FileDragEnter;
    /// <summary>Files were dropped on the island.</summary>
    public event Action<string[]>? FilesDropped;
    /// <summary>Data to drag out of the widget tile (shelf card); null = nothing to drag.</summary>
    public Func<IslandKind, DataObject?>? DragOutProvider { get; set; }
    /// <summary>Raised when the widget card on screen changes (null = no widget). Modules sample on demand from this.</summary>
    public event Action<IslandKind?>? ActiveWidgetChanged;
    /// <summary>Mouse wheel over the island: -1 previous page, +1 next page.</summary>
    public event Action<int>? PageScroll;
    /// <summary>Global hotkey Ctrl+Alt+F (raised on the UI thread).</summary>
    public event Action? FocusHotkey;

    public Func<float>? PeakProvider { get; set; }
    /// <summary>Per-app audio level for a media source (see AppSettings.PerAppVisualizer); null result = use PeakProvider.</summary>
    public Func<MediaSource, float>? AppPeakProvider { get; set; }
    private bool _effectsReduced;
    /// <summary>Adaptive effects: true on low battery - hides the visualizer and shortens animations.</summary>
    public bool EffectsReduced
    {
        get => _effectsReduced;
        set { if (_effectsReduced == value) return; _effectsReduced = value; UpdateMedia(_info); UpdateTimers(); }
    }
    /// <summary>Adaptive night dim: window opacity multiplier (1 = none). Applied to the whole layered window, no per-frame cost.</summary>
    public double AdaptiveDim { get => Opacity; set { double v = Math.Clamp(value, 0.3, 1.0); if (Math.Abs(Opacity - v) > 0.001) Opacity = v; } }
    public SmartExpansionManager? Manager { get; set; }

    public IslandWindow(AppSettings settings, IMediaControl media)
    {
        _s = settings; _media = media;
        InitializeComponent();
        _panels = new()
        {
            [IslandMode.Compact] = CompactPanel, [IslandMode.Media] = MediaPanel,
            [IslandMode.Volume] = VolumePanel, [IslandMode.Notice] = NoticePanel, [IslandMode.Widget] = WidgetPanel
        };

        Pill.BorderBrush = _border;
        ProgressFill.Background = _accent; VolFill.Background = _accent;
        StatusText.Foreground = _accent; CompactViz.Fill = _accent; MediaViz.Fill = _accent;
        Pill.SizeChanged += (_, _) => ApplyCorners();

        SourceInitialized += OnSourceInitialized;
        IsVisibleChanged += (_, _) => UpdateTimers();
        _progressTimer.Tick += (_, _) => UpdateProgress();
        _vizTimer.Tick += VizTick;

        Pill.MouseEnter += (_, _) => { _hovering = true; UpdateIdleVisibility(); Manager?.HoverEnter(); };
        Pill.MouseLeave += (_, _) => { _hovering = false; UpdateIdleVisibility(); Manager?.HoverLeave(); };
        Pill.MouseLeftButtonDown += (_, e) => { _downPoint = e.GetPosition(this); _dragged = false; };
        Pill.MouseMove += Pill_MouseMove;
        Pill.MouseWheel += (_, e) => { PageScroll?.Invoke(e.Delta > 0 ? -1 : 1); e.Handled = true; };
        WidgetBtn1.Click += (_, _) => { try { _widgetReq?.OnAction1?.Invoke(); } catch (Exception ex) { Logger.Error("Widget action failed", ex); } };
        WidgetBtn2.Click += (_, _) =>
        {
            if (_widgetReq == null) return;
            if (_widgetReq.Expandable) { _widgetExpanded = !_widgetExpanded; UpdateWidget(_widgetReq); Transition(IslandMode.Widget); }
            else try { _widgetReq.OnAction2?.Invoke(); } catch (Exception ex) { Logger.Error("Widget action failed", ex); }
        };
        WidgetBarFill.Background = _barBrush;
        StatusText.TextTrimming = TextTrimming.CharacterEllipsis;

        // file shelf: drop files on the island, drag them out of the card's tile
        Pill.DragEnter += OnDragOverPill;
        Pill.DragOver += OnDragOverPill;
        Pill.Drop += (_, e) =>
        {
            e.Handled = true;
            if (_dragOut || !_s.ShelfEnabled) return;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) FilesDropped?.Invoke(f);
        };
        WidgetTile.PreviewMouseLeftButtonDown += (_, e) => { _tileDown = e.GetPosition(this); _tileArmed = true; };
        WidgetTile.PreviewMouseMove += (_, e) =>
        {
            if (!_tileArmed) return;
            if (e.LeftButton != MouseButtonState.Pressed) { _tileArmed = false; return; }
            var p = e.GetPosition(this);
            if (Math.Abs(p.X - _tileDown.X) + Math.Abs(p.Y - _tileDown.Y) < 6) return;
            _tileArmed = false;
            var data = DragOutProvider?.Invoke(_widgetKind);
            if (data == null) return;
            e.Handled = true; _dragged = true; _dragOut = true;
            try { DragDrop.DoDragDrop(WidgetTile, data, DragDropEffects.Copy); }
            catch (Exception ex) { Logger.Error("Drag out failed", ex); }
            finally { _dragOut = false; }
        };
        Pill.MouseLeftButtonUp += (_, _) => { if (!_dragged) Manager?.ClickToggle(); _dragged = false; };

        PrevBtn.Click += (_, _) => Fire(_media.PreviousAsync);
        NextBtn.Click += (_, _) => Fire(_media.NextAsync);
        PlayBtn.Click += (_, _) => Fire(_media.PlayPauseAsync);
        ProgressHost.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (!_info.CanSeek || ProgressHost.ActualWidth <= 0) return;
            double r = Math.Clamp(e.GetPosition(ProgressHost).X / ProgressHost.ActualWidth, 0, 1);
            var target = TimeSpan.FromTicks((long)(r * _info.Duration.Ticks));
            Fire(() => _media.SeekAsync(target));
        };
        ProgressHost.MouseLeftButtonUp += (_, e) => e.Handled = true;

        UpdateMedia(MediaInfo.Idle);
        ApplyAccent();
        ApplySettings();
    }

    private void OnDragOverPill(object sender, DragEventArgs e)
    {
        bool ok = !_dragOut && _s.ShelfEnabled && e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        if (ok && e.RoutedEvent == DragEnterEvent) FileDragEnter?.Invoke();
    }

    // ------------------------------------------------------------------ looks
    /// <summary>Switches the island's personality: visualizer shape, player backdrop, entrance motion, edge shimmer and corner shape.</summary>
    public void ApplyLook(IslandLook look)
    {
        _look = look;
        CompactViz.Shape = MediaViz.Shape = look.Viz;
        CompactViz.InvalidateVisual(); MediaViz.InvalidateVisual();
        ApplyBackdrop(ThemeService.Resolve(_s, _dynamicAccent));
        ApplyCorners();
    }

    private static Color Hue(Color c, double shift, byte alpha)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min, h = 0;
        if (d > 0) h = max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        double sat = max <= 0 ? 0 : d / max, v = max;
        h = ((h + shift) % 360 + 360) % 360;
        double cc = v * sat, x = cc * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - cc;
        (double r1, double g1, double b1) = h switch { < 60 => (cc, x, 0.0), < 120 => (x, cc, 0.0), < 180 => (0.0, cc, x), < 240 => (0.0, x, cc), < 300 => (x, 0.0, cc), _ => (cc, 0.0, x) };
        return Color.FromArgb(alpha, (byte)((r1 + m) * 255), (byte)((g1 + m) * 255), (byte)((b1 + m) * 255));
    }

    /// <summary>Builds the backdrop of the expanded player for the current look, tinted with the accent (album) colour.</summary>
    private void ApplyBackdrop(Color c)
    {
        Brush? b = null; double amb = 0.75, shade = 1;
        switch (_look.Backdrop)
        {
            case BackdropStyle.Aurora:
                b = new LinearGradientBrush(new GradientStopCollection
                {
                    new(Hue(c, 0, 0xB0), 0), new(Hue(c, 55, 0x90), 0.5), new(Hue(c, -45, 0xA0), 1)
                }, new Point(0, 0), new Point(1, 1));
                amb = 0.3; shade = 0.85; break;
            case BackdropStyle.Spotlight:
                b = new RadialGradientBrush(Hue(c, 0, 0xC0), Color.FromArgb(0, c.R, c.G, c.B))
                    { Center = new Point(0.12, 0.3), GradientOrigin = new Point(0.12, 0.3), RadiusX = 0.75, RadiusY = 1.3 };
                amb = 0.25; shade = 0.8; break;
            case BackdropStyle.Glass:
                b = new LinearGradientBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x06, 0xFF, 0xFF, 0xFF), 90);
                amb = 0.6; shade = 0.9; break;
            case BackdropStyle.Midnight:
                b = new RadialGradientBrush(Hue(c, 0, 0x80), Color.FromArgb(0, c.R, c.G, c.B))
                    { Center = new Point(0.5, 1.15), GradientOrigin = new Point(0.5, 1.15), RadiusX = 0.7, RadiusY = 0.6 };
                amb = 0; shade = 0.55; break;
        }
        _backdropBrush = b;
        Backdrop.Fill = b;
        AmbientShade.Opacity = shade;
        _ambientLevel = amb;
        if (AmbientArt.Fill != null && _s.ShowArtwork && _info.Art != null)
            AmbientArt.BeginAnimation(OpacityProperty, new DoubleAnimation(amb, TimeSpan.FromMilliseconds(500 / Speed)));
        UpdateBackdropMotion();
    }

    /// <summary>The aurora drifts slowly while the player is open (stopped otherwise: no cost while collapsed).</summary>
    private void UpdateBackdropMotion()
    {
        if (_backdropBrush is not LinearGradientBrush lg || _look.Backdrop != BackdropStyle.Aurora || lg.IsFrozen) return;
        bool run = _mode == IslandMode.Media && !_effectsReduced && IsVisible;
        if (!run) { lg.BeginAnimation(LinearGradientBrush.StartPointProperty, null); lg.BeginAnimation(LinearGradientBrush.EndPointProperty, null); return; }
        var d = TimeSpan.FromSeconds(7);
        lg.BeginAnimation(LinearGradientBrush.StartPointProperty, new PointAnimation(new Point(0, 0), new Point(0.7, 0), d)
            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        lg.BeginAnimation(LinearGradientBrush.EndPointProperty, new PointAnimation(new Point(1, 1), new Point(0.3, 1), d * 1.3)
            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
    }

    /// <summary>A light sweeps once around the edge as the island opens.</summary>
    private void PlayShimmer()
    {
        if (!_look.Shimmer || _effectsReduced) return;
        var dur = TimeSpan.FromMilliseconds(950 / Speed);
        var begin = TimeSpan.FromMilliseconds(120 / Speed);
        void Sweep(GradientStop g, double from, double to) =>
            g.BeginAnimation(GradientStop.OffsetProperty, new DoubleAnimation(from, to, dur) { BeginTime = begin, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        Sweep(ShimA, -0.4, 1.1); Sweep(ShimB, -0.25, 1.25); Sweep(ShimC, -0.1, 1.4);
        var op = new DoubleAnimationUsingKeyFrames();
        op.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        op.KeyFrames.Add(new LinearDoubleKeyFrame(0.95, KeyTime.FromTimeSpan(begin + TimeSpan.FromMilliseconds(150 / Speed))));
        op.KeyFrames.Add(new LinearDoubleKeyFrame(0.95, KeyTime.FromTimeSpan(begin + dur - TimeSpan.FromMilliseconds(200 / Speed))));
        op.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(begin + dur)));
        ShimmerBorder.BeginAnimation(OpacityProperty, op);
    }

    // ------------------------------------------------------------------ lyrics
    private string TrackKey => _info.Key.Length > 0 ? _info.Key : _info.Title + "|" + _info.Artist;

    /// <summary>Synced lyrics for a track (ignored if another track is playing by now).</summary>
    public void SetLyrics(string key, IReadOnlyList<LrcLine>? lines)
    {
        if (key != TrackKey) return;
        _lyrics = lines is { Count: > 0 } ? lines : null; _lyricsKey = key; _lyricIdx = -2;
        if (_lyrics == null) RestoreStatus();
        UpdateProgress();
    }

    private void RestoreStatus()
    {
        StatusText.FontSize = 11; StatusText.FontWeight = FontWeights.Normal;
        StatusText.Text = _info.HasSession ? (string.IsNullOrEmpty(_info.SourceName) ? _info.Status : $"{_info.Status} · {_info.SourceName}") : "Idle";
    }

    private void UpdateLyricLine(TimeSpan pos)
    {
        if (_lyrics == null || !_s.LyricsEnabled) return;
        int idx = Lyrics.IndexAt(_lyrics, pos + TimeSpan.FromMilliseconds(250));
        if (idx == _lyricIdx) return;
        _lyricIdx = idx;
        string text = idx >= 0 ? _lyrics[idx].Text : "";
        StatusText.FontSize = 12.5; StatusText.FontWeight = FontWeights.SemiBold;
        StatusText.Text = text.Length > 0 ? text : "♪";
        StatusText.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(260)));
    }

    // ------------------------------------------------------------------ window plumbing
    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.AddExStyle(_hwnd, NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);
        NativeMethods.SetClickThrough(_hwnd, _s.ClickThrough);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        RegisterHotkeys();
        Reposition();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            handled = true;
            switch (wParam.ToInt32())
            {
                case 1: Fire(_media.PlayPauseAsync); break;
                case 2: Fire(_media.NextAsync); break;
                case 3: Fire(_media.PreviousAsync); break;
                case 4: FocusHotkey?.Invoke(); break;
            }
        }
        return IntPtr.Zero;
    }

    private void RegisterHotkeys()
    {
        if (_hwnd == IntPtr.Zero) return;
        for (int i = 1; i <= 4; i++) NativeMethods.UnregisterHotKey(_hwnd, i);
        uint mods = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT;
        if (_s.MediaHotkeys)
        {
            // Ctrl+Alt+Space / Right / Left
            if (!NativeMethods.RegisterHotKey(_hwnd, 1, mods, 0x20)) Logger.Info("Hotkey Ctrl+Alt+Space unavailable");
            if (!NativeMethods.RegisterHotKey(_hwnd, 2, mods, 0x27)) Logger.Info("Hotkey Ctrl+Alt+Right unavailable");
            if (!NativeMethods.RegisterHotKey(_hwnd, 3, mods, 0x25)) Logger.Info("Hotkey Ctrl+Alt+Left unavailable");
        }
        // Ctrl+Alt+F: focus timer start / pause
        if (_s.FocusTimer && _s.FocusHotkey && !NativeMethods.RegisterHotKey(_hwnd, 4, mods, 0x46)) Logger.Info("Hotkey Ctrl+Alt+F unavailable");
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_hwnd != IntPtr.Zero) for (int i = 1; i <= 4; i++) NativeMethods.UnregisterHotKey(_hwnd, i);
        _progressTimer.Stop(); _vizTimer.Stop();
        base.OnClosed(e);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (_dpiGuard) return;
        _dpiGuard = true;
        Dispatcher.BeginInvoke(new Action(() => { Reposition(); _dpiGuard = false; }), DispatcherPriority.Background);
    }

    private System.Windows.Forms.Screen PickScreen()
    {
        var all = System.Windows.Forms.Screen.AllScreens;
        if (_s.MonitorIndex >= 0 && _s.MonitorIndex < all.Length) return all[_s.MonitorIndex];
        return System.Windows.Forms.Screen.PrimaryScreen ?? all[0];
    }

    private void Geometry(out int x, out int y, out int w, out int h, out double ms, double offX, double offY)
    {
        var scr = PickScreen();
        var b = scr.Bounds; var wa = scr.WorkingArea;
        ms = NativeMethods.MonitorScaleAt(b.Left + b.Width / 2, b.Top + 10);
        double us = _s.IslandScale;
        w = (int)Math.Round(_winW * us * ms); h = (int)Math.Round(_winH * us * ms);
        (x, y) = IslandPlacement.Place(_s.Position, b.Left, b.Top, b.Right, b.Bottom, wa.Left, wa.Top, wa.Right, wa.Bottom,
            w, h, ms, Docked, offX, offY);
    }

    /// <summary>Notch style only applies to the top-centre position.</summary>
    private bool Docked => _s.DockToTop && _s.Position == IslandPosition.TopCenter;

    /// <summary>Positions the window at its corner / edge of the chosen monitor (pixel-exact, per-monitor DPI aware).</summary>
    public void Reposition()
    {
        if (_hwnd == IntPtr.Zero) return;
        Geometry(out int x, out int y, out int w, out int h, out _, _s.OffsetX, _s.OffsetY);
        NativeMethods.SetWindowPos(_hwnd, _s.AlwaysOnTop ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_NOTOPMOST,
            x, y, w, h, NativeMethods.SWP_NOACTIVATE);
    }

    private void SaveDragOffset()
    {
        if (!NativeMethods.GetWindowRect(_hwnd, out var r)) return;
        Geometry(out int x0, out int y0, out _, out _, out double ms, 0, 0);
        _s.OffsetX = (r.Left - x0) / ms;
        _s.OffsetY = (r.Top - y0) / ms;
        _s.Commit();
    }

    private void Pill_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_s.AllowDrag || _dragging || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _downPoint.X) + Math.Abs(p.Y - _downPoint.Y) < 8) return;
        _dragging = true; _dragged = true;
        try { DragMove(); } catch { }
        _dragging = false;
        SaveDragOffset();
    }

    public void SetShown(bool shown)
    {
        if (shown) { if (!IsVisible) Show(); Reposition(); }
        else if (IsVisible) Hide();
    }

    /// <summary>Re-apply user settings (scale, topmost, hotkeys, theme, visibility of parts).</summary>
    public void ApplySettings()
    {
        RootScale.ScaleX = RootScale.ScaleY = Math.Clamp(_s.IslandScale, 0.6, 2.0);
        // the pill hugs the anchored corner, so it grows away from it (upward for bottom positions)
        bool bottom = IslandPlacement.IsBottom(_s.Position);
        int hz = IslandPlacement.Horizontal(_s.Position);
        Pill.HorizontalAlignment = hz < 0 ? HorizontalAlignment.Left : hz > 0 ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        Pill.VerticalAlignment = bottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        Pill.Margin = new Thickness(hz < 0 ? 4 : 0, bottom ? 0 : Docked ? 0 : 4, hz > 0 ? 4 : 0, bottom ? 4 : 0);
        Pill.BorderThickness = Docked ? new Thickness(1, 0, 1, 1) : new Thickness(1);
        ApplyCorners();
        CompactViz.Calm = _s.CalmLook;
        _idleOpacityKey = double.NaN;
        NativeMethods.SetClickThrough(_hwnd, _s.ClickThrough);
        RegisterHotkeys();
        ApplyAccent();
        Reposition();
        UpdateMedia(_info, force: true);
    }

    // ------------------------------------------------------------------ presenting
    public void Present(IslandRequest r)
    {
        switch (r.Kind)
        {
            case IslandKind.Volume: UpdateVolume(r); Transition(IslandMode.Volume); break;
            case IslandKind.Notification:
            case IslandKind.Device: UpdateNotice(r); Transition(IslandMode.Notice); break;
            case IslandKind.Battery:
            case IslandKind.Network:
            case IslandKind.Weather:
            case IslandKind.Clipboard:
            case IslandKind.Focus:
            case IslandKind.SystemStats:
            case IslandKind.History:
            case IslandKind.GpuStats:
            case IslandKind.Brightness:
            case IslandKind.Launcher:
            case IslandKind.Update:
            case IslandKind.MouseBattery:
            case IslandKind.HeadsetBattery:
            case IslandKind.Calendar:
            case IslandKind.Shelf:
            case IslandKind.Timer:
            case IslandKind.Football:
            case IslandKind.Thermal:
                _widgetExpanded = false; UpdateWidget(r); Transition(IslandMode.Widget); break;
            default: Transition(IslandMode.Media); break;
        }
    }

    public void PresentMedia() => Transition(IslandMode.Media);
    public void Collapse() => Transition(IslandMode.Compact);

    private Size PillSize(IslandMode m) => m switch
    {
        IslandMode.Media => new Size(420, 148),
        IslandMode.Volume => new Size(300, 76),
        IslandMode.Notice => new Size(360, 76),
        IslandMode.Widget => new Size(_widgetW, _widgetH),
        _ => CompactSize()
    };

    private Size CompactSize() { var c = IslandLayout.Compact(_info.HasSession, _chipsVisible ? _chipsW : 0); return new Size(c.Width, c.Height); }

    private void Transition(IslandMode m)
    {
        var target = PillSize(m);
        if (m == _mode && target == _lastTarget) { ReportWidget(); return; }
        bool modeChanged = m != _mode;
        _mode = m; _lastTarget = target;
        if (modeChanged) ShowPanel(m);

        double needW = target.Width + 8, needH = target.Height + 8;
        // grow first so nothing is clipped (with room for the spring overshoot when expanding)
        ApplyWindow(Math.Max(_winW, needW + 60), Math.Max(_winH, needH + 30));
        if (modeChanged && m != IslandMode.Compact && target.Width * target.Height > Pill.ActualWidth * Pill.ActualHeight + 1) PlayShimmer();
        AnimatePill(target, () =>
        {
            if (_mode == m && _lastTarget == target) ApplyWindow(needW, needH);   // then shrink to fit
        });
        UpdateIdleVisibility();
        UpdateTimers();
        ReportWidget();
    }

    private void ReportWidget()
    {
        IslandKind? k = _mode == IslandMode.Widget ? _widgetKind : null;
        if (k == _reportedWidget) return;
        _reportedWidget = k;
        ActiveWidgetChanged?.Invoke(k);
    }

    /// <summary>True while the given widget card is the visible panel.</summary>
    public bool IsShowingWidget(IslandKind kind) => _mode == IslandMode.Widget && _widgetKind == kind;

    /// <summary>Live-update the card on screen (e.g. network speed, focus countdown) without re-triggering expansion.</summary>
    public void RefreshWidget(IslandRequest r)
    {
        if (!IsShowingWidget(r.Kind)) return;
        UpdateWidget(r);
        Transition(IslandMode.Widget);
    }

    private void UpdateWidget(IslandRequest r)
    {
        _widgetReq = r; _widgetKind = r.Kind;
        bool dual = r.Speeds != null;
        _widgetW = IslandLayout.WidgetWidth(dual ? "" : r.Title, r.Subtitle, r.Action1, r.Expandable ? "Collapse" : r.Action2, dual);
        WidgetPanel.Width = _widgetW;
        WidgetTitle.Visibility = dual ? Visibility.Collapsed : Visibility.Visible;
        WidgetDual.Visibility = dual ? Visibility.Visible : Visibility.Collapsed;
        if (dual) { DualDownVal.Text = r.Speeds!.DownValue; DualDownUnit.Text = r.Speeds.DownUnit; DualUpVal.Text = r.Speeds.UpValue; DualUpUnit.Text = r.Speeds.UpUnit; }
        WidgetGlyph.FontFamily = new FontFamily(r.EmojiGlyph ? "Segoe UI Symbol" : "Segoe Fluent Icons, Segoe MDL2 Assets");
        WidgetGlyph.FontSize = r.EmojiGlyph ? 24 : 20;
        WidgetGlyph.Text = r.Glyph;
        var colored = r.IconKey.Length > 0 ? WeatherIcons.Get(r.IconKey) : null;   // coloured vector icon (weather) replaces the glyph text
        WidgetIcon.Source = colored;
        WidgetIcon.Visibility = colored != null ? Visibility.Visible : Visibility.Collapsed;
        WidgetGlyph.Visibility = colored != null ? Visibility.Collapsed : Visibility.Visible;
        // live animations: background layer for every kind, the tile picture replaces glyph / icon
        CardFxBack.Set(r.Fx, _effectsReduced);
        bool tileFx = CardFx.DrawsTile(r.Fx);
        TileFx.Set(tileFx ? r.Fx : null, _effectsReduced);
        if (tileFx) { WidgetGlyph.Visibility = Visibility.Collapsed; WidgetIcon.Visibility = Visibility.Collapsed; }
        WidgetTitle.Text = r.Title;
        WidgetTile.Cursor = r.Kind == IslandKind.Shelf && DragOutProvider?.Invoke(IslandKind.Shelf) != null ? Cursors.SizeAll : null;
        WidgetTile.ToolTip = WidgetTile.Cursor != null ? "Drag out to drop the files anywhere" : null;
        WidgetSub.Text = r.Subtitle;
        WidgetSub.Visibility = string.IsNullOrEmpty(r.Subtitle) ? Visibility.Collapsed : Visibility.Visible;

        bool hasBody = !string.IsNullOrEmpty(r.Body);
        WidgetBody.Visibility = hasBody ? Visibility.Visible : Visibility.Collapsed;
        WidgetBody.Text = r.Body;
        WidgetBody.MaxHeight = _widgetExpanded ? 150 : 34;

        bool hasBar = r.Progress >= 0;
        WidgetBarHost.Visibility = hasBar ? Visibility.Visible : Visibility.Collapsed;
        if (hasBar)
        {
            var c = r.Tint ?? _accent.Color;
            if (_barBrush.Color != c) _barBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(c, TimeSpan.FromMilliseconds(300)));
            WidgetBarFill.BeginAnimation(WidthProperty, new DoubleAnimation(Math.Clamp(r.Progress, 0, 1) * (_widgetW - 32), TimeSpan.FromMilliseconds(300 / Speed))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        WidgetBtn1.Visibility = string.IsNullOrEmpty(r.Action1) ? Visibility.Collapsed : Visibility.Visible;
        WidgetBtn1.Content = r.Action1;
        string a2 = r.Expandable ? (_widgetExpanded ? "Collapse" : "Expand") : r.Action2;
        WidgetBtn2.Visibility = string.IsNullOrEmpty(a2) ? Visibility.Collapsed : Visibility.Visible;
        WidgetBtn2.Content = a2;

        double h = 68 + (hasBar ? 14 : 0);
        if (hasBody) h += (_widgetExpanded ? Math.Min(150, 18 * Math.Max(2, WidgetCards.BodyLines(r.Body))) : 34) + 8;
        _widgetH = Math.Min(h, 250);
        WidgetPanel.Height = _widgetH;
    }

    /// <summary>Small text in the compact pill (focus countdown). null clears it.</summary>
    public void SetCompactBadge(string? text, bool dim = false)
    {
        _badge = string.IsNullOrEmpty(text) ? null : text;
        CompactBadge.Text = _badge ?? "";
        CompactBadge.Opacity = dim ? 0.55 : 1;
        CompactBadge.Foreground = _accent;
        RefreshChips();
    }

    /// <summary>Always-visible battery chip (icon + percent); null removes it. The pill width adapts; no overlap with art / visualizer.</summary>
    public void SetCompactBattery(BatteryChip? chip)
    {
        if (Equals(chip, _batChip)) return;
        _batChip = chip;
        if (chip != null)
        {
            BatteryChipIcon.Text = chip.Glyph;
            BatteryChipText.Text = chip.Text;
            if (chip.Argb != _batArgb) { _batArgb = chip.Argb; var br = ChipBrush(chip.Argb); BatteryChipIcon.Foreground = br; BatteryChipText.Foreground = br; }
        }
        RefreshChips();
    }

    /// <summary>Live download / upload chip; null removes it.</summary>
    public void SetCompactNetwork(NetChip? chip)
    {
        if (Equals(chip, _netChip)) return;
        _netChip = chip;
        if (chip != null)
        {
            bool off = chip.Offline;
            NetDnArrow.Text = off ? "\u2715" : "\u2193"; NetDnVal.Text = off ? " offline" : chip.Down;
            NetUpArrow.Text = off ? "" : "\u2191"; NetUpVal.Text = off ? "" : chip.Up;
            NetGap.Text = off ? "" : "  ";
        }
        RefreshChips();
    }

    private static SolidColorBrush ChipBrush(uint argb)
    {
        if (!ChipBrushes.TryGetValue(argb, out var b))
        {
            b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)); b.Freeze();
            ChipBrushes[argb] = b;
        }
        return b;
    }

    /// <summary>Show / hide the chips, re-measure the row and let the pill animate to the new width (only when the width really changed).</summary>
    private void RefreshChips()
    {
        bool b = _badge != null, bat = _batChip != null, net = _netChip != null, any = b || bat || net;
        CompactBadge.Visibility = b ? Visibility.Visible : Visibility.Collapsed;
        BatteryChipPanel.Visibility = bat ? Visibility.Visible : Visibility.Collapsed;
        NetChipText.Visibility = net ? Visibility.Visible : Visibility.Collapsed;
        CompactChips.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        double w = 0;
        if (any) { CompactChips.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); w = CompactChips.DesiredSize.Width; }
        bool changed = any != _chipsVisible || Math.Abs(w - _chipsW) > 0.5;
        _chipsVisible = any; _chipsW = w;
        IdleDot.Visibility = any || (_info.HasSession && _s.ShowArtwork && _info.Art != null) || (_s.CalmLook && !_info.HasSession) ? Visibility.Collapsed : Visibility.Visible;
        if (changed) { Transition(_mode); UpdateIdleVisibility(); }
    }

    /// <summary>Fully rounded pill, or (docked to the top edge) flat top with rounded bottom like a notch.</summary>
    private void ApplyCorners()
    {
        double h = Pill.ActualHeight > 0 ? Pill.ActualHeight : 32;
        double r = Math.Min(h / 2, _mode == IslandMode.Compact ? 30 : Math.Max(14, _look.ExpandedCorner));
        Pill.CornerRadius = Docked ? new CornerRadius(0, 0, r, r) : new CornerRadius(r);
        double ir = Math.Max(0, r - 1);
        ShimmerBorder.CornerRadius = Docked ? new CornerRadius(0, 0, ir, ir) : new CornerRadius(ir);
        CardFxBack.Corner = ir;
        Backdrop.RadiusX = Backdrop.RadiusY = AmbientArt.RadiusX = AmbientArt.RadiusY = AmbientShade.RadiusX = AmbientShade.RadiusY = ir;
    }

    /// <summary>The artwork downscaled to ~8 px: stretched back over the panel with linear filtering it becomes a soft colour wash.</summary>
    private static Brush? AmbientBrush(ImageSource art)
    {
        try
        {
            if (art is not BitmapSource bs || bs.PixelWidth <= 0 || bs.PixelHeight <= 0) return null;
            double k = 8.0 / Math.Max(bs.PixelWidth, bs.PixelHeight);
            var small = new TransformedBitmap(bs, new ScaleTransform(k, k)); small.Freeze();
            var br = new ImageBrush(small) { Stretch = Stretch.UniformToFill }; br.Freeze();
            return br;
        }
        catch (Exception ex) { Logger.Error("Ambient artwork failed", ex); return null; }
    }

    private void ApplyWindow(double w, double h) { _winW = w; _winH = h; Reposition(); }

    private double Speed => Math.Clamp(_s.AnimationSpeed * (_effectsReduced ? AdaptivePolicy.ReducedSpeedFactor : 1.0), 0.3, 3.0);

    private void AnimatePill(Size to, Action done)
    {
        var dur = TimeSpan.FromMilliseconds(400 / Speed);
        bool grow = to.Width * to.Height >= Pill.Width * Pill.Height;
        // expanding: a gentle spring that settles into place (like the phone's island); shrinking: a smooth glide
        IEasingFunction ease = !grow ? new CubicEase { EasingMode = EasingMode.EaseInOut }
            : _effectsReduced ? new CubicEase { EasingMode = EasingMode.EaseOut }
            : _look.Entrance switch
            {
                EntranceStyle.Rise => new QuinticEase { EasingMode = EasingMode.EaseOut },
                EntranceStyle.Bloom => new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.42 },
                EntranceStyle.Zoom => new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.18 },
                EntranceStyle.Elastic => new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 1, Springiness = 7 },
                _ => new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.28 },
            };
        if (grow && !_effectsReduced) dur = TimeSpan.FromMilliseconds((_look.Entrance == EntranceStyle.Elastic ? 620 : 460) / Speed);
        var aw = new DoubleAnimation(to.Width, dur) { EasingFunction = ease };
        var ah = new DoubleAnimation(to.Height, dur) { EasingFunction = ease };
        ah.Completed += (_, _) => done();
        Pill.BeginAnimation(WidthProperty, aw);
        Pill.BeginAnimation(HeightProperty, ah);
    }

    private void ShowPanel(IslandMode m)
    {
        foreach (var (mode, panel) in _panels)
        {
            panel.BeginAnimation(OpacityProperty, null);
            if (mode == m)
            {
                panel.Visibility = Visibility.Visible;
                panel.Opacity = 0;
                var begin = TimeSpan.FromMilliseconds(130 / Speed);
                panel.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(240 / Speed)) { BeginTime = begin });
                // the content arrives in the look's own way
                var sc = new ScaleTransform(1, 1); var tr = new TranslateTransform();
                panel.RenderTransformOrigin = new Point(0.5, 0);
                panel.RenderTransform = new TransformGroup { Children = { sc, tr } };
                if (!_effectsReduced && m != IslandMode.Compact)
                {
                    var d = TimeSpan.FromMilliseconds(380 / Speed);
                    switch (_look.Entrance)
                    {
                        case EntranceStyle.Zoom:
                            var z = new DoubleAnimation(0.88, 1, d) { BeginTime = begin, EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 } };
                            sc.BeginAnimation(ScaleTransform.ScaleXProperty, z); sc.BeginAnimation(ScaleTransform.ScaleYProperty, z); break;
                        case EntranceStyle.Bloom:
                            var bl = new DoubleAnimation(1.07, 1, d) { BeginTime = begin, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                            sc.BeginAnimation(ScaleTransform.ScaleXProperty, bl); sc.BeginAnimation(ScaleTransform.ScaleYProperty, bl); break;
                        case EntranceStyle.Rise:
                            tr.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, d) { BeginTime = begin, EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } }); break;
                        case EntranceStyle.Elastic:
                            tr.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-10, 0, d * 1.4) { BeginTime = begin, EasingFunction = new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 2, Springiness = 6 } }); break;
                    }
                }
            }
            else panel.Visibility = Visibility.Collapsed;
        }
        UpdateBackdropMotion();
    }

    // ------------------------------------------------------------------ content updates
    public void UpdateMedia(MediaInfo info, bool force = false)
    {
        _info = info;
        bool hasTitle = info.HasSession && !string.IsNullOrEmpty(info.Title);
        string src = string.IsNullOrEmpty(info.SourceName) ? "Media" : info.SourceName;
        TitleText.Text = hasTitle ? info.Title : info.HasSession ? src : "Nothing playing";
        ArtistText.Text = hasTitle ? info.Artist : info.HasSession ? "Nothing playing" : "Play something in Spotify, a browser or VLC";
        if (_lyricsKey != TrackKey) { _lyrics = null; _lyricsKey = ""; }
        if (_lyrics == null || !_s.LyricsEnabled) RestoreStatus(); else _lyricIdx = -2;
        bool art = _s.ShowArtwork && info.Art != null;
        if (force || !ReferenceEquals(_shownArt, info.Art))
        {
            _shownArt = info.Art;
            Brush? b = null;
            if (art) { var ib = new ImageBrush(info.Art) { Stretch = Stretch.UniformToFill }; ib.Freeze(); b = ib; }
            ArtBorder.Background = b ?? new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E));
            CompactArt.Background = b;
            var amb = art ? AmbientBrush(info.Art!) : null;
            if (amb != null) AmbientArt.Fill = amb;
            AmbientArt.BeginAnimation(OpacityProperty, new DoubleAnimation(amb != null ? _ambientLevel : 0, TimeSpan.FromMilliseconds(700 / Speed)));
        }
        ArtFallback.Visibility = art ? Visibility.Collapsed : Visibility.Visible;
        CompactArt.Visibility = art && info.HasSession ? Visibility.Visible : Visibility.Collapsed;
        IdleDot.Visibility = (info.HasSession && art) || _chipsVisible || (_s.CalmLook && !info.HasSession) ? Visibility.Collapsed : Visibility.Visible;
        IdleDot.Fill = new SolidColorBrush(info.HasSession ? Color.FromArgb(0xAA, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
        bool viz = _s.ShowVisualizer && info.HasSession && !_effectsReduced;
        CompactViz.Visibility = MediaViz.Visibility = viz ? Visibility.Visible : Visibility.Collapsed;

        PlayBtn.Content = info.IsPlaying ? "\uE769" : "\uE768";
        PlayBtn.IsEnabled = info.HasSession && info.CanPlayPause;
        PrevBtn.IsEnabled = info.HasSession && info.CanPrev;
        NextBtn.IsEnabled = info.HasSession && info.CanNext;
        DurationText.Text = info.Duration > TimeSpan.Zero ? Fmt(info.Duration) : "--:--";
        if (info.Accent.HasValue && info.Accent != _dynamicAccent) { _dynamicAccent = info.Accent; ApplyAccent(); }
        else if (!info.HasSession && _dynamicAccent.HasValue) { _dynamicAccent = null; ApplyAccent(); }

        UpdateProgress();
        Transition(_mode);        // compact size may change (idle <-> playing)
        UpdateIdleVisibility();
        UpdateTimers();
    }

    /// <summary>Opacity of the pill: "Hide when idle" fades it out completely when there is no media session (fully transparent pixels of a
    /// layered window are click-through, and hit-testing is disabled so hover can't trigger an empty expansion). "Calm look" instead dims
    /// the resting compact pill (idle / paused) so it doesn't pull the eye; hovering or any expansion brings it back to full strength.</summary>
    private void UpdateIdleVisibility()
    {
        bool compact = _mode == IslandMode.Compact;
        bool hide = _s.HideWhenIdle && !_info.HasSession && !_chipsVisible && compact;
        double target = 1;
        if (hide) target = 0;
        else if (_s.CalmLook && compact && !_hovering)
            target = !_info.HasSession ? (_chipsVisible ? 0.75 : 0.45) : _info.IsPlaying ? 1.0 : 0.7;
        if (Math.Abs(target - _idleOpacityKey) < 0.001) return;
        _idleOpacityKey = target;
        Pill.IsHitTestVisible = !hide;
        double from = Pill.Opacity;
        var dur = TimeSpan.FromMilliseconds((target > from ? 180 : 450) / Speed);
        Pill.BeginAnimation(OpacityProperty, new DoubleAnimation(target, dur) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
    }
    private double _idleOpacityKey = 1;

    private void UpdateProgress()
    {
        if (_mode != IslandMode.Media) return;
        var pos = _info.PositionNow;
        ElapsedText.Text = _info.HasSession ? Fmt(pos) : "0:00";
        double ratio = _info.Duration > TimeSpan.Zero ? Math.Clamp(pos.TotalSeconds / _info.Duration.TotalSeconds, 0, 1) : 0;
        ProgressFill.Width = ratio * ProgressHost.ActualWidth;
        if (_info.HasSession) UpdateLyricLine(pos);
    }

    private void UpdateVolume(IslandRequest r)
    {
        double lvl = Math.Clamp(r.Level, 0, 1);
        VolPercent.Text = r.Muted ? "Muted" : $"{Math.Round(lvl * 100)}%";
        VolIcon.Text = r.Muted ? "\uE74F" : lvl <= 0.001 ? "\uE992" : lvl < 0.34 ? "\uE993" : lvl < 0.67 ? "\uE994" : "\uE995";
        VolDevice.Text = r.Title;
        VolFill.BeginAnimation(WidthProperty,
            new DoubleAnimation(r.Muted ? 0 : lvl * VolHost.Width, TimeSpan.FromMilliseconds(160 / Speed)));
    }

    private void UpdateNotice(IslandRequest r)
    {
        NoticeTitle.Text = r.Title;
        NoticeMsg.Text = r.Subtitle;
        NoticeMsg.Visibility = string.IsNullOrEmpty(r.Subtitle) ? Visibility.Collapsed : Visibility.Visible;
        NoticeGlyph.Text = string.IsNullOrEmpty(r.Glyph) ? "\uE8BD" : r.Glyph;
    }

    private void ApplyAccent()
    {
        var c = ThemeService.Resolve(_s, _dynamicAccent);
        var dur = TimeSpan.FromMilliseconds(600 / Speed);
        _accent.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(c, dur));
        // calm look: a barely visible neutral hairline instead of a coloured outline that glows around the pill
        ApplyBackdrop(c);
        var bc = _s.CalmLook ? Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x70, c.R, c.G, c.B);
        _border.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(bc, dur));
    }

    // ------------------------------------------------------------------ timers
    private void UpdateTimers()
    {
        bool show = IsVisible;
        bool viz = show && _info.HasSession && _s.ShowVisualizer && !_effectsReduced && (_mode == IslandMode.Compact || _mode == IslandMode.Media);
        if (viz) { _vizTimer.Interval = TimeSpan.FromMilliseconds(_info.IsPlaying ? 33 : 100); _vizTimer.Start(); }
        else _vizTimer.Stop();
        if (show && _mode == IslandMode.Media && _info.HasSession) _progressTimer.Start(); else _progressTimer.Stop();
    }

    private void VizTick(object? s, EventArgs e)
    {
        var now = DateTime.UtcNow; double dt = (now - _lastViz).TotalSeconds; _lastViz = now;
        float peak = -1;
        if (_info.IsPlaying) { try { peak = (_s.PerAppVisualizer ? AppPeakProvider?.Invoke(_info.Source) : null) ?? PeakProvider?.Invoke() ?? -1f; } catch { } }
        var st = _info.IsPlaying ? VizState.Playing : _info.HasSession ? VizState.Paused : VizState.Stopped;
        (_mode == IslandMode.Media ? MediaViz : CompactViz).Step(peak, st, dt);
    }

    // ------------------------------------------------------------------ helpers
    private static void Fire(Func<System.Threading.Tasks.Task> action)
    {
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            try { await action(); } catch (Exception ex) { Logger.Error("Media command failed", ex); }
        });
    }

    private static string Fmt(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
}
