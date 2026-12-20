using System;
using System.Collections.Generic;
using System.Linq;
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

public enum IslandMode { Compact, Media, Volume, Notice, Widget, Glance, Control }

public partial class IslandWindow : Window, IIslandPresenter
{
    private readonly AppSettings _s;
    private readonly IMediaControl _media;
    private IntPtr _hwnd;
    private IslandMode _mode = IslandMode.Compact;
    private Size _lastTarget = new(0, 0);
    private MediaInfo _info = MediaInfo.Idle;
    private Color? _dynamicAccent, _wallAccent;

    /// <summary>Set by the app once a day: the next card that opens plays this occasion's moment.</summary>
    public Occasion PendingOccasion { get; set; }
    public event Action<Occasion>? OccasionPlayed;

    /// <summary>The live weather look (rain, storm, dust; Clear = none).</summary>
    public void SetSky(Sky s) => SkyLayer.State = s;

    private Color _topColor = Color.FromRgb(0x5A, 0xC8, 0xFA), _topBarColor;

    /// <summary>The thin colour line along the top of an open card (cards, notifications, the music card); none while resting.</summary>
    private void UpdateTopBar()
    {
        bool on = _s.CardTopBar && _mode is IslandMode.Widget or IslandMode.Notice or IslandMode.Media;
        CardTopBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) return;
        var c = _mode == IslandMode.Media ? _accent.Color : _topColor;
        if (CardTopBar.Fill != null && c == _topBarColor) return;            // the same colour: nothing to rebuild
        _topBarColor = c;
        var fill = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(0, c.R, c.G, c.B), 0), new(Color.FromArgb(0xE6, c.R, c.G, c.B), 0.18),
            new(Color.FromArgb(0xE6, c.R, c.G, c.B), 0.82), new(Color.FromArgb(0, c.R, c.G, c.B), 1)
        }, 0);
        fill.Freeze();
        CardTopBar.Fill = fill;
    }

    // ------------------------------------------------------------------ Spotify: up next
    private string? _upNext;
    private bool _upNextShown;

    /// <summary>The next song in the Spotify queue ("Title — Artist"), or null.</summary>
    public void SetUpNext(string? text) { _upNext = text; RefreshUpNext(); }

    /// <summary>Hovering the music card (Spotify playing): the line under the artist says what's up next; a click on it skips there.</summary>
    private void RefreshUpNext()
    {
        bool show = _hovering && _mode == IslandMode.Media && _upNext != null && _info.HasSession && _info.Source == MediaSource.Spotify;
        if (show)
        {
            StatusText.FontSize = 11.5; StatusText.FontWeight = FontWeights.SemiBold;
            StatusText.Text = "Up next · " + _upNext;
            StatusText.Cursor = Cursors.Hand; StatusText.ToolTip = "Skip to it";
            if (!_upNextShown) StatusText.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(220)));
            _upNextShown = true;
        }
        else if (_upNextShown)
        {
            _upNextShown = false;
            StatusText.Cursor = null; StatusText.ToolTip = null;
            _lyricIdx = -2;                       // the lyric line (if any) comes back on the next tick
            RestoreStatus();
        }
    }

    public void SetWallpaperAccent(Color? c) { if (c == _wallAccent) return; _wallAccent = c; ApplyAccent(); }
    private ImageSource? _shownArt;
    private readonly SolidColorBrush _accent = new(Color.FromRgb(0x5A, 0xC8, 0xFA));
    private readonly SolidColorBrush _border = new(Color.FromArgb(0x70, 0x5A, 0xC8, 0xFA));
    // Fixed window canvas (DIPs at scale 1.0), big enough for the largest card plus the spring overshoot. The window is never resized
    // during a transition: resizing a layered window shows the old frame at the new size for one frame (the "jump" between shapes).
    // Fully transparent pixels of a layered window are click-through, so the unused area never blocks the desktop.
    private const double CanvasW = 600, CanvasH = 410;        // wide enough for two islands and a bubble side by side
    private double _winW = CanvasW, _winH = CanvasH;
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
    private BatteryChip? _batChip; private NetChip? _netChip; private MoodChip? _moodChip;
    private bool _chipsVisible; private double _chipsW;
    private uint _batArgb; private static readonly System.Collections.Generic.Dictionary<uint, SolidColorBrush> ChipBrushes = new();
    private IslandKind? _reportedWidget;
    private string? _badge;
    private readonly SolidColorBrush _barBrush = new(Color.FromRgb(0x5A, 0xC8, 0xFA));
    private double _noticeH = 76;                                   // a notice that names its app is taller: the tag sits under the text
    private Color _capGlow;                                         // the glow behind the cap on a card's bar (set again only when the colour changes)
    private static readonly SolidColorBrush SparkStroke = MakeSparkStroke();
    private static readonly LinearGradientBrush SparkFillBrush = MakeSparkFill();
    private static SolidColorBrush MakeSparkStroke() { var b = new SolidColorBrush(Color.FromRgb(0x64, 0xD2, 0xFF)); b.Freeze(); return b; }
    private static LinearGradientBrush MakeSparkFill() { var b = new LinearGradientBrush(Color.FromArgb(0x59, 0x64, 0xD2, 0xFF), Color.FromArgb(0x00, 0x64, 0xD2, 0xFF), 90); b.Freeze(); return b; }
    private CompactStyle _cstyle = (CompactStyle)(-1);
    private AppTheme? _appTheme; private Color? _appColor; private Color? _chromeColor;
    private bool _privMic, _privCam;
    private readonly ScaleTransform _pillScale = new(1, 1);
    private readonly TranslateTransform _pillShift = new();
    private string? _lastTrackTitle;
    private LiveActivity? _bubble; private Action? _bubbleClick; private bool _bubbleShown; private double _bubbleBaseX;
    private readonly DispatcherTimer _styleTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private RotateTransform? _neonRot;
    private LinearGradientBrush? _auroraBrush;
    private string _imgKey = "";
    private int _swapToken;
    private bool _vizOnFrame;
    private TimeSpan _vizLastFrame;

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
    /// <summary>A web link is being dragged over the island, or was dropped on it.</summary>
    public event Action? LinkDragEnter;
    public event Action<string>? LinkDropped;
    /// <summary>A right click anywhere on the island.</summary>
    public event Action? RightClicked;
    /// <summary>Data to drag out of the widget tile (shelf card); null = nothing to drag.</summary>
    public Func<IslandKind, DataObject?>? DragOutProvider { get; set; }
    /// <summary>Raised when the widget card on screen changes (null = no widget). Modules sample on demand from this.</summary>
    public event Action<IslandKind?>? ActiveWidgetChanged;
    /// <summary>Mouse wheel over the island: -1 previous page, +1 next page.</summary>
    public event Action<int>? PageScroll;
    /// <summary>Global hotkey Ctrl+Alt+F (raised on the UI thread).</summary>
    public event Action? FocusHotkey;
    /// <summary>Global hotkey Ctrl+Alt+P: pause what's eating the connection.</summary>
    public event Action? PauseHogHotkey;
    /// <summary>Global hotkey Ctrl+Alt+N (quick reminder / note).</summary>
    public event Action? QuickInputHotkey;
    public event Action? LayoutFixHotkey;
    /// <summary>Ctrl+Alt+Q: ask your PC. Ctrl+Alt+S: sum up the article.</summary>
    public event Action? AskHotkey;
    public event Action? SummarizeHotkey;
    public event Action? MouseLockHotkey;
    public event Action? GameWheelHotkey;
    public event Action? MemoryHotkey;
    public event Action? LinkBoxHotkey;

    public Func<float>? PeakProvider { get; set; }
    /// <summary>Real frequency bands of the sound playing (bass .. treble), or null when not available.</summary>
    public Func<int, float[]?>? BandsProvider { get; set; }
    /// <summary>Raised when the visualizer starts / stops needing live bands (the analyzer listens only while it does).</summary>
    public event Action<bool>? SpectrumWanted;
    /// <summary>A notification card opened (its colour), for the RGB lights.</summary>
    public event Action<Color>? NoticeShown;
    private volatile uint _accentArgb = 0xFF5AC8FA;
    private volatile float _bass = -1;
    private long _bassTick;
    /// <summary>The island's accent (the album colour while music plays), readable from any thread.</summary>
    public uint AccentArgb => _accentArgb;
    /// <summary>The music's bass 0..1 as the island last measured it, or -1 when it isn't measuring (any thread).</summary>
    public float Bass => Environment.TickCount64 - System.Threading.Interlocked.Read(ref _bassTick) < 400 ? _bass : -1;
    private double _beat;
    /// <summary>Per-app audio level for a media source (see AppSettings.PerAppVisualizer); null result = use PeakProvider.</summary>
    public Func<MediaSource, float>? AppPeakProvider { get; set; }
    private bool _effectsReduced;
    /// <summary>Adaptive effects: true on low battery - hides the visualizer and shortens animations.</summary>
    public bool EffectsReduced
    {
        get => _effectsReduced;
        set
        {
            if (_effectsReduced == value) return; _effectsReduced = value;
            UpdateTwinkle();
            foreach (var rt in new[] { CompactBadge, BatteryChipText, NetDnVal, NetUpVal, BubbleText, DualDownVal, DualUpVal }) rt.Animate = !value;
            ClockTab.Motion = !value;
            SkyLayer.Allowed = !value;
            UpdateMedia(_info); UpdateTimers();
        }
    }
    /// <summary>Effects are reduced only because the PC hasn't been touched: a goal still plays in full (you may be watching it).</summary>
    public bool ReducedOnlyForIdle { get; set; }
    private bool Calm(IslandRequest r) => _effectsReduced && !(ReducedOnlyForIdle && r.Match is { Kind: MatchViewKind.Goal });
    /// <summary>A goal replay starts in this many seconds (its sound goes with it).</summary>
    public event Action<GoalMove, double>? GoalDrawingStarts;
    /// <summary>The card on show, or null.</summary>
    public IslandRequest? ShowingCard => _mode == IslandMode.Widget ? _widgetReq : null;
    /// <summary>Adaptive night dim (1 = none): the island gets darker by this much - a black veil inside it, so it never turns
    /// see-through. No per-frame cost.</summary>
    public double AdaptiveDim
    {
        get => _nightDim;
        set { double v = Math.Clamp(value, 0.3, 1.0); if (Math.Abs(_nightDim - v) < 0.001) return; _nightDim = v; UpdateIdleVisibility(); }
    }
    private double _nightDim = 1;
    public SmartExpansionManager? Manager { get; set; }

    public IslandWindow(AppSettings settings, IMediaControl media)
    {
        _s = settings; _media = media;
        InitializeComponent();
        _panels = new()
        {
            [IslandMode.Compact] = CompactPanel, [IslandMode.Media] = MediaPanel,
            [IslandMode.Volume] = VolumePanel, [IslandMode.Notice] = NoticePanel, [IslandMode.Widget] = WidgetPanel, [IslandMode.Glance] = GlancePanel, [IslandMode.Control] = ControlView
        };

        Pill.BorderBrush = _border;
        InitSplit();
        ProgressFill.Background = _accent; VolFill.Background = _accent;
        StatusText.Foreground = _accent; CompactViz.Fill = _accent; MediaViz.Fill = _accent;
        Pill.SizeChanged += (_, _) => ApplyCorners();

        SourceInitialized += OnSourceInitialized;
        IsVisibleChanged += (_, _) => { UpdateTimers(); RunLoops(); };
        _progressTimer.Tick += (_, _) => UpdateProgress();
        _vizTimer.Tick += VizTick;

        MoodCap.MouseLeftButtonDown += (_, e) => e.Handled = true;
        MoodCap.MouseLeftButtonUp += (_, e) => { e.Handled = true; MoodRequested?.Invoke(); };
        Pill.MouseEnter += (_, _) => { _hovering = true; HoverLift(true); UpdateIdleVisibility(); Manager?.HoverEnter(); _eyesTimer.Stop(); _eyesTimer.Start(); RefreshUpNext(); };
        Pill.MouseLeave += (_, _) => { _hovering = false; HoverLift(false); UpdateIdleVisibility(); Manager?.HoverLeave(); _eyesTimer.Stop(); ShowEyes(false); ParallaxReset(); RefreshUpNext(); };
        StatusText.MouseLeftButtonUp += (_, e) => { if (!_upNextShown) return; e.Handled = true; _trackDir = 1; Fire(_media.NextAsync); };
        Pill.MouseLeftButtonDown += (_, e) =>
        {
            _downPoint = e.GetPosition(this); _dragged = false; Press(true);
            if (_s.SecretAnimations && _secrets.Click(DateTime.UtcNow) == SecretMove.Jelly) PlayJelly();
        };
        Pill.MouseLeave += (_, _) => Press(false);
        Pill.MouseMove += Pill_MouseMove;
        Pill.MouseWheel += (_, e) =>
        {
            e.Handled = true;
            if (_s.SecretAnimations && _secrets.Wheel(DateTime.UtcNow) == SecretMove.Rainbow) { PlayRainbow(); return; }
            PageScroll?.Invoke(e.Delta > 0 ? -1 : 1);
            Nudge(e.Delta > 0 ? -1 : 1);
        };
        Pill.MouseMove += (_, e) => { if (Eyes.Visibility == Visibility.Visible) LookAt(e.GetPosition(Eyes)); Parallax(e.GetPosition(Pill)); };
        _eyesTimer.Tick += (_, _) => { _eyesTimer.Stop(); if (_hovering && _mode == IslandMode.Compact && !_info.HasSession && _s.SecretAnimations) ShowEyes(true); };
        _blinkTimer.Tick += (_, _) => Blink();
        WidgetBtn1.Click += (_, _) => Action1Click();
        WidgetBtn2.Click += (_, _) => Action2Click();
        MatchBtn1.Click += (_, _) => Action1Click();
        MatchBtn2.Click += (_, _) => Action2Click();
        _styleTimer.Tick += (_, _) => { ApplyCompactStyle(); ApplyAmbience(); CheckMidnight(); };
        StartGalaxyClock();
        StartAmbient();
        IsVisibleChanged += (_, _) => UpdateTwinkle();
        Pill.SizeChanged += (_, _) => { UpdateSplit(); PlaceBubble(); SyncDepth(); };
        _wayTimer.Tick += (_, _) => CheckMakeWay();
        SkinRing.MouseLeftButtonDown += (_, e) => e.Handled = true;
        SkinRing.MouseLeftButtonUp += (_, e) => { e.Handled = true; Fire(_media.PlayPauseAsync); };
        CoverPlate.SizeChanged += (_, _) => ClipCover();
        CoverPlay.MouseLeftButtonDown += (_, e) => e.Handled = true;
        CoverPlay.MouseLeftButtonUp += (_, e) => { e.Handled = true; Fire(_media.PlayPauseAsync); };
        _wayTimer.Start();
        Bubble.SizeChanged += (_, _) => PlaceBubble();
        Bubble.MouseLeftButtonUp += (_, e) => { e.Handled = true; try { _bubbleClick?.Invoke(); } catch (Exception ex) { Logger.Error("Bubble action failed", ex); } };
        WidgetBarFill.Background = _barBrush;
        WidgetBarCap.Fill = _barBrush;
        NetSparkLine.Stroke = SparkStroke; NetSparkFill.Fill = SparkFillBrush;
        StatusText.TextTrimming = TextTrimming.CharacterEllipsis;

        // file shelf: drop files on the island, drag them out of the card's tile
        Pill.DragEnter += OnDragOverPill;
        Pill.DragOver += OnDragOverPill;
        Pill.Drop += (_, e) =>
        {
            e.Handled = true;
            if (_dragOut) return;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) { if (_s.ShelfEnabled) FilesDropped?.Invoke(f); }
            else if (_s.LinkCheck && DraggedLink(e.Data) is { } link) LinkDropped?.Invoke(link);
        };
        Pill.MouseRightButtonUp += (_, e) => { e.Handled = true; RightClicked?.Invoke(); };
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
        Pill.MouseLeftButtonUp += (_, _) => { Press(false); if (_pulling) { EndPull(); _dragged = false; return; } if (!_dragged) Manager?.ClickToggle(); _dragged = false; };
        ControlView.Action += (id, v) => ControlAction?.Invoke(id, v);

        PrevBtn.Click += (_, _) => { _trackDir = -1; Fire(_media.PreviousAsync); };
        NextBtn.Click += (_, _) => { _trackDir = 1; Fire(_media.NextAsync); };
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
        _styleTimer.Start();
    }

    private void Action1Click() { Manager?.NoteAction(1); try { _widgetReq?.OnAction1?.Invoke(); } catch (Exception ex) { Logger.Error("Widget action failed", ex); } }

    private void Action2Click()
    {
        if (_widgetReq == null) return;
        Manager?.NoteAction(2);
        if (_widgetReq.Expandable) { _widgetExpanded = !_widgetExpanded; UpdateWidget(_widgetReq); Transition(IslandMode.Widget); }
        else try { _widgetReq.OnAction2?.Invoke(); } catch (Exception ex) { Logger.Error("Widget action failed", ex); }
    }

    // ------------------------------------------------------------------ compact styles
    /// <summary>The resting pill changes its style every 20 minutes (or stays on the one chosen in Settings): classic, frosted glass,
    /// a slowly turning neon ring, separate capsules per chip, an aurora tint, or minimal. Changes cross-fade, never pop.</summary>
    public void ApplyCompactStyle()
    {
        bool app = _s.AppAwareLook && _s.CompactStyleMode < 0 && _appTheme != null;
        var st = app ? _appTheme!.Style
            : _s.SmartAwareness && _s.CompactStyleMode < 0 && _modeStyle is { } ms ? ms
            : CompactStyles.Current(_s.CompactStyleMode, DateTime.Now);
        Color? col = _s.AppAwareLook ? _appColor : null;
        if (st == _cstyle && col == _chromeColor) return;
        bool first = (int)_cstyle < 0, styleChanged = st != _cstyle;
        _cstyle = st; _chromeColor = col;
        uint cap = st == CompactStyle.Capsules ? 0x17FFFFFFu : 0u;
        var capBrush = new SolidColorBrush(Color.FromArgb((byte)(cap >> 24), 0xFF, 0xFF, 0xFF)); capBrush.Freeze();
        foreach (var b in new[] { BadgeCap, BatCap, NetCap }) { b.Background = capBrush; b.Padding = st == CompactStyle.Capsules ? new Thickness(6, 1, 6, 1) : new Thickness(4, 0, 4, 0); }
        if (_mode == IslandMode.Compact)
        {
            if (!first && styleChanged && !_effectsReduced)
            {
                // a soft dip while the new style takes over
                var dip = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(520) };
                dip.KeyFrames.Add(new EasingDoubleKeyFrame(0.35, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)), new SineEase()));
                dip.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(520)), new SineEase()));
                CompactPanel.BeginAnimation(OpacityProperty, dip);
            }
            ApplyPillChrome(true);
        }
        RefreshChips();
    }

    /// <summary>Background and edge of the pill: the compact style while resting, plain black (cards are designed on black) when expanded;
    /// black marble with its gold rim for both when that finish is on.</summary>
    private void ApplyPillChrome(bool compact)
    {
        StopChromeMotion();
        bool marble = _s.MarbleFinish;
        // the calm island is matte: no sheen or edge light (the sheen also showed square past the rounded corners)
        Sheen.Opacity = EdgeLight.Opacity = compact && WarmOn ? 0 : 1;
        if (compact && WarmOn)
        {
            // the calm resting island: warm stone, a thin gold edge, no polish and no night stars
            Pill.Background = MarbleFinish.WarmBody;
            Pill.BorderBrush = MarbleFinish.WarmRim;
            Pill.BorderThickness = Docked ? new Thickness(1, 0, 1, 1) : new Thickness(1);
            GlassLayer.Visibility = Visibility.Collapsed;
            DressMatchIsland();
            return;
        }
        if (compact && _skinSpec is { } sk)
        {
            // island skin: its own glassy gradient and edge (on marble: the stone and the gold rim, the skin keeps its wave and ring)
            Pill.Background = marble ? Stone : new LinearGradientBrush(Argb(sk.BgTop), Argb(sk.BgBottom), 90);
            Pill.BorderBrush = marble ? MarbleFinish.Rim : sk.Wave == WaveKind.Line ? new SolidColorBrush(Argb(sk.Edge))
                : new LinearGradientBrush(Argb(sk.Edge), Color.FromArgb((byte)((sk.Edge >> 24) / 3), (byte)(sk.Edge >> 16), (byte)(sk.Edge >> 8), (byte)sk.Edge), 90);
            double ew = marble ? 1.2 : sk.EdgeWidth;
            Pill.BorderThickness = Docked ? new Thickness(ew, 0, ew, ew) : new Thickness(ew);
            ApplyGlassLayer();
            DressMatchIsland();
            return;
        }
        var c = _chromeColor ?? _accent.Color;
        Brush bg = compact ? Brushes.Black : CardSurface; Brush edge = _border; double th = 1;
        if (compact && !marble)
            switch (_cstyle)
            {
                case CompactStyle.Classic when _chromeColor is { } ac:
                    edge = Frozen(new SolidColorBrush(Color.FromArgb(0x66, ac.R, ac.G, ac.B)));
                    break;
                case CompactStyle.Glass:
                    bg = Frozen(new LinearGradientBrush(Color.FromArgb(0xF5, 0x26, 0x26, 0x2C), Color.FromArgb(0xF5, 0x08, 0x08, 0x0A), 90));
                    edge = Frozen(new LinearGradientBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF), 90));
                    break;
                case CompactStyle.Neon:
                {
                    var g = new LinearGradientBrush(new GradientStopCollection
                    {
                        new(Hue(c, 0, 0xE0), 0), new(Hue(c, 110, 0xC0), 0.3), new(Color.FromArgb(0x10, c.R, c.G, c.B), 0.5),
                        new(Hue(c, -110, 0xC0), 0.75), new(Hue(c, 0, 0xE0), 1)
                    }, new Point(0, 0), new Point(1, 1));
                    _neonRot = new RotateTransform(0, 0.5, 0.5);
                    g.RelativeTransform = _neonRot;
                    edge = g; th = 1.4;
                    if (!_effectsReduced)
                        Loop("neon", _neonRot, RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(8)) { RepeatBehavior = RepeatBehavior.Forever }, 30);
                    break;
                }
                case CompactStyle.Aurora:
                {
                    Color Mix(Color a, double k) => Color.FromRgb((byte)(a.R * k), (byte)(a.G * k), (byte)(a.B * k));
                    _auroraBrush = new LinearGradientBrush(new GradientStopCollection
                    {
                        new(Mix(Hue(c, 0, 0xFF), 0.42), 0), new(Colors.Black, 0.55), new(Mix(Hue(c, 70, 0xFF), 0.34), 1)
                    }, new Point(0, 0), new Point(1, 1));
                    bg = _auroraBrush;
                    edge = Frozen(new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)));
                    if (!_effectsReduced)
                    {
                        Loop("aurora-a", _auroraBrush, LinearGradientBrush.StartPointProperty, new PointAnimation(new Point(0, 0), new Point(1, 0), TimeSpan.FromSeconds(9))
                            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } }, 20);
                        Loop("aurora-b", _auroraBrush, LinearGradientBrush.EndPointProperty, new PointAnimation(new Point(1, 1), new Point(0, 1), TimeSpan.FromSeconds(11))
                            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } }, 20);
                    }
                    break;
                }
                case CompactStyle.Minimal:
                    edge = Brushes.Transparent; break;
            }
        if (marble) { bg = Stone; edge = MarbleFinish.Rim; th = 1.2; }
        else if (_s.LiquidGlass)
        {
            // liquid glass: a see-through body (the desktop shows through a little), an edge that catches the light at the top-left and
            // glints again at the bottom-right; neon keeps its moving edge and aurora its moving body
            if (!(compact && _cstyle == CompactStyle.Aurora)) bg = compact ? GlassCompact : GlassCard;
            if (!(compact && _cstyle == CompactStyle.Neon)) { edge = GlassRim; th = Math.Max(th, 1.2); }
        }
        Pill.Background = bg;
        Pill.BorderBrush = edge;
        Pill.BorderThickness = Docked ? new Thickness(th, 0, th, th) : new Thickness(th);
        ApplyGlassLayer();
        if (compact) DressMatchIsland();
    }

    // nearly solid: the glass shows in its light and edges, not by letting the desktop through
    private static readonly Brush GlassCompact = Frozen(new LinearGradientBrush(Color.FromArgb(0xF4, 0x22, 0x24, 0x2C), Color.FromArgb(0xF8, 0x08, 0x09, 0x0D), 90));
    private static readonly Brush GlassCard = Frozen(new LinearGradientBrush(new GradientStopCollection
        { new(Color.FromArgb(0xF5, 0x20, 0x22, 0x2A), 0), new(Color.FromArgb(0xF8, 0x0E, 0x0F, 0x14), 0.45), new(Color.FromArgb(0xFA, 0x04, 0x04, 0x06), 1) }, new Point(0, 0), new Point(0, 1)));
    private static readonly Brush GlassRim = Frozen(new LinearGradientBrush(new GradientStopCollection
    {
        new(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF), 0), new(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF), 0.16), new(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF), 0.5),
        new(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF), 0.84), new(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF), 1)
    }, new Point(0, 0), new Point(1, 1)));
    private static readonly Brush GlassInnerRim = Frozen(new LinearGradientBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x06, 0xFF, 0xFF, 0xFF), 90));

    /// <summary>The glass's inner rim and the light from above, tinted faintly with the island's colour (skins bring their own finish).</summary>
    private bool WarmOn => _s.WarmLook && _s.MarbleFinish;
    private static readonly SolidColorBrush WarmGold = Frozen(new SolidColorBrush(Color.FromRgb(0xD6, 0xAE, 0x72)));
    // not a solid brush on purpose: the rolling numbers take it as it is instead of brightening it
    private static readonly Brush WarmFigures = Frozen(new LinearGradientBrush(Color.FromRgb(0xE2, 0xC0, 0x86), Color.FromRgb(0xCB, 0xA2, 0x68), 90));
    private static readonly System.Windows.Media.Geometry PauseBars = Frozen(new GeometryGroup { Children = { new RectangleGeometry(new Rect(8, 7, 2.8, 10), 1.4, 1.4), new RectangleGeometry(new Rect(13.2, 7, 2.8, 10), 1.4, 1.4) } });
    private static readonly System.Windows.Media.Geometry PlayMark = Frozen(System.Windows.Media.Geometry.Parse("M9,7 L17,12 L9,17 Z"));

    /// <summary>The calm warm look's colours on the bug, its clock, the wave and the numbers.</summary>
    private void ApplyWarm()
    {
        bool warm = WarmOn;
        PillBug.WarmStyle = MatchBug.WarmStyle = ClockTab.WarmStyle = warm;
        SkinWaveView.ProgressWave = warm;
        if (!warm) return;
        foreach (var t in new[] { NetDnVal, NetUpVal, BatteryChipText }) t.Foreground = WarmFigures;
        NetDnArrow.Foreground = NetUpArrow.Foreground = WarmGold;
        Shadow.Background = new RadialGradientBrush(new GradientStopCollection { new(Color.FromArgb(0x66, 0, 0, 0), 0.55), new(Color.FromArgb(0, 0, 0, 0), 1) });
    }

    private void ApplyGlassLayer()
    {
        bool marble = _s.MarbleFinish;
        bool on = marble || _s.LiquidGlass && !(_mode == IslandMode.Compact && _skinSpec != null);
        GlassLayer.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) return;
        // polished stone: a soft light from above and a faint gold inner edge
        if (marble) { GlassLayer.Background = MarbleFinish.Polish; GlassLayer.BorderBrush = MarbleFinish.InnerRim; return; }
        var c = _chromeColor ?? _accent.Color;
        var light = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(0x2C, 0xFF, 0xFF, 0xFF), 0), new(Color.FromArgb(0x0C, c.R, c.G, c.B), 0.32), new(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.55),
            new(Color.FromArgb(0x10, c.R, c.G, c.B), 1)
        }, new Point(0, 0), new Point(0.35, 1));
        light.Freeze();
        GlassLayer.Background = light;
        GlassLayer.BorderBrush = GlassInnerRim;
    }

    /// <summary>The app in front changed (app-aware look): the pill takes its colour and style, and a light in that colour sweeps once
    /// around the edge so the change feels intentional rather than a glitch.</summary>
    public void SetAppTheme(AppTheme theme, uint argb)
    {
        if (!_s.AppAwareLook) return;
        _appTheme = theme;
        _appColor = argb == 0 ? null : Color.FromRgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        var before = _chromeColor;
        ApplyCompactStyle();
        if (_mode == IslandMode.Compact && _chromeColor != before && _chromeColor is { } c && !_effectsReduced && IsVisible) PlayShimmer(c);
    }

    private void StopChromeMotion()
    {
        if (_neonRot != null) { Loop("neon", _neonRot, RotateTransform.AngleProperty, null); _neonRot = null; }
        if (_auroraBrush != null) { Loop("aurora-a", _auroraBrush, LinearGradientBrush.StartPointProperty, null); Loop("aurora-b", _auroraBrush, LinearGradientBrush.EndPointProperty, null); _auroraBrush = null; }
    }

    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    /// <summary>Open cards sit on dark glass lit from above instead of flat black: the top a touch lighter, the bottom true black.</summary>
    private static readonly Brush CardSurface = Frozen(new LinearGradientBrush(new GradientStopCollection
    {
        new(Color.FromRgb(0x1A, 0x1B, 0x21), 0), new(Color.FromRgb(0x0C, 0x0C, 0x10), 0.42), new(Color.FromRgb(0x03, 0x03, 0x04), 1)
    }, new Point(0, 0), new Point(0, 1)));

    private void OnDragOverPill(object sender, DragEventArgs e)
    {
        bool files = !_dragOut && _s.ShelfEnabled && e.Data.GetDataPresent(DataFormats.FileDrop);
        bool link = !_dragOut && !files && _s.LinkCheck && !e.Data.GetDataPresent(DataFormats.FileDrop) && DraggedLink(e.Data) != null;
        // browsers offer a dragged link as "link" only: answer with something they allow, or the cursor says no
        e.Effects = !files && !link ? DragDropEffects.None
            : (e.AllowedEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : e.AllowedEffects;
        e.Handled = true;
        if (e.RoutedEvent != DragEnterEvent) return;
        if (files) FileDragEnter?.Invoke();
        else if (link) LinkDragEnter?.Invoke();
    }

    private static string? DraggedLink(IDataObject data)
    {
        try { return data.GetData(DataFormats.UnicodeText) is string { Length: < 2000 } text ? LinkCheck.FirstLink(text) : null; }
        catch (Exception ex) { Logger.Info("Dragged text: " + ex.GetType().Name); return null; }
    }

    // ------------------------------------------------------------------ looks
    /// <summary>Switches the island's personality: visualizer shape, player backdrop, entrance motion, edge shimmer and corner shape.</summary>
    public void ApplyLook(IslandLook look)
    {
        _look = look;
        CompactViz.Shape = MediaViz.Shape = look.Viz;
        CompactViz.InvalidateVisual(); MediaViz.InvalidateVisual();
        ApplyBackdrop(ThemeService.Resolve(_s, _dynamicAccent, _wallAccent));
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
        if (!run) { Loop("backdrop-a", lg, LinearGradientBrush.StartPointProperty, null); Loop("backdrop-b", lg, LinearGradientBrush.EndPointProperty, null); return; }
        var d = TimeSpan.FromSeconds(7);
        Loop("backdrop-a", lg, LinearGradientBrush.StartPointProperty, new PointAnimation(new Point(0, 0), new Point(0.7, 0), d)
            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } }, 24);
        Loop("backdrop-b", lg, LinearGradientBrush.EndPointProperty, new PointAnimation(new Point(1, 1), new Point(0.3, 1), d * 1.3)
            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } }, 24);
    }

    /// <summary>A light sweeps once around the edge as the island opens.</summary>
    private void PlayShimmer(Color? tint = null)
    {
        if (_effectsReduced || (tint == null && !_look.Shimmer)) return;
        ShimB.Color = tint is { } t ? Color.FromArgb(0xE6, t.R, t.G, t.B) : Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF);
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
        if (_lyrics == null || !_s.LyricsEnabled || _upNextShown) return;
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
        SetUpPeek();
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
                case 2: _trackDir = 1; Fire(_media.NextAsync); break;
                case 3: _trackDir = -1; Fire(_media.PreviousAsync); break;
                case 4: FocusHotkey?.Invoke(); break;
                case 5: QuickInputHotkey?.Invoke(); break;
                case 6: PauseHogHotkey?.Invoke(); break;
                case 7: LayoutFixHotkey?.Invoke(); break;
                case 8: AskHotkey?.Invoke(); break;
                case 9: SummarizeHotkey?.Invoke(); break;
                case 10: MouseLockHotkey?.Invoke(); break;
                case 11: GameWheelHotkey?.Invoke(); break;
                case 12: MemoryHotkey?.Invoke(); break;
                case 13: LinkBoxHotkey?.Invoke(); break;
            }
        }
        return IntPtr.Zero;
    }

    private void RegisterHotkeys()
    {
        if (_hwnd == IntPtr.Zero) return;
        for (int i = 1; i <= 13; i++) NativeMethods.UnregisterHotKey(_hwnd, i);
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
        // Ctrl+Alt+N: quick reminder / note
        if (_s.QuickInput && !NativeMethods.RegisterHotKey(_hwnd, 5, mods, 0x4E)) Logger.Info("Hotkey Ctrl+Alt+N unavailable");
        // Ctrl+Alt+P: pause what's eating the connection (works from inside a game)
        if (_s.GameCenter && _s.NetHogAlerts && !NativeMethods.RegisterHotKey(_hwnd, 6, mods, 0x50)) Logger.Info("Hotkey Ctrl+Alt+P unavailable");
        // Ctrl+Alt+K: fix the selected text typed on the wrong keyboard layout (English <-> Arabic)
        if (_s.LayoutFixHotkey && !NativeMethods.RegisterHotKey(_hwnd, 7, mods, 0x4B)) Logger.Info("Hotkey Ctrl+Alt+K unavailable");
        if (_s.AskHotkey && !NativeMethods.RegisterHotKey(_hwnd, 8, mods, 0x51)) Logger.Info("Hotkey Ctrl+Alt+Q unavailable");
        if (_s.SummarizeHotkey && !NativeMethods.RegisterHotKey(_hwnd, 9, mods, 0x53)) Logger.Info("Hotkey Ctrl+Alt+S unavailable");
        if (_s.MouseLock && !NativeMethods.RegisterHotKey(_hwnd, 10, mods, 0x4C)) Logger.Info("Hotkey Ctrl+Alt+L unavailable");
        if (_s.GameWheelHotkey && !NativeMethods.RegisterHotKey(_hwnd, 11, mods, 0x47)) Logger.Info("Hotkey Ctrl+Alt+G unavailable");
        if (_s.DeviceMemory && !NativeMethods.RegisterHotKey(_hwnd, 12, mods, 0x4D)) Logger.Info("Hotkey Ctrl+Alt+M unavailable");
        if (_s.LinkCheck && !NativeMethods.RegisterHotKey(_hwnd, 13, mods, 0x55)) Logger.Info("Hotkey Ctrl+Alt+U unavailable");
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_hwnd != IntPtr.Zero) for (int i = 1; i <= 13; i++) NativeMethods.UnregisterHotKey(_hwnd, i);
        _progressTimer.Stop(); _vizTimer.Stop(); _styleTimer.Stop();
        if (_vizOnFrame) { _vizOnFrame = false; CompositionTarget.Rendering -= VizFrame; }
        StopSpring(); _wayTimer.Stop();
        StopChromeMotion();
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
        if (_s.EdgeDock) (x, y) = IslandPlacement.PlaceDock(wa.Left, wa.Top, wa.Right, wa.Bottom, w, h, _winH / 2 * us * ms, IslandPlacement.DockFrac, offY * ms);
        else if (CornerOn) (x, y) = IslandPlacement.PlaceCorner(_s.Position, wa.Left, wa.Top, wa.Right, wa.Bottom, w, h);
        else (x, y) = IslandPlacement.Place(_s.Position, b.Left, b.Top, b.Right, b.Bottom, wa.Left, wa.Top, wa.Right, wa.Bottom,
            w, h, ms, Docked, offX, offY);
    }

    /// <summary>Notch style only applies to the top-centre position.</summary>
    private bool Docked => !_s.EdgeDock && _s.DockToTop && _s.Position == IslandPosition.TopCenter;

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
        _s.OffsetX = _s.EdgeDock ? 0 : (r.Left - x0) / ms;          // the dock stays on the edge: only its height is dragged
        _s.OffsetY = (r.Top - y0) / ms;
        _s.Commit();
    }

    private void Pill_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(this);
        // pulling the resting island toward the screen opens the control center (the island stretches like rubber while you pull)
        if (_pulling) { UpdatePull(p); return; }
        bool bottom = IslandPlacement.IsBottom(_s.EffectivePosition);
        if (_s.ControlCenter && _mode is IslandMode.Compact or IslandMode.Glance && !_dragging
            && ControlCenter.IsPull(p.X - _downPoint.X, p.Y - _downPoint.Y, bottom)) { StartPull(); UpdatePull(p); return; }
        if (!_s.AllowDrag || _dragging) return;
        if (Math.Abs(p.X - _downPoint.X) + Math.Abs(p.Y - _downPoint.Y) < 8) return;
        _dragging = true; _dragged = true;
        DragFeel(true);
        try { DragMove(); } catch { }
        _dragging = false;
        DragFeel(false);
        SaveDragOffset();
    }

    public void SetShown(bool shown)
    {
        if (shown) { if (!IsVisible) Show(); Reposition(); UpdateSplit(); }
        else if (IsVisible) Hide();
    }

    /// <summary>Re-apply user settings (scale, topmost, hotkeys, theme, visibility of parts).</summary>
    private string _appliedLook = "", _appliedHotkeys = "", _appliedPlace = "", _appliedMedia = "";

    /// <summary>What the island looks like / where it sits / which hotkeys it holds, as text: a save that didn't change any of
    /// these (update check, profile memory, ...) re-applies nothing, so the island never jolts for a background save.</summary>
    private string LookKey() => string.Join("|", _s.GalaxyNights, _s.MarbleFinish, _s.VeinDance, _s.IslandScale, _s.Position, _s.EdgeDock, _s.CornerL, _s.DockToTop, _s.Ambience, _s.CompactStyleMode, _s.AppAwareLook, _s.CalmLook,
        _s.DepthEffects, _s.IslandSkinMode, _s.SettingsTheme, _s.ThemeName, _s.CustomAccentHex, _s.DynamicThemes, _s.ClickThrough, _s.SmartGlowEnabled,
        _s.AnimationSpeed, _s.LiveBubble, _s.HideWhenIdle, _s.SmartAwareness, _s.CardSize, _s.LiquidGlass, _s.CardTopBar, _s.MarbleFinish, _s.HighlightText, _s.GoldNumbers, _s.VeinGlow, _s.TvScore, _s.CoverLook, _s.WarmLook);

    public void ApplySettings()
    {
        string look = LookKey();
        string keys = string.Join("|", _s.MediaHotkeys, _s.FocusTimer, _s.FocusHotkey, _s.QuickInput, _s.GameCenter, _s.NetHogAlerts, _s.LayoutFixHotkey, _s.AskHotkey, _s.SummarizeHotkey, _s.MouseLock, _s.GameWheelHotkey, _s.DeviceMemory, _s.LinkCheck);
        string place = string.Join("|", _s.MonitorIndex, _s.OffsetX, _s.OffsetY, _s.AlwaysOnTop, _s.IslandScale, _s.Position, _s.EdgeDock, _s.CornerL, _s.DockToTop);
        string media = string.Join("|", _s.ShowArtwork, _s.ShowVisualizer, _s.LyricsEnabled, _s.SpectrumVisualizer, _s.CalmLook, _s.IslandSkinMode, _s.SettingsTheme, _s.CoverLook, _s.WarmLook);
        if (keys != _appliedHotkeys) { _appliedHotkeys = keys; RegisterHotkeys(); }
        if ((GamesRow.Visibility == Visibility.Visible) != GamesStripOn) BuildGamesRow();
        SetUpPeek();
        if (place != _appliedPlace) { _appliedPlace = place; Reposition(); }
        if (look == _appliedLook && media == _appliedMedia) return;
        bool mediaChanged = media != _appliedMedia;
        _appliedLook = look; _appliedMedia = media;
        RootScale.ScaleX = RootScale.ScaleY = Math.Clamp(_s.IslandScale, 0.6, 2.0);
        ApplyCardScale();
        // the pill hugs the anchored corner, so it grows away from it (upward for bottom positions)
        bool bottom = IslandPlacement.IsBottom(_s.EffectivePosition);
        int hz = IslandPlacement.Horizontal(_s.EffectivePosition);
        bool dock = _s.EdgeDock;
        Pill.HorizontalAlignment = hz < 0 ? HorizontalAlignment.Left : hz > 0 ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        // the dock's island grows from its middle (up and down), the others from the edge they hug
        Pill.VerticalAlignment = dock ? VerticalAlignment.Center : bottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        Pill.Margin = dock ? new Thickness(0, 0, 10, 0)
            : CornerOn ? new Thickness(hz < 0 ? 12 : 0, bottom ? 0 : 12, hz > 0 ? 12 : 0, bottom ? 12 : 0)         // the card floats a little off the corner the light hugs
            : new Thickness(hz < 0 ? 4 : 0, bottom ? 0 : Docked ? 0 : 4, hz > 0 ? 4 : 0, bottom ? 4 : 0);
        foreach (var fe in new FrameworkElement[] { Ripple, Bubble, MatchIsland })
        {
            fe.HorizontalAlignment = Pill.HorizontalAlignment; fe.VerticalAlignment = Pill.VerticalAlignment; fe.Margin = Pill.Margin;
        }
        Pill.RenderTransformOrigin = new Point(hz < 0 ? 0 : hz > 0 ? 1 : 0.5, dock ? 0.5 : bottom ? 1 : 0);
        ApplyDock();
        ApplyAmbience();
        _cstyle = (CompactStyle)(-1);
        ApplyCompactStyle();
        ApplyPillChrome(_mode == IslandMode.Compact);
        ApplyCorners();
        CompactViz.Calm = _s.CalmLook;
        ApplyDepthSettings();
        ApplySkin();
        CheckGalaxy();
        _idleOpacityKey = double.NaN;
        NativeMethods.SetClickThrough(_hwnd, _s.ClickThrough && !_peek.Open);
        ApplyAccent();
        if (mediaChanged) UpdateMedia(_info, force: true); else UpdateIdleVisibility();
    }

    // ------------------------------------------------------------------ presenting
    public void Present(IslandRequest r)
    {
        int token = ++_dropToken;
        if (AwayMode) SetDock(true);
        EndMorph();
        if (ShapeFor(r) is { } shape) { MorphThenShow(shape, r, token); return; }
        // a notification while resting: its icon drops into the island first, the island catches it, then opens
        if (r.Kind == IslandKind.Notification && r.Shape == IslandShape.Auto && r.Motion is "" or "drop" or "fade" && _mode == IslandMode.Compact && !_effectsReduced && IsVisible && _s.DropIn && !AwayMode)
        {
            DropInto(string.IsNullOrEmpty(r.Glyph) ? "\uE8BD" : r.Glyph);
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(430 / Speed) };
            t.Tick += (_, _) => { t.Stop(); if (token == _dropToken) PresentNow(r); };
            t.Start();
            return;
        }
        PresentNow(r);
    }

    private int _dropToken;

    private void PresentNow(IslandRequest r)
    {
        var old = CaptureCard(r);          // one card becoming another: its icon travels and its words slide (IslandWindow.CardMorph.cs)
        _cardMorphing = old != null;
        _shownKey = r.Key;
        CardShown?.Invoke(r);
        // the card's colour for the line along its top: a goal in the scoring side's colour, other match cards in the competition's,
        // everything else in its kind's colour (an alert's own tint first)
        _topColor = r.Match is { } mv
            ? C(0xFF000000 | CardColors.Line(mv.Kind == MatchViewKind.Goal && mv.Goal is { } g && mv.Match is { } gm ? (g.ForHome ? gm.HomeArgb : gm.AwayArgb) : mv.League.Argb))
            : r.Tint ?? (CardColors.For(r.Kind) is var kc and not 0 ? C(kc) : _accent.Color);
        // morphing UI: a level becomes a circle with a ring, a short glance becomes a small card
        if (_s.MorphingUI && (r.Shape != IslandShape.Auto || r.Kind is IslandKind.Volume or IslandKind.Device))
        {
            UpdateGlance(r);
            Transition(IslandMode.Glance);
            PlayGlanceEntrance(r);
            return;
        }
        switch (r.Kind)
        {
            case IslandKind.Control:
                if (r.Control != null) ControlView.Set(r.Control);
                bool fresh = _mode != IslandMode.Control;
                Transition(IslandMode.Control);
                if (fresh && !_effectsReduced) ControlView.PlayEntrance();
                return;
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
            case IslandKind.Discord:
            case IslandKind.Summary:
                // the swap brings the new content in itself, when the old has left: nothing may arrive on the old one meanwhile
                if (old == null && _mode == IslandMode.Widget && _widgetReq != null && _widgetReq.Key != r.Key && !_effectsReduced) { SwapWidget(r); PlayOpenEffect(r); return; }
                _widgetExpanded = false; UpdateWidget(r); Transition(IslandMode.Widget);
                break;
            default: Transition(IslandMode.Media); break;
        }
        _cardMorphing = false;
        PlayOpenEffect(r);
        if (old != null) MorphCard(old);
        else PlayContentEntrance();
        if (r.Kind == IslandKind.Notification) { NoticeShown?.Invoke(r.Tint ?? _accent.Color); Glow(r.Tint ?? _accent.Color, GlowKind.Flash); }
    }

    /// <summary>Card content arrives in a little sequence: the icon pops, then title, subtitle, details and buttons slide in one
    /// after another. Live refreshes of the same card don't replay it.</summary>
    private void PlayContentEntrance()
    {
        if (_effectsReduced) return;
        if (PlayChoreo()) return;
        if (_mode == IslandMode.Widget && WidgetContent.Visibility == Visibility.Visible)
        {
            int i = 0;
            Enter(WidgetTile, 0, 0, i++, pop: true);
            Enter(WidgetTitle.Visibility == Visibility.Visible ? WidgetTitle : WidgetDual, 14, 0, i++);
            Enter(WidgetSub, 14, 0, i++);
            Enter(WidgetBody, 0, 6, i++);
            Enter(WidgetBarHost, 0, 0, i++);
            Enter(WidgetBtn1, 10, 0, i++); Enter(WidgetBtn2, 10, 0, i++);
        }
        else if (_mode == IslandMode.Widget) { Enter(MatchBtns, 10, 0, 6); }
        else if (_mode == IslandMode.Notice) NoticeEntrance();
    }

    private void Enter(UIElement e, double dx, double dy, int order, bool pop = false)
    {
        if (e.Visibility != Visibility.Visible) return;
        var begin = TimeSpan.FromMilliseconds((150 + order * 55) / Speed);
        var d = TimeSpan.FromMilliseconds((pop ? 420 : 320) / Speed);
        var tr = new TranslateTransform(dx, dy); var sc = new ScaleTransform(pop ? 0.55 : 1, pop ? 0.55 : 1);
        e.RenderTransformOrigin = new Point(0.5, 0.5);
        e.RenderTransform = new TransformGroup { Children = { sc, tr } };
        e.Opacity = 0;
        e.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d) { BeginTime = begin, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        if (dx != 0) tr.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0, d) { BeginTime = begin, EasingFunction = ease });
        if (dy != 0) tr.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0, d) { BeginTime = begin, EasingFunction = ease });
        if (pop)
        {
            var back = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.55 };
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.55, 1, d) { BeginTime = begin, EasingFunction = back });
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.55, 1, d) { BeginTime = begin, EasingFunction = back });
        }
    }

    // ------------------------------------------------------------------ control center
    private bool _pulling, _pullReady;
    private double _pull;

    /// <summary>The island was pulled far enough: open the control center.</summary>
    public event Action? ControlCenterRequested;
    /// <summary>A tile or slider of the control center changed: (id, value).</summary>
    public event Action<string, double>? ControlAction;

    /// <summary>Live update of the control center on screen (volume moved, radio switched...).</summary>
    public void RefreshControl(ControlState s) { if (_mode == IslandMode.Control) ControlView.Set(s); }
    public bool ShowingControl => _mode == IslandMode.Control;

    private void StartPull()
    {
        _pulling = true; _dragged = true; _pullReady = false; _pull = 0;
        Pill.CaptureMouse();
        _pillScale.BeginAnimation(ScaleTransform.ScaleXProperty, null); _pillScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
    }

    private void UpdatePull(Point p)
    {
        _pull = ControlCenter.Pull(p.X - _downPoint.X, p.Y - _downPoint.Y, IslandPlacement.IsBottom(_s.EffectivePosition));
        double k = ControlCenter.Stretch(_pull);
        _pillScale.ScaleY = 1 + k * 1.4; _pillScale.ScaleX = 1 + k * 0.12;
        bool ready = _pull >= ControlCenter.OpenAt;
        if (ready && !_pullReady && !_effectsReduced) PlayShimmer(_accent.Color);       // "let go now"
        _pullReady = ready;
    }

    private void EndPull()
    {
        _pulling = false;
        Pill.ReleaseMouseCapture();
        var back = new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 1, Springiness = 6 };
        _pillScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(420)) { EasingFunction = back });
        _pillScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(420)) { EasingFunction = back });
        if (_pull >= ControlCenter.OpenAt) ControlCenterRequested?.Invoke();
    }

    // ------------------------------------------------------------------ island skins
    private SkinSpec? _skinSpec;
    private Brush? _skinText;
    private double _ringShown = -1;

    private static Color Argb(uint a) => Color.FromArgb((byte)(a >> 24), (byte)(a >> 16), (byte)(a >> 8), (byte)a);

    /// <summary>Island skins: Neo-Glass Dark, Cyber-Minimalist, Nord Frost Calm, Mocha Dusk (or the classic looks).</summary>
    private void ApplySkin()
    {
        var skin = IslandSkins.Resolve(_previewSkin ?? _s.IslandSkinMode, UiThemes.Resolve(_s.SettingsTheme, UiThemes.WindowsLight()));
        _skinSpec = skin == IslandSkin.Classic ? null : IslandSkins.Specs[skin];
        SkinWaveView.Spec = _skinSpec;
        if (_skinSpec is { } sk)
        {
            // on black marble a skin made for a light body (Nord Frost) reads light-on-dark: champagne text, a dark disc
            bool light = sk.Light && !_s.MarbleFinish;
            _skinText = sk.Light && _s.MarbleFinish ? MarbleFinish.Champagne : new SolidColorBrush(Argb(sk.Text));
            SkinRingTrack.Stroke = new SolidColorBrush(Argb(sk.RingTrack));
            SkinRingArc.Stroke = sk.Wave == WaveKind.Neon
                ? new LinearGradientBrush(Argb(sk.WaveColors[0]), Argb(sk.WaveColors[^1]), 45) : new SolidColorBrush(Argb(sk.Ring));
            SkinRingDisc.Fill = light ? new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)) : new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
            SkinRingGlyph.Foreground = light ? new SolidColorBrush(Argb(sk.Text)) : Brushes.White;
            // a dial: fine ticks around the ring (Tech Minimalist)
            SkinRingTicks.Visibility = sk.Ticks ? Visibility.Visible : Visibility.Collapsed;
            if (sk.Ticks) { SkinRingTicks.Stroke = new SolidColorBrush(Color.FromArgb(0x8C, 0xE6, 0xDC, 0xC8)); SkinRingTicks.Data = DialTicks(new Point(12, 12), 9.2, 11.9, 40); }
            SkinRingTrack.Margin = new Thickness(sk.Ticks ? 3.4 : 0);
            // the soft shadow under the island becomes the skin's glow
            Shadow.Background = new RadialGradientBrush(new GradientStopCollection { new(Argb(sk.Glow), 0.5), new(Color.FromArgb(0, (byte)(sk.Glow >> 16), (byte)(sk.Glow >> 8), (byte)sk.Glow), 1) });
            foreach (var t in new[] { NetDnVal, NetUpVal, BatteryChipText }) t.Foreground = _skinText;
            if (sk.Wave == WaveKind.Scope) NetDnArrow.Foreground = NetUpArrow.Foreground = _skinText;
            else { NetDnArrow.Foreground = new SolidColorBrush(Color.FromRgb(0x64, 0xD2, 0xFF)); NetUpArrow.Foreground = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)); }
        }
        else
        {
            _skinText = null;
            Shadow.Background = new RadialGradientBrush(new GradientStopCollection { new(Color.FromArgb(0x66, 0, 0, 0), 0.55), new(Color.FromArgb(0, 0, 0, 0), 1) });
            foreach (var t in new[] { NetDnVal, NetUpVal }) t.Foreground = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF));
            NetDnArrow.Foreground = new SolidColorBrush(Color.FromRgb(0x64, 0xD2, 0xFF)); NetUpArrow.Foreground = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58));
        }
        CompactBadge.Foreground = _skinText ?? _accent;
        ApplyTextLook();
        ApplyWarm();
        ApplyVeinGlow();
        ApplyAmbience();
        _cstyle = (CompactStyle)(-1);
        ApplyCompactStyle();
        ApplyPillChrome(_mode == IslandMode.Compact);
        UpdateSkinParts();
        Transition(_mode);
    }

    /// <summary>"Highlight text and numbers": scores, times and percentages bold, bigger and brighter with small quiet units, a soft dark outline
    /// around the letters of the resting pill, and (on marble) a dark cloud under the text so the gold veins fade behind it.</summary>
    private void ApplyTextLook()
    {
        bool on = _s.HighlightText, marble = _s.MarbleFinish;
        StatFormat.Enabled = on;                                                   // the football boards and "Your day" draw their own text
        StatFormat.Gold = on && marble && _s.GoldNumbers;                          // polished gold numbers on the black stone
        foreach (var rt in new[] { CompactBadge, BubbleText, BatteryChipText, NetDnVal, NetUpVal }) { rt.Emphasis = on; rt.Restyle(); }
        DualDownVal.Foreground = DualUpVal.Foreground = StatFormat.Gold ? StatFormat.GoldBrush : Brushes.White;   // the network card's big speeds
        foreach (var rt in new[] { CompactBadge, BatteryChipText, NetDnVal, NetUpVal }) rt.Halo = on && marble;
        Brush? plate = on && marble ? MarbleFinish.Plate : null;
        ChipPlate.Fill = plate; CardPlate.Fill = plate; GlancePlate.Fill = plate; NoticePlate.Fill = plate;
    }

    /// <summary>Saves a picture of the island as it is now, with whatever sits beside it (for checking looks without a screenshot of the desktop).</summary>
    public string SaveSnapshot(string path)
    {
        const double k = 2;
        Rect Of(FrameworkElement e) => e.TransformToAncestor(this).TransformBounds(new Rect(e.RenderSize));
        var area = Of(Pill);
        if (_splitShown) area.Union(Of(MatchIsland));
        if (ClockTab.Visibility == Visibility.Visible) area.Union(Of(ClockTab));
        if (_bubbleShown) area.Union(Of(Bubble));
        area.Inflate(30, 20);
        var all = new RenderTargetBitmap((int)Math.Ceiling(ActualWidth * k), (int)Math.Ceiling(ActualHeight * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
        all.Render(this);
        int w = (int)Math.Ceiling(area.Width * k), h = (int)Math.Ceiling(area.Height * k);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1E, 0x2A, 0x4A)), null, new Rect(0, 0, w / k, h / k));
            dc.DrawImage(all, new Rect(-area.X, -area.Y, ActualWidth, ActualHeight));
        }
        var bmp = new RenderTargetBitmap(w, h, 96 * k, 96 * k, PixelFormats.Pbgra32);
        bmp.Render(dv);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = System.IO.File.Create(path); enc.Save(f);
        return path;
    }

    /// <summary>A picture of the island as it is now, on a clear background (the alpha is kept), drawn from the island's own visuals: nothing
    /// behind it on the screen is captured and the window may be invisible. For the catalogue of looks (<c>--widget tour-shots</c>).
    /// <paramref name="wholeWindow"/> keeps the whole canvas (the docked and corner states, where the pill sits somewhere else).</summary>
    public string SaveStill(string path, double k = 2, bool wholeWindow = false)
    {
        var root = (FrameworkElement)Content;
        root.UpdateLayout();
        Rect Of(FrameworkElement e) { try { return e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize)); } catch { return Rect.Empty; } }
        var bounds = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        var area = bounds;
        if (!wholeWindow)
        {
            area = Of(Pill);
            if (_splitShown) area.Union(Of(MatchIsland));
            if (ClockTab.Visibility == Visibility.Visible) area.Union(Of(ClockTab));
            if (_bubbleShown) area.Union(Of(Bubble));
            if (area.IsEmpty) area = bounds;
            else
            {
                area = new Rect(area.X - 56, area.Y - 26, area.Width + 112, area.Height + 26 + 90);      // the glow and the shadow reach this far
                area.Intersect(bounds);
            }
        }
        var all = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width * k), (int)Math.Ceiling(bounds.Height * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
        all.Render(root);
        int x = Math.Max(0, (int)Math.Floor(area.X * k)), y = Math.Max(0, (int)Math.Floor(area.Y * k));
        int w = Math.Max(1, Math.Min(all.PixelWidth - x, (int)Math.Ceiling(area.Width * k))), h = Math.Max(1, Math.Min(all.PixelHeight - y, (int)Math.Ceiling(area.Height * k)));
        BitmapSource shot = new CroppedBitmap(all, new Int32Rect(x, y, w, h));
        if (!wholeWindow) shot = new CroppedBitmap(shot, Stills.OpaqueBox(shot, 12));          // no empty room around the picture
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(shot));
        using var f = System.IO.File.Create(path); enc.Save(f);
        return path;
    }

    /// <summary>Presses the card's "Expand" / "Line-ups" button (the video tour opens a card the way a click would).</summary>
    public void PressExpand() => Action2Click();

    /// <summary>While a video is recorded the island is drawn for the recorder only: the window itself is invisible on the screen.</summary>
    public void SetStealth(bool on) => Opacity = on ? 0 : 1;

    /// <summary>Brings the song card's time and progress bar up to date now (the reel recorder calls it every frame: while it
    /// records, the card's own low-priority timer may not get a turn).</summary>
    public void RefreshProgress() => UpdateProgress();

    /// <summary>Where the pill is right now in the window (the island's size setting included, as it is drawn), for the reel recorder.</summary>
    public Rect PillBounds()
    {
        try { return Pill.TransformToAncestor(this).TransformBounds(new Rect(Pill.RenderSize)); }
        catch { return Rect.Empty; }
    }

    /// <summary>Preview a skin without saving it (tray > Widgets > Preview island skins).</summary>
    public void PreviewSkin(int? mode) { _previewSkin = mode; ApplySkin(); }
    private int? _previewSkin;

    /// <summary>Which parts of the skin show: the wave when there's room (no chips), the ring whenever something plays.</summary>
    private void UpdateSkinParts()
    {
        bool cover = CoverOn;
        bool on = _skinSpec != null && _info.HasSession && !cover;
        SkinRing.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        SkinWaveView.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        // with chips (score, speed, battery) the wave gets a fixed slot after the artwork and the chips sit before the ring
        SkinWaveView.HorizontalAlignment = on && _chipsVisible ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        SkinWaveView.Width = on && _chipsVisible ? 72 : double.NaN;
        SkinWaveView.Margin = on && _chipsVisible ? new Thickness(38, 0, 0, 0) : new Thickness(40, 0, 40, 0);
        CompactChips.HorizontalAlignment = on && _chipsVisible ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        CompactChips.Margin = on && _chipsVisible ? new Thickness(0, 0, 36, 0) : new Thickness(0);
        if (on) { CompactViz.Visibility = Visibility.Collapsed; }
        CompactArt.Width = CompactArt.Height = on ? 24 : 18;
        CompactArt.CornerRadius = new CornerRadius(on ? 7 : 5);
        CompactArt.Margin = new Thickness(on ? 6 : 8, 0, 0, 0);
        bool bare = on && WarmOn;
        SkinWaveView.Live = _info.Duration <= TimeSpan.Zero || _info.Duration > TimeSpan.FromHours(12);
        SkinBars.Visibility = bare ? Visibility.Visible : Visibility.Collapsed;
        var ring = bare ? Visibility.Collapsed : Visibility.Visible;
        SkinRingDisc.Visibility = SkinRingTrack.Visibility = SkinRingArc.Visibility = SkinRingGlyph.Visibility = ring;
        SkinRingTicks.Visibility = !bare && _skinSpec?.Ticks == true ? Visibility.Visible : Visibility.Collapsed;
        if (on) { _ringShown = -1; UpdateSkinRing(); SkinWaveView.Step(null, SongProgress(), _info.IsPlaying, 0); }
        UpdateCover();
    }

    // ------------------------------------------------------------------ the cover look
    private bool CoverOn => _s.CoverLook && _s.ShowArtwork && _info.HasSession;
    private ImageSource? _coverArt;
    private Color _coverTone;

    /// <summary>The resting island filled with the song's artwork: the title over it, the chips and a play button, a gold progress line.</summary>
    private void UpdateCover()
    {
        bool on = CoverOn;
        var show = on ? Visibility.Visible : Visibility.Collapsed;
        CoverPlate.Visibility = CoverPlay.Visibility = show;
        if (!on) return;
        CompactArt.Visibility = CompactViz.Visibility = IdleDot.Visibility = Visibility.Collapsed;
        CompactChips.HorizontalAlignment = HorizontalAlignment.Right;
        CompactChips.Margin = new Thickness(0, 0, 30, 0);
        var tone = _accent.Color;
        if (CoverPlate.Background == null || !ReferenceEquals(_coverArt, _info.Art) || (_info.Art == null && tone != _coverTone))
        {
            _coverArt = _info.Art; _coverTone = tone;
            Brush back = _info.Art != null ? new ImageBrush(_info.Art) { Stretch = Stretch.UniformToFill }
                : new LinearGradientBrush(Color.FromRgb((byte)(tone.R / 2), (byte)(tone.G / 2), (byte)(tone.B / 2)), tone, 0);
            back.Freeze();
            CoverPlate.Background = back;
        }
        CoverTitle.Text = _info.Title.Length > 0 ? _info.Title : _info.SourceName;
        CoverArtist.Text = _info.Artist.Length > 0 ? _info.Artist : _info.SourceName;
        CoverText.Width = Math.Max(60, CompactSize().Width - 14 - 34 - (_chipsVisible ? _chipsW + 6 : 0));
        CoverPlayGlyph.Text = _info.IsPlaying ? "\uE769" : "\uE768";
        UpdateCoverProgress();
    }

    /// <summary>The progress line and the artwork stay inside the island's rounded shape.</summary>
    private void ClipCover()
    {
        double w = CoverPlate.ActualWidth, h = CoverPlate.ActualHeight, r = CoverPlate.CornerRadius.BottomLeft;
        if (w <= 0 || h <= 0) return;
        var shape = new RectangleGeometry(Docked ? new Rect(0, -r, w, h + r) : new Rect(0, 0, w, h), r, r);   // docked: a flat top
        shape.Freeze();
        CoverPlate.Clip = shape;
    }

    private void UpdateCoverProgress()
    {
        double width = Math.Round(SongProgress() * CompactSize().Width * 2) / 2;
        if (Math.Abs(CoverProgress.Width - width) >= 0.5) CoverProgress.Width = width;     // a repaint only when it moves
    }

    private double SongProgress() => _info.Duration > TimeSpan.Zero ? Math.Clamp(_info.PositionNow.TotalSeconds / _info.Duration.TotalSeconds, 0, 1) : 0;

    private void UpdateSkinRing()
    {
        double p = SongProgress();
        var mark = _info.IsPlaying ? PauseBars : PlayMark;
        if (!ReferenceEquals(SkinBars.Data, mark)) SkinBars.Data = mark;
        SkinRingGlyph.Text = _info.IsPlaying ? "\uE769" : "\uE768";
        if (Math.Abs(p - _ringShown) < 0.003) return;
        _ringShown = p;
        SkinRingArc.Data = RingArc(new Point(12, 12), _skinSpec?.Ticks == true ? 7.5 : 10.9, Math.Max(0.02, p));
    }

    private static System.Windows.Media.Geometry DialTicks(Point c, double r0, double r1, int count)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
            for (int i = 0; i < count; i++)
            {
                double a = Math.PI * 2 * i / count, inner = i % 5 == 0 ? r0 - 0.8 : r0;
                ctx.BeginFigure(new Point(c.X + inner * Math.Cos(a), c.Y + inner * Math.Sin(a)), false, false);
                ctx.LineTo(new Point(c.X + r1 * Math.Cos(a), c.Y + r1 * Math.Sin(a)), true, false);
            }
        g.Freeze();
        return g;
    }

    // ------------------------------------------------------------------ morphing UI
    private Size _glanceSize = new(46, 46);
    private string _noticeMotion = "";
    private Color? _noticeTint;
    private ActivityMode _activity;
    private CompactStyle? _modeStyle;

    /// <summary>Smart Awareness: what you're doing changes the resting pill's style (neon for games, glass for films, minimal at work).</summary>
    public void SetActivityMode(ActivityMode m)
    {
        if (m == _activity) return;
        _activity = m;
        _modeStyle = Awareness.StyleFor(m);
        ApplyCompactStyle();
    }

    private void UpdateGlance(IslandRequest r)
    {
        bool circle = r.Kind == IslandKind.Volume || r.Shape == IslandShape.Circle;
        Color c = r.Tint ?? _accent.Color;
        double level = r.Kind == IslandKind.Volume ? (r.Muted ? 0 : Math.Clamp(r.Level, 0, 1)) : r.Progress;
        GlanceRing.Stroke = new SolidColorBrush(c);
        GlanceRing.Data = level >= 0 ? RingArc(new Point(17, 17), 15.5, level) : null;
        GlanceTrack.Visibility = level >= 0 ? Visibility.Visible : Visibility.Collapsed;
        bool num = r.Kind == IslandKind.Volume && !r.Muted;
        GlanceNum.Visibility = num ? Visibility.Visible : Visibility.Collapsed;
        GlanceNum.Text = num ? Math.Round(level * 100).ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
        GlanceGlyph.Visibility = num ? Visibility.Collapsed : Visibility.Visible;
        MorphGlyph(GlanceGlyph, r.Kind == IslandKind.Volume ? "" : string.IsNullOrEmpty(r.Glyph) ? "" : r.Glyph);
        GlanceGlyph.Foreground = level < 0 && r.Tint is { } t ? new SolidColorBrush(t) : Brushes.White;
        GlanceDot.Background = level < 0 ? new SolidColorBrush(Color.FromArgb(0x30, c.R, c.G, c.B)) : null;
        // a notification glance shows the app's own icon when it has one
        var appIcon = r.IconKey.StartsWith("app:", StringComparison.Ordinal) ? AppIcons.Get(r.IconKey[4..]) : null;
        GlanceAppIcon.Source = appIcon;
        GlanceAppIcon.Visibility = appIcon != null ? Visibility.Visible : Visibility.Collapsed;
        if (appIcon != null) { GlanceGlyph.Visibility = Visibility.Collapsed; GlanceDot.Background = new SolidColorBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF)); }
        GlanceText.Visibility = circle ? Visibility.Collapsed : Visibility.Visible;
        if (circle) { _glanceSize = new Size(46, 46); return; }
        string title = r.Kind == IslandKind.Device ? $"{r.Subtitle} · {r.Title}" : r.Title;
        string sub = r.Kind == IslandKind.Device ? "" : r.Subtitle;
        StatBlock.Set(GlanceTitle, title, _s.HighlightText && StatBlock.IsStatTitle(r.Kind));
        StatBlock.Set(GlanceSub, sub, _s.HighlightText && StatBlock.IsStatSub(r.Kind));
        GlanceSub.Visibility = sub.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        GlanceText.Width = double.NaN;
        GlanceTitle.Measure(new Size(double.PositiveInfinity, 46)); GlanceSub.Measure(new Size(double.PositiveInfinity, 46));
        double tw = Math.Min(240, Math.Max(GlanceTitle.DesiredSize.Width, sub.Length > 0 ? GlanceSub.DesiredSize.Width : 0));
        GlanceText.Width = tw;
        _glanceSize = new Size(Math.Ceiling(48 + tw + 23), 46);                 // room for the rim, so a long title isn't clipped
    }

    private static System.Windows.Media.Geometry RingArc(Point c, double r, double frac)
    {
        frac = Math.Clamp(frac, 0, 1);
        if (frac <= 0.001) return System.Windows.Media.Geometry.Empty;
        if (frac >= 0.999) return new EllipseGeometry(c, r, r);
        double a0 = -Math.PI / 2, a1 = a0 + Math.PI * 2 * frac;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(c.X + r * Math.Cos(a0), c.Y + r * Math.Sin(a0)), false, false);
            ctx.ArcTo(new Point(c.X + r * Math.Cos(a1), c.Y + r * Math.Sin(a1)), new Size(r, r), 0, frac > 0.5, SweepDirection.Clockwise, true, true);
        }
        g.Freeze();
        return g;
    }

    private IslandKind _lastGlanceKind; private DateTime _lastGlanceAt;

    private void PlayGlanceEntrance(IslandRequest r)
    {
        bool fresh = !(_lastGlanceKind == r.Kind && (DateTime.UtcNow - _lastGlanceAt).TotalSeconds < 2.5);
        _lastGlanceKind = r.Kind; _lastGlanceAt = DateTime.UtcNow;
        if (!_effectsReduced && !fresh) GlanceTick();
        if (_effectsReduced || !fresh) return;     // dragging the volume: the ring and number move, no replay
        Enter(GlanceDot, 0, 0, 0, pop: true);
        if (GlanceText.Visibility == Visibility.Visible) Enter(GlanceText, 10, 0, 1);
    }

    /// <summary>Each kind of notification arrives its own way: mail slides in like a letter, a reminder rings like a bell, a warning shakes
    /// with a red edge, a success pops with a ring, a call rings, social pops.</summary>
    private void NoticeEntrance()
    {
        if (NoticeChoreo()) return;
        int i = 0;
        var c = _noticeTint ?? _accent.Color;
        NoticeGlyph.RenderTransform = null;
        switch (_noticeMotion)
        {
            case "slide":
                Enter(NoticeTile, -34, 0, i++); Enter(NoticeTitle, 24, 0, i++); Enter(NoticeMsg, 24, 0, i++); return;
            case "swing":
            case "ring":
            {
                Enter(NoticeTile, 0, 0, i++, pop: true); Enter(NoticeTitle, 14, 0, i++); Enter(NoticeMsg, 14, 0, i++);
                var rot = new RotateTransform(0); NoticeGlyph.RenderTransformOrigin = new Point(0.5, _noticeMotion == "swing" ? 0.1 : 0.5); NoticeGlyph.RenderTransform = rot;
                var a = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(380 / Speed) };
                double[] angles = _noticeMotion == "swing" ? new double[] { 0, -22, 18, -12, 8, -4, 0 } : new double[] { 0, -14, 14, -14, 14, -14, 14, 0 };
                double step = _noticeMotion == "swing" ? 110 : 60;
                for (int k = 0; k < angles.Length; k++) a.KeyFrames.Add(new EasingDoubleKeyFrame(angles[k], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(k * step)), new SineEase()));
                if (_noticeMotion == "ring") a.RepeatBehavior = new RepeatBehavior(2);
                rot.BeginAnimation(RotateTransform.AngleProperty, a);
                return;
            }
            case "shake":
            {
                Enter(NoticeTile, 0, 0, i++, pop: true); Enter(NoticeTitle, 14, 0, i++); Enter(NoticeMsg, 14, 0, i++);
                var shake = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(320 / Speed) };
                double[] xs = { 0, -6, 6, -5, 5, -3, 3, 0 };
                for (int k = 0; k < xs.Length; k++) shake.KeyFrames.Add(new LinearDoubleKeyFrame(xs[k], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(k * 45))));
                _pillShift.BeginAnimation(TranslateTransform.XProperty, shake);
                Ring(c, 0.05); Ring(c, 0.35);
                return;
            }
            case "check":
            case "pop":
            {
                var sc = new ScaleTransform(0.2, 0.2); NoticeGlyph.RenderTransformOrigin = new Point(0.5, 0.5); NoticeGlyph.RenderTransform = sc;
                var a = new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(560 / Speed)) { BeginTime = TimeSpan.FromMilliseconds(260 / Speed), EasingFunction = new ElasticEase { Oscillations = 2, Springiness = 4 } };
                sc.BeginAnimation(ScaleTransform.ScaleXProperty, a); sc.BeginAnimation(ScaleTransform.ScaleYProperty, a);
                Enter(NoticeTitle, 14, 0, 1); Enter(NoticeMsg, 14, 0, 2);
                if (_noticeMotion == "check") Ring(c, 0.1);
                return;
            }
            default:
                Enter(NoticeGlyph, 0, 0, i++, pop: true); Enter(NoticeTitle, 14, 0, i++); Enter(NoticeMsg, 14, 0, i++); return;
        }
    }

    // ------------------------------------------------------------------ secret animations
    private readonly SecretMoves _secrets = new();
    private readonly DispatcherTimer _eyesTimer = new() { Interval = SecretMoves.EyesAfter };
    private readonly DispatcherTimer _blinkTimer = new() { Interval = TimeSpan.FromSeconds(3.2) };
    private DateTime? _midnightShown;

    /// <summary>Three quick clicks: the island wobbles like jelly and a light runs around it.</summary>
    public void PlayJelly()
    {
        if (_effectsReduced) return;
        var x = new DoubleAnimationUsingKeyFrames(); var y = new DoubleAnimationUsingKeyFrames();
        double[] xs = { 1, 1.16, 0.88, 1.08, 0.95, 1.02, 1 }, ys = { 1, 0.82, 1.14, 0.92, 1.05, 0.98, 1 };
        for (int k = 0; k < xs.Length; k++)
        {
            var t = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(k * 95));
            x.KeyFrames.Add(new EasingDoubleKeyFrame(xs[k], t, new SineEase())); y.KeyFrames.Add(new EasingDoubleKeyFrame(ys[k], t, new SineEase()));
        }
        _pillScale.BeginAnimation(ScaleTransform.ScaleXProperty, x); _pillScale.BeginAnimation(ScaleTransform.ScaleYProperty, y);
        PlayShimmer(Hue(_accent.Color, 140, 0xFF));
    }

    /// <summary>A flick of the mouse wheel: a rainbow chases around the edge twice.</summary>
    public void PlayRainbow()
    {
        if (_effectsReduced) return;
        var g = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromRgb(0xFF, 0x37, 0x5F), 0), new(Color.FromRgb(0xFF, 0x9F, 0x0A), 0.17), new(Color.FromRgb(0xFF, 0xD6, 0x0A), 0.33),
            new(Color.FromRgb(0x30, 0xD1, 0x58), 0.5), new(Color.FromRgb(0x0A, 0x84, 0xFF), 0.67), new(Color.FromRgb(0xBF, 0x5A, 0xF2), 0.83), new(Color.FromRgb(0xFF, 0x37, 0x5F), 1)
        }, new Point(0, 0), new Point(1, 1));
        var rot = new RotateTransform(0, 0.5, 0.5); g.RelativeTransform = rot;
        StopChromeMotion();
        Pill.BorderBrush = g; Pill.BorderThickness = new Thickness(2);
        var a = new DoubleAnimation(0, 720, TimeSpan.FromMilliseconds(1700)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
        a.Completed += (_, _) => ApplyPillChrome(_mode == IslandMode.Compact);
        rot.BeginAnimation(RotateTransform.AngleProperty, a);
    }

    /// <summary>Rest the cursor on the idle island: it opens its eyes, follows the cursor and blinks.</summary>
    public void ShowEyes(bool on)
    {
        if (on == (Eyes.Visibility == Visibility.Visible)) return;
        Eyes.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        IdleDot.Opacity = on ? 0 : 1;
        if (on)
        {
            var pop = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 } };
            EyesBlink.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            _blinkTimer.Start();
        }
        else _blinkTimer.Stop();
    }

    private void Blink()
    {
        var b = new DoubleAnimationUsingKeyFrames();
        b.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        b.KeyFrames.Add(new LinearDoubleKeyFrame(0.08, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(70))));
        b.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150))));
        EyesBlink.BeginAnimation(ScaleTransform.ScaleYProperty, b);
    }

    private void LookAt(Point p)
    {
        var (lx, ly) = SecretMoves.Look(p.X - 7.5, p.Y - 7, 2.6);
        var (rx, ry) = SecretMoves.Look(p.X - 22.5, p.Y - 7, 2.6);
        Canvas.SetLeft(PupilL, 5 + lx); Canvas.SetTop(PupilL, 4 + ly);
        Canvas.SetLeft(PupilR, 20 + rx); Canvas.SetTop(PupilR, 4 + ry);
    }

    /// <summary>At midnight the island sparkles once: a new day.</summary>
    private void CheckMidnight()
    {
        var now = DateTime.Now;
        if (!_s.SecretAnimations || _effectsReduced || !IsVisible || !SecretMoves.IsMidnight(now, _midnightShown)) return;
        _midnightShown = now.Date;
        PlaySparkle();
    }

    public void PlaySparkle()
    {
        Ring(Color.FromRgb(0xFF, 0xD6, 0x0A), 0); Ring(Color.FromRgb(0xBF, 0x5A, 0xF2), 0.25);
        PlayShimmer(Color.FromRgb(0xFF, 0xD6, 0x0A));
    }

    // ------------------------------------------------------------------ Smart Glow + depth
    private double _glowStrength = 1;
    private bool _night;
    private Color? _tintColor;
    private bool _glowBusy;

    /// <summary>Screen adaptation: glow strength (dim screen / night) and warmer light at night.</summary>
    public void SetGlowStrength(double strength, bool night)
    {
        _glowStrength = Math.Clamp(strength, 0.2, 1); _night = night;
        RefreshTint();
    }

    private Color Warm(Color c)
    {
        var (r, g, b) = ScreenAdapt.Warm(c.R, c.G, c.B, _night);
        return Color.FromRgb(r, g, b);
    }

    /// <summary>Smart Glow: a flash for a notification, a calm breath for charging, a sweep when a download is done, a steady tint per activity.</summary>
    public void Glow(Color c, GlowKind kind)
    {
        // the marble's veins light up with the same moments (they have their own switch, apart from Smart Glow's)
        if (kind != GlowKind.Tint) PulseVeins(Warm(c), kind == GlowKind.Flash ? VeinPulse.Flash : kind == GlowKind.Breathe ? VeinPulse.Breathe : VeinPulse.Sweep);
        if (!_s.SmartGlowEnabled || _effectsReduced || !IsVisible) return;
        c = Warm(c);
        byte a = (byte)(0xA8 * _glowStrength);
        if (kind == GlowKind.Tint) { _tintColor = c; RefreshTint(); return; }
        _glowBusy = true;
        GlowA.BeginAnimation(GradientStop.ColorProperty, null);
        GlowA.Color = Color.FromArgb(a, c.R, c.G, c.B);
        GlowB.Color = Color.FromArgb(0, c.R, c.G, c.B);
        HaloA.Color = Color.FromArgb((byte)(0x8C * _glowStrength), c.R, c.G, c.B);
        HaloB.Color = Color.FromArgb(0, c.R, c.G, c.B);
        var inner = new DoubleAnimationUsingKeyFrames(); var halo = new DoubleAnimationUsingKeyFrames();
        void K(DoubleAnimationUsingKeyFrames x, double v, double ms) => x.KeyFrames.Add(new EasingDoubleKeyFrame(v, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)), new SineEase { EasingMode = EasingMode.EaseInOut }));
        switch (kind)
        {
            case GlowKind.Flash:
                K(inner, 0, 0); K(inner, 1, 140); K(inner, 0, 1000);
                K(halo, 0, 0); K(halo, 0.9, 160); K(halo, 0, 1100);
                break;
            case GlowKind.Breathe:
                for (int i = 0; i < 3; i++) { K(inner, 0.15, i * 1700); K(inner, 0.95, i * 1700 + 850); K(halo, 0, i * 1700); K(halo, 0.55, i * 1700 + 850); }
                K(inner, 0, 3 * 1700); K(halo, 0, 3 * 1700);
                break;
            case GlowKind.Sweep:
                K(inner, 0, 0); K(inner, 0.85, 200); K(inner, 0, 1300);
                K(halo, 0, 0); K(halo, 0.7, 250); K(halo, 0, 1300);
                PlayShimmer(c);
                break;
        }
        inner.Completed += (_, _) => { _glowBusy = false; RefreshTint(); };
        SmartGlowRect.BeginAnimation(OpacityProperty, inner);
        if (_s.DepthEffects) Halo.BeginAnimation(OpacityProperty, halo);
    }

    // ------------------------------------------------------------------ glowing veins (black marble)
    private int _veinGen;

    /// <summary>The marble's gold veins light up in the colour of the moment, then die down: a goal (the scoring team's colour), a notification
    /// (the app's), charging (a calm green breath), a finished download (a light that runs along the veins). The lit veins are a picture laid
    /// over the stone, so only their opacity moves, and only while the pulse lasts. Nothing while the effects are reduced (a game in front).</summary>
    public void PulseVeins(Color c, VeinPulse kind, bool lively = false)
    {
        if (!_s.MarbleFinish || !_s.VeinGlow || (_effectsReduced && !lively) || !IsVisible) return;
        int gen = ++_veinGen;
        VeinGlow.Background = MarbleFinish.VeinLight(0xFF000000u | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B);
        VeinGlow.OpacityMask = null;
        VeinGlow.Visibility = Visibility.Visible;
        double k = Math.Max(0.5, _glowStrength);                       // softer on a dim screen and at night, like Smart Glow
        var a = new DoubleAnimationUsingKeyFrames();
        foreach (var (ms, v) in VeinGlowPlan.Keyframes(kind))
            a.KeyFrames.Add(new EasingDoubleKeyFrame(v * k, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)), new SineEase { EasingMode = EasingMode.EaseInOut }));
        if (kind == VeinPulse.Sweep)
        {
            // only a band of the lit veins shows, and the band runs across the island
            var mask = new LinearGradientBrush { StartPoint = new Point(0, 0.3), EndPoint = new Point(1, 0.7) };
            var s0 = new GradientStop(Colors.Transparent, -0.4); var s1 = new GradientStop(Colors.White, -0.2); var s2 = new GradientStop(Colors.Transparent, 0);
            mask.GradientStops.Add(s0); mask.GradientStops.Add(s1); mask.GradientStops.Add(s2);
            VeinGlow.OpacityMask = mask;
            void Run(GradientStop g, double from, double to) =>
                g.BeginAnimation(GradientStop.OffsetProperty, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(1400)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
            Run(s0, -0.4, 1.0); Run(s1, -0.2, 1.2); Run(s2, 0, 1.4);
        }
        a.Completed += (_, _) => { if (gen != _veinGen) return; VeinGlow.Visibility = Visibility.Collapsed; VeinGlow.OpacityMask = null; };
        VeinGlow.BeginAnimation(OpacityProperty, a);
    }

    /// <summary>The glow is switched off (or the marble is): whatever is lit goes dark at once.</summary>
    private void ApplyVeinGlow()
    {
        if (_s.MarbleFinish && _s.VeinGlow) return;
        _veinGen++;
        VeinGlow.BeginAnimation(OpacityProperty, null);
        VeinGlow.Opacity = 0; VeinGlow.Visibility = Visibility.Collapsed; VeinGlow.OpacityMask = null;
    }

    /// <summary>Terminal preview: <c>--widget veins-goal</c> / <c>veins-gold</c> / <c>veins-note</c> / <c>veins-sweep</c> / <c>veins-charge</c>.</summary>
    public void DemoVeins(string which)
    {
        switch (which)
        {
            case "goal": PulseVeins(Argb(VeinGlowPlan.GoalArgb(0xFFC8102E)), VeinPulse.Goal); break;      // a red kit
            case "gold": PulseVeins(Argb(VeinGlowPlan.GoalArgb(0xFFF5F5F5)), VeinPulse.Goal); break;      // an all-white kit
            case "note": PulseVeins(Color.FromRgb(0x25, 0xD3, 0x66), VeinPulse.Flash); break;
            case "sweep": PulseVeins(Color.FromRgb(0x0A, 0x84, 0xFF), VeinPulse.Sweep); break;
            default: PulseVeins(Color.FromRgb(0x30, 0xD1, 0x58), VeinPulse.Breathe); break;
        }
    }

    /// <summary>The steady activity light, only in the resting pill and only when nothing else is glowing.</summary>
    private void RefreshTint()
    {
        if (_glowBusy) return;
        bool on = _tintColor is { } && _mode == IslandMode.Compact && _s.SmartGlowEnabled && !_effectsReduced;
        if (on)
        {
            var c = _tintColor!.Value;
            GlowA.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(Color.FromArgb((byte)(0x55 * _glowStrength), c.R, c.G, c.B), TimeSpan.FromMilliseconds(600)));
            GlowB.Color = Color.FromArgb(0, c.R, c.G, c.B);
        }
        SmartGlowRect.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 0.7 : 0, TimeSpan.FromMilliseconds(700)));
    }

    /// <summary>Clears the activity light (normal mode).</summary>
    public void ClearTint() { _tintColor = null; RefreshTint(); }

    /// <summary>Shadow and halo follow the pill's size and corner (called whenever the pill's size changes).</summary>
    private void SyncDepth()
    {
        double pw = Pill.ActualWidth, ph = Pill.ActualHeight;
        if (pw <= 0 || ph <= 0) return;
        Place(Shadow, ShadowMove, 7, 3);
        Place(Halo, HaloMove, 18, 0);
        Sheen.Height = Math.Max(8, ph * 0.55);
        void Place(Border e, TranslateTransform t, double pad, double down)
        {
            double w = pw + pad * 2, h = ph + pad * 2;
            e.Width = w; e.Height = h;
            e.HorizontalAlignment = Pill.HorizontalAlignment; e.VerticalAlignment = Pill.VerticalAlignment;
            e.CornerRadius = new CornerRadius(Math.Min(h / 2, Pill.CornerRadius.BottomLeft + pad));
            int hz = IslandPlacement.Horizontal(_s.EffectivePosition); bool bottom = IslandPlacement.IsBottom(_s.EffectivePosition);
            double mTop = Docked ? 0 : 4;
            t.X = hz < 0 ? 4 + pw / 2 - w / 2 : hz > 0 ? w / 2 - pw / 2 - 4 : 0;
            t.Y = (bottom ? h / 2 - ph / 2 - 4 : mTop + ph / 2 - h / 2) + down;
        }
    }

    /// <summary>Parallax: the glass sheen and the edge light drift against the cursor, the content follows it a hair: a sense of layers.</summary>
    private void Parallax(Point p)
    {
        if (!_s.DepthEffects || _effectsReduced) return;
        double w = Math.Max(1, Pill.ActualWidth), h = Math.Max(1, Pill.ActualHeight);
        double nx = Math.Clamp(p.X / w * 2 - 1, -1, 1), ny = Math.Clamp(p.Y / h * 2 - 1, -1, 1);
        SheenMove.BeginAnimation(TranslateTransform.XProperty, null); SheenMove.X = -nx * 10;
        EdgeMove.BeginAnimation(TranslateTransform.XProperty, null); EdgeMove.X = -nx * 8;
        LayersMove.BeginAnimation(TranslateTransform.XProperty, null); LayersMove.BeginAnimation(TranslateTransform.YProperty, null);
        LayersMove.X = nx * 1.2; LayersMove.Y = ny * 0.8;
        ShadowMove.BeginAnimation(TranslateTransform.XProperty, null);
        EdgeMid.Color = Color.FromArgb((byte)(0x30 + 0x30 * (1 - Math.Abs(nx))), 0xFF, 0xFF, 0xFF);
    }

    private void ParallaxReset()
    {
        var d = TimeSpan.FromMilliseconds(450); var ease = new ElasticEase { Oscillations = 1, Springiness = 5 };
        SheenMove.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, d) { EasingFunction = ease });
        EdgeMove.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, d) { EasingFunction = ease });
        LayersMove.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, d) { EasingFunction = ease });
        LayersMove.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, d) { EasingFunction = ease });
    }

    private void ApplyDepthSettings()
    {
        var v = _s.DepthEffects ? Visibility.Visible : Visibility.Collapsed;
        Shadow.Visibility = Sheen.Visibility = EdgeLight.Visibility = Halo.Visibility = v;
        SyncDepth();
    }

    // ------------------------------------------------------------------ fluid morphing: things move to their place
    /// <summary>Opening the player: the little artwork in the pill flies and grows into the big artwork's place instead of a cross-fade.</summary>
    private void MorphArtIn()
    {
        if (_effectsReduced || CompactArt.Visibility != Visibility.Visible || !_s.MorphingUI) return;
        double pw = Pill.ActualWidth > 0 ? Pill.ActualWidth : 120, ph = Pill.ActualHeight > 0 ? Pill.ActualHeight : 26;
        // the big art sits at (18,14) of the 420-wide player, which is centred in the growing pill
        double startX = 8 - ((pw - 420) / 2 + 18), startY = (ph - 18) / 2 - 14;
        var tr = new TranslateTransform(startX, startY); var sc = new ScaleTransform(18.0 / 72, 18.0 / 72);
        ArtBorder.RenderTransformOrigin = new Point(0, 0);
        ArtBorder.RenderTransform = new TransformGroup { Children = { sc, tr } };
        var d = TimeSpan.FromMilliseconds(520 / Speed);
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
        tr.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(startX, 0, d) { EasingFunction = ease });
        tr.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(startY, 0, d) { EasingFunction = ease });
        sc.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(18.0 / 72, 1, d) { EasingFunction = ease });
        sc.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(18.0 / 72, 1, d) { EasingFunction = ease });
    }

    /// <summary>Closing the player: the small artwork in the pill lands from big to small.</summary>
    private void MorphArtOut()
    {
        if (_effectsReduced || CompactArt.Visibility != Visibility.Visible || !_s.MorphingUI) return;
        var sc = new ScaleTransform(2.6, 2.6); CompactArt.RenderTransformOrigin = new Point(0, 0.5); CompactArt.RenderTransform = sc;
        var a = new DoubleAnimation(2.6, 1, TimeSpan.FromMilliseconds(420 / Speed)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 } };
        sc.BeginAnimation(ScaleTransform.ScaleXProperty, a); sc.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    /// <summary>A glyph changing inside the same spot cross-fades instead of jumping.</summary>
    private void MorphGlyph(System.Windows.Controls.TextBlock tb, string glyph)
    {
        if (tb.Text == glyph) return;
        tb.Text = glyph;
        if (_effectsReduced) return;
        var sc = new ScaleTransform(0.6, 0.6); tb.RenderTransformOrigin = new Point(0.5, 0.5); tb.RenderTransform = sc;
        var a = new DoubleAnimation(0.6, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 } };
        sc.BeginAnimation(ScaleTransform.ScaleXProperty, a); sc.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        tb.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
    }

    // ------------------------------------------------------------------ screen adaptation: make way
    private readonly DispatcherTimer _wayTimer = new() { Interval = TimeSpan.FromMilliseconds(110) };
    private bool _lbPrev, _pressedOutside, _makingWay;

    /// <summary>Dragging or selecting across the resting island (or holding Ctrl over it) fades it away and lets clicks through to the app
    /// underneath; it comes back when the cursor leaves.</summary>
    private void CheckMakeWay()
    {
        if (!_s.MakeWay || !IsVisible || _hwnd == IntPtr.Zero || _dragging || _mode is not (IslandMode.Compact or IslandMode.Glance)) { if (_makingWay) SetMakeWay(false); return; }
        var (cx, cy) = NativeMethods.CursorPos();
        bool Over(FrameworkElement e)
        {
            Point a = e.PointToScreen(new Point(-6, -6)), b = e.PointToScreen(new Point(e.ActualWidth + 6, e.ActualHeight + 6));
            return cx >= Math.Min(a.X, b.X) && cx <= Math.Max(a.X, b.X) && cy >= Math.Min(a.Y, b.Y) && cy <= Math.Max(a.Y, b.Y);
        }
        bool over;
        try { over = Over(Pill) || (_splitShown && Over(MatchIsland)); }
        catch { return; }
        bool lb = NativeMethods.KeyDown(0x01), ctrl = NativeMethods.KeyDown(0x11);
        if (lb && !_lbPrev) _pressedOutside = !over;
        if (!lb) _pressedOutside = false;
        _lbPrev = lb;
        bool want = ScreenAdapt.MakeWay(over, lb, _pressedOutside, ctrl);
        if (want != _makingWay) SetMakeWay(want);
    }

    private void SetMakeWay(bool on)
    {
        _makingWay = on;
        NativeMethods.SetClickThrough(_hwnd, on || (_s.ClickThrough && !_peek.Open));
        if (on) Pill.BeginAnimation(OpacityProperty, new DoubleAnimation(0.12, TimeSpan.FromMilliseconds(160)));
        else { _idleOpacityKey = double.NaN; UpdateIdleVisibility(); }
        // the second island and the match clock step aside and come back with the pill
        if (_splitShown) MatchIsland.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 0.12 : 1, TimeSpan.FromMilliseconds(160)));
        ClockTab.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 0.12 : 1, TimeSpan.FromMilliseconds(160)));
        Shadow.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 0 : 0.85, TimeSpan.FromMilliseconds(160)));
    }

    // ------------------------------------------------------------------ touch feel: press, drop-in
    /// <summary>The island gives a little under the mouse button and springs back when released.</summary>
    private void Press(bool down)
    {
        if (_effectsReduced) return;
        double to = down ? 0.965 : RestScale;
        if (!down && Math.Abs(_pillScale.ScaleX - to) < 0.001 && !_pillScale.HasAnimatedProperties) return;
        IEasingFunction ease = down ? new QuadraticEase { EasingMode = EasingMode.EaseOut } : new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 1, Springiness = 6 };
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(down ? 110 : 420)) { EasingFunction = ease };
        _pillScale.BeginAnimation(ScaleTransform.ScaleXProperty, a); _pillScale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    /// <summary>An app icon falls into the resting island from the open side (above it for bottom corners, below it for the top), the
    /// island catches it with a small squash. Also used on its own when a notification is held back (call, focus): you see that
    /// something arrived without anything opening.</summary>
    public void DropInto(string glyph)
    {
        if (_effectsReduced || !IsVisible) return;
        bool bottom = IslandPlacement.IsBottom(_s.EffectivePosition);
        DropGlyph.Text = glyph;
        DropGlyph.Foreground = _accent;
        DropIcon.HorizontalAlignment = Pill.HorizontalAlignment; DropIcon.VerticalAlignment = Pill.VerticalAlignment;
        int hz = IslandPlacement.Horizontal(_s.EffectivePosition);
        double pw = Pill.ActualWidth > 0 ? Pill.ActualWidth : 84, ph = Pill.ActualHeight > 0 ? Pill.ActualHeight : 26;
        double cx = hz < 0 ? 4 + pw / 2 - 11 : hz > 0 ? -(4 + pw / 2 - 11) : 0;
        double edge = (bottom ? -4 : (Docked ? 0 : 4)) + (bottom ? -(ph / 2 - 11) : ph / 2 - 11);
        DropIcon.Margin = new Thickness(0);
        DropMove.X = cx;
        double start = edge + (bottom ? -58 : 58);
        DropIcon.Visibility = Visibility.Visible;
        var d = TimeSpan.FromMilliseconds(380 / Speed);
        var fall = new DoubleAnimation(start, edge, d) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
        DropMove.BeginAnimation(TranslateTransform.YProperty, fall);
        var shrink = new DoubleAnimationUsingKeyFrames { Duration = d };
        shrink.KeyFrames.Add(new LinearDoubleKeyFrame(1.15, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        shrink.KeyFrames.Add(new EasingDoubleKeyFrame(0.9, KeyTime.FromTimeSpan(d * 0.8), new QuadraticEase()));
        shrink.KeyFrames.Add(new EasingDoubleKeyFrame(0.3, KeyTime.FromTimeSpan(d), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        DropScale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink); DropScale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
        var op = new DoubleAnimationUsingKeyFrames { Duration = d };
        op.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        op.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(d * 0.25)));
        op.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(d * 0.85)));
        op.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(d)));
        op.Completed += (_, _) => DropIcon.Visibility = Visibility.Collapsed;
        DropIcon.BeginAnimation(OpacityProperty, op);
        // the catch: the island squashes along the drop and bounces back
        var sy = new DoubleAnimationUsingKeyFrames { BeginTime = d * 0.9 };
        sy.KeyFrames.Add(new EasingDoubleKeyFrame(0.84, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(70)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        sy.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(460)), new ElasticEase { Oscillations = 2, Springiness = 5 }));
        var sx = new DoubleAnimationUsingKeyFrames { BeginTime = d * 0.9 };
        sx.KeyFrames.Add(new EasingDoubleKeyFrame(1.07, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(70)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        sx.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(460)), new ElasticEase { Oscillations = 2, Springiness = 5 }));
        _pillScale.BeginAnimation(ScaleTransform.ScaleXProperty, sx); _pillScale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
        // a flash of light where it landed
        Ripple.Width = pw; Ripple.Height = ph; Ripple.CornerRadius = new CornerRadius(ph / 2);
        Ripple.BorderBrush = new SolidColorBrush(Color.FromArgb(0xC0, _accent.Color.R, _accent.Color.G, _accent.Color.B));
        var grow = new DoubleAnimation(1, 1.18, TimeSpan.FromMilliseconds(520)) { BeginTime = d * 0.9, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        RippleScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow); RippleScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        var fade = new DoubleAnimationUsingKeyFrames { BeginTime = d * 0.9 };
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.8, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(520)), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        Ripple.BeginAnimation(OpacityProperty, fade);
    }

    // ------------------------------------------------------------------ opening effects, ambience, privacy dots, live bubble
    /// <summary>Music leaves a ring like a sound wave, notifications give a heartbeat pulse, a goal sends out a double burst
    /// in the competition colour; everything else just springs open.</summary>
    private void PlayOpenEffect(IslandRequest r)
    {
        if (Calm(r) || !IsVisible) return;
        switch (OpenEffects.For(r))
        {
            case OpenEffect.Ripple: Ring(r.Kind == IslandKind.Discord ? Color.FromRgb(0x58, 0x65, 0xF2) : _accent.Color, 0); break;
            case OpenEffect.Burst:
            {
                uint lc = r.Match?.League.Argb ?? 0xFFFFFFFF;
                var c = Color.FromRgb((byte)(lc >> 16), (byte)(lc >> 8), (byte)lc);
                Ring(c, 0.18); Ring(c, 0.42);
                // the veins of the stone light up in the scoring team's colour (gold for an all-white kit)
                if (r.Match is { Kind: MatchViewKind.Goal, Goal: { } gl, Match: { } gm })
                    PulseVeins(Argb(VeinGlowPlan.GoalArgb(gl.ForHome ? gm.HomeArgb : gm.AwayArgb)), VeinPulse.Goal, ReducedOnlyForIdle);
                // the island takes the hit as the GOAL banner lands
                var shake = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(300 / Speed + 900) };
                double[] xs = { 0, -4, 4, -3, 3, -1.5, 1.5, 0 };
                for (int i = 0; i < xs.Length; i++) shake.KeyFrames.Add(new LinearDoubleKeyFrame(xs[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * 45))));
                _pillShift.BeginAnimation(TranslateTransform.XProperty, shake);
                break;
            }
            case OpenEffect.Pulse:
            {
                var st = _pillScale;
                var a = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(380 / Speed) };
                a.KeyFrames.Add(new EasingDoubleKeyFrame(1.045, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(130)), new SineEase { EasingMode = EasingMode.EaseOut }));
                a.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(420)), new ElasticEase { Oscillations = 1, Springiness = 5 }));
                st.BeginAnimation(ScaleTransform.ScaleXProperty, a); st.BeginAnimation(ScaleTransform.ScaleYProperty, a);
                break;
            }
        }
    }

    private void Ring(Color c, double delay)
    {
        var size = _lastTarget;
        Ripple.Width = size.Width; Ripple.Height = size.Height;
        Ripple.CornerRadius = new CornerRadius(Math.Min(size.Height / 2, Math.Max(14, _look.ExpandedCorner)));
        Ripple.BorderBrush = new SolidColorBrush(Color.FromArgb(0xD0, c.R, c.G, c.B));
        var begin = TimeSpan.FromMilliseconds(300 / Speed + delay * 1000);
        var d = TimeSpan.FromMilliseconds(750);
        var grow = new DoubleAnimation(1, 1.14, d) { BeginTime = begin, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        RippleScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        RippleScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 1 + 0.14 * size.Width / Math.Max(1, size.Height) * 0.35, d) { BeginTime = begin, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        var fade = new DoubleAnimationUsingKeyFrames { BeginTime = begin };
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.85, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(d), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        Ripple.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Soft light along the top edge that follows the time of day.</summary>
    private void ApplyAmbience()
    {
        var dur = TimeSpan.FromSeconds(2);
        // a skin brings its own finish: no time-of-day tint on top of it
        if (!_s.Ambience || _skinSpec != null) { AmbienceGlow.BeginAnimation(OpacityProperty, new DoubleAnimation(0, dur)); return; }
        var t = Ambience.At(DateTime.Now);
        var c = Color.FromArgb(0x48, (byte)(t.Argb >> 16), (byte)(t.Argb >> 8), (byte)t.Argb);
        AmbA.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(c, dur));
        AmbB.Color = Color.FromArgb(0, c.R, c.G, c.B);
        AmbienceGlow.BeginAnimation(OpacityProperty, new DoubleAnimation(1, dur));
    }

    /// <summary>Microphone (orange) / camera (green) in use: dots stay in the pill for as long as the device is used, like the phone.</summary>
    public void SetPrivacy(bool mic, bool cam, string micApp, string camApp)
    {
        if (mic == _privMic && cam == _privCam) return;
        _privMic = mic; _privCam = cam;
        MicDot.Visibility = mic ? Visibility.Visible : Visibility.Collapsed;
        CamDot.Visibility = cam ? Visibility.Visible : Visibility.Collapsed;
        PrivCap.ToolTip = string.Join("\n", new[] { cam ? "Camera: " + camApp : "", mic ? "Microphone: " + micApp : "" }.Where(x => x.Length > 0));
        foreach (var dot in new[] { MicDot, CamDot })
            Loop(dot == MicDot ? "mic" : "cam", dot, OpacityProperty, _effectsReduced ? null : new DoubleAnimation(1, 0.55, TimeSpan.FromSeconds(1.4)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() }, 20, dot);
        RefreshChips();
    }

    /// <summary>Second live activity (match score, timer, Discord speaker...) as a bubble that splits off beside the resting island.</summary>
    public void SetBubble(LiveActivity? a, ImageSource? image, Action? click)
    {
        _bubbleClick = click;
        bool same = a != null && _bubble != null && a.Id == _bubble.Id;
        _bubble = a;
        if (a != null)
        {
            var c = Color.FromRgb((byte)(a.Argb >> 16), (byte)(a.Argb >> 8), (byte)a.Argb);
            BubbleText.Text = a.Text;
            BubbleGlyph.Text = image == null ? a.Glyph : "";
            // crests sit whole on a light disc (dark crests stay visible); avatars and artwork fill the circle
            bool crest = image != null && a.Opens == IslandKind.Football;
            BubbleCrest.Source = crest ? image : null;
            BubbleCrest.Visibility = crest ? Visibility.Visible : Visibility.Collapsed;
            if (crest) BubbleDisc.Fill = new SolidColorBrush(Color.FromArgb(0xF5, 0xFF, 0xFF, 0xFF));
            else if (image != null) { var ib = new ImageBrush(image) { Stretch = Stretch.UniformToFill }; ib.Freeze(); BubbleDisc.Fill = ib; }
            else BubbleDisc.Fill = new SolidColorBrush(Color.FromArgb(0x38, c.R, c.G, c.B));
            BubbleRing.Stroke = new SolidColorBrush(c);
            BubbleRing.Data = a.Progress >= 0 ? RingGeometry(Math.Clamp(a.Progress, 0, 1)) : null;
            Bubble.BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, c.R, c.G, c.B));
            Loop("bubble", BubbleDisc, OpacityProperty, a.Pulse && !_effectsReduced ? new DoubleAnimation(1, 0.6, TimeSpan.FromSeconds(0.9)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever } : null, 20, Bubble);
        }
        if (!same) UpdateBubbleVisibility();
    }

    // ------------------------------------------------------------------ endless ambient motion
    // The neon ring, the aurora drift and the breathing dots never stop by themselves. On a transparent (layered) window every frame is
    // copied to the screen by the CPU, so they run at a low frame rate (they move slowly: 20-30 fps looks the same) and only while what
    // they animate is actually on screen. The window hidden (a fullscreen game) or the bubble tucked away = no frames at all.
    private readonly Dictionary<string, (IAnimatable Target, DependencyProperty Prop, AnimationTimeline Anim, UIElement? Owner)> _loops = new();
    private readonly HashSet<UIElement> _loopOwners = new();

    /// <summary>Runs an endless animation in a named slot; a new one in the same slot (or null) stops the old one first.</summary>
    private void Loop(string slot, IAnimatable target, DependencyProperty prop, AnimationTimeline? anim, int fps = 24, UIElement? owner = null)
    {
        if (_loops.Remove(slot, out var old)) old.Target.BeginAnimation(old.Prop, null);
        if (anim == null) { target.BeginAnimation(prop, null); return; }
        Timeline.SetDesiredFrameRate(anim, fps);
        _loops[slot] = (target, prop, anim, owner);
        if (owner != null && _loopOwners.Add(owner)) owner.IsVisibleChanged += (_, _) => RunLoops();
        target.BeginAnimation(prop, IsVisible && (owner?.IsVisible ?? true) ? anim : null);
    }

    private void RunLoops()
    {
        foreach (var l in _loops.Values)
        {
            bool run = IsVisible && (l.Owner?.IsVisible ?? true);
            l.Target.BeginAnimation(l.Prop, run ? l.Anim : null);
        }
    }

    // ------------------------------------------------------------------ card colour
    private static Color C(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    private static readonly Dictionary<uint, (Brush Tile, Brush Edge, Brush Glyph, Brush Glow)> CardPaint = new();

    /// <summary>The card in its colour: a tinted icon tile with a hairline edge, the glyph in a light shade of it, and a soft light behind the
    /// tile. Brushes are frozen and kept per colour.</summary>
    private void PaintCard(IslandRequest r, bool pictureTile)
    {
        uint k = r.Tint is { } t ? 0xFF000000u | ((uint)t.R << 16) | ((uint)t.G << 8) | t.B : CardColors.For(r.Kind);
        if (k == 0) k = 0xFF000000u | ((uint)_accent.Color.R << 16) | ((uint)_accent.Color.G << 8) | _accent.Color.B;
        if (r.Warn) k = (k & 0x00FFFFFFu) | 0xFE000000u;            // a critical card (a flat battery): a stronger wash of its colour behind the tile
        bool strong = (k >> 24) == 0xFE;
        if (!CardPaint.TryGetValue(k, out var p))
        {
            var c = C(k);
            var tile = new LinearGradientBrush(Color.FromArgb(0x4D, c.R, c.G, c.B), Color.FromArgb(0x1A, c.R, c.G, c.B), new Point(0, 0), new Point(1, 1));
            var edge = new SolidColorBrush(Color.FromArgb(0x38, c.R, c.G, c.B));
            var glyph = new SolidColorBrush(C(CardColors.Light(k, 0.35)));
            var glow = new RadialGradientBrush(new GradientStopCollection { new(Color.FromArgb(strong ? (byte)0x6A : (byte)0x30, c.R, c.G, c.B), 0), new(Color.FromArgb(strong ? (byte)0x2E : (byte)0x10, c.R, c.G, c.B), 0.5), new(Color.FromArgb(0, c.R, c.G, c.B), 1) })
                { Center = new Point(0.1, 0.3), GradientOrigin = new Point(0.1, 0.3), RadiusX = strong ? 0.8 : 0.5, RadiusY = 1.25 };
            foreach (var f in new Freezable[] { tile, edge, glyph, glow }) f.Freeze();
            p = (tile, edge, glyph, glow);
            if (CardPaint.Count > 64) CardPaint.Clear();
            CardPaint[k] = p;
        }
        WidgetTile.Background = p.Tile;
        WidgetTile.BorderBrush = p.Edge; WidgetTile.BorderThickness = new Thickness(1);
        WidgetGlyph.Foreground = pictureTile ? Brushes.White : p.Glyph;
        CardGlow.Fill = p.Glow;
    }

    private static Geometry RingGeometry(double frac)
    {
        var c = new Point(11, 11); double r = 9.8;
        if (frac >= 0.999) return new EllipseGeometry(c, r, r);
        double a0 = -Math.PI / 2, a1 = a0 + Math.PI * 2 * frac;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(c.X + r * Math.Cos(a0), c.Y + r * Math.Sin(a0)), false, false);
            ctx.ArcTo(new Point(c.X + r * Math.Cos(a1), c.Y + r * Math.Sin(a1)), new Size(r, r), 0, frac > 0.5, SweepDirection.Clockwise, true, true);
        }
        g.Freeze();
        return g;
    }

    /// <summary>The bubble only lives beside the resting island; it splits off from the pill's edge and melts back into it.</summary>
    private void UpdateBubbleVisibility()
    {
        bool show = _bubble != null && _s.LiveBubble && _mode == IslandMode.Compact && IsVisible
            && !(_splitShown && Pill.ActualWidth + MatchIsland.ActualWidth + 2 * SplitGap + 96 > CanvasW);
        if (show == _bubbleShown) return;
        _bubbleShown = show;
        var d = TimeSpan.FromMilliseconds((show ? 520 : 260) / Speed);
        if (show)
        {
            Bubble.Visibility = Visibility.Visible;
            Bubble.UpdateLayout(); PlaceBubble();
            double from = _bubbleBaseX + (_bubbleBaseX < 0 ? 30 : -30);
            BubbleMove.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, _bubbleBaseX, d) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 } });
            BubbleScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.35, 1, d) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 } });
            BubbleScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.35, 1, d) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 } });
            Bubble.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        }
        else
        {
            var fade = new DoubleAnimation(0, d);
            fade.Completed += (_, _) => { if (!_bubbleShown) Bubble.Visibility = Visibility.Collapsed; };
            BubbleScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.5, d));
            BubbleScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.5, d));
            Bubble.BeginAnimation(OpacityProperty, fade);
        }
        PlaceSplit();
    }

    private void PlaceBubble()
    {
        int hz = IslandPlacement.Horizontal(_s.EffectivePosition);
        double gap = 8, pw = Pill.ActualWidth > 0 ? Pill.ActualWidth : Pill.Width, bw = Bubble.ActualWidth;
        double split = _splitShown ? MatchIsland.ActualWidth + gap : 0;
        _bubbleBaseX = hz > 0 ? -(pw + gap + split) : hz < 0 ? pw + gap + split : pw / 2 + gap + split + bw / 2;
        if (BubbleMove.HasAnimatedProperties) { BubbleMove.BeginAnimation(TranslateTransform.XProperty, null); }
        BubbleMove.X = _bubbleBaseX;
    }

    /// <summary>One card replaces another: the old content fades out, the island morphs to the new size, the new content fades in.</summary>
    private void SwapWidget(IslandRequest r)
    {
        int token = ++_swapToken;
        var outAnim = new DoubleAnimation(0, TimeSpan.FromMilliseconds(110 / Speed)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
        outAnim.Completed += (_, _) =>
        {
            if (token != _swapToken) return;
            _widgetExpanded = false; UpdateWidget(r); Transition(IslandMode.Widget); PlayContentEntrance();
            WidgetPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220 / Speed)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        };
        WidgetPanel.BeginAnimation(OpacityProperty, outAnim);
    }

    public void PresentMedia() { EndMorph(); Transition(IslandMode.Media); }
    public void Collapse() { EndMorph(); Transition(IslandMode.Compact); }

    /// <summary>Open cards at the chosen size (small by default): the content scales and the pill follows. The resting pill keeps its size.</summary>
    public static double CardScaleFor(int setting) => setting switch { 1 => 1.0, 2 => 1.1, _ => 0.88 };
    private double CardK => CardScaleFor(_s.CardSize);

    private Size PillSize(IslandMode m)
    {
        var s = BasePillSize(m);
        return m == IslandMode.Compact ? s : new Size(Math.Round(s.Width * CardK), Math.Round(s.Height * CardK));
    }

    private void ApplyCardScale()
    {
        foreach (var (mode, panel) in _panels)
            panel.LayoutTransform = mode == IslandMode.Compact || Math.Abs(CardK - 1) < 0.001 ? Transform.Identity : new ScaleTransform(CardK, CardK);
    }

    private Size BasePillSize(IslandMode m) => m switch
    {
        IslandMode.Media => new Size(420, OpenMediaHeight),
        IslandMode.Volume => new Size(300, 76),
        IslandMode.Notice => new Size(360, _noticeH),
        IslandMode.Widget => new Size(_widgetW, _widgetH),
        IslandMode.Glance => _glanceSize,
        IslandMode.Control => new Size(ControlCenterView.W, ControlCenterView.H),
        _ => CompactSize()
    };

    private Size CompactSize()
    {
        var c = IslandLayout.Compact(_info.HasSession, _chipsVisible ? _chipsW : 0);
        if (CoverOn) return new Size(_chipsVisible ? Math.Clamp(Math.Ceiling(_chipsW + 160), 186, 300) : 186, 30);
        if (_skinSpec != null && _info.HasSession) return new Size(_chipsVisible ? Math.Ceiling(_chipsW + 146) : 176, 30);
        if (TvOn && !SplitWanted && _chipsVisible) return new Size(Math.Min(400, Math.Max(c.Width, Math.Ceiling(_chipsW + 2 * IslandLayout.SidePad))), 30);
        return new Size(c.Width, SplitWanted ? 30 : c.Height);
    }

    private void Transition(IslandMode m)
    {
        var target = PillSize(m);
        if (m == _mode && target == _lastTarget) { UpdateTopBar(); ReportWidget(); return; }          // a card of the same size takes the place of the last: its colour too
        bool modeChanged = m != _mode;
        var before = _mode;
        _mode = m; _lastTarget = target;
        if (modeChanged) { RefreshUpNext(); DockFollow(m); }
        UpdateTopBar();
        if (modeChanged && m == IslandMode.Media && before == IslandMode.Compact) MorphArtIn();
        if (modeChanged && m == IslandMode.Compact && before == IslandMode.Media) MorphArtOut();
        if (modeChanged) RefreshTint();
        if (modeChanged) ShowPanel(m);
        if (modeChanged) UpdateTwinkle();

        if (modeChanged) { _swapToken++; ApplyPillChrome(m == IslandMode.Compact); if (m != IslandMode.Compact) ShowEyes(false); }
        if (modeChanged && m != IslandMode.Compact && target.Width * target.Height > Pill.ActualWidth * Pill.ActualHeight + 1) PlayShimmer();
        if (modeChanged && m != IslandMode.Compact && PendingOccasion != Occasion.None && !_effectsReduced)
        {
            // the first card of the day carries the occasion's moment
            var o = PendingOccasion; PendingOccasion = Occasion.None;
            OccFx.Play(o); OccasionPlayed?.Invoke(o);
        }
        AnimatePill(target, () => { });
        UpdateIdleVisibility();
        UpdateTimers();
        ReportWidget();
        UpdateSplit();
        UpdateBubbleVisibility();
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
    /// <summary>The key of the card on show ("" when none).</summary>
    public string ShowingKey => _mode == IslandMode.Widget ? _widgetReq?.Key ?? "" : "";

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
        NetSparkHost.Visibility = Visibility.Collapsed;          // only the network card draws it (below)
        if (r.Garden != null || r.Link != null) { UpdateArt(r); return; }
        ArtHost.Visibility = Visibility.Collapsed; ArtHost.Content = null;
        if (r.Check != null) { UpdateCheck(r); return; }
        CheckHost.Visibility = Visibility.Collapsed; CheckHost.Content = null;
        if (r.Voice != null || r.Summary != null) { UpdateActivity(r); return; }
        ActBoard.SetVoice(null, true); ActBoard.Visibility = Visibility.Collapsed;
        if (r.Match != null) { UpdateMatch(r); return; }
        Board.Set(null, false, true);
        Board.Visibility = Visibility.Collapsed; MatchBtns.Visibility = Visibility.Collapsed; WidgetContent.Visibility = Visibility.Visible;
        // the line along the top follows the card's colour when the card changes while it is up (a battery going from green to red)
        var top = r.Tint ?? (CardColors.For(r.Kind) is var tk and not 0 ? C(tk) : _accent.Color);
        if (top != _topColor) { _topColor = top; UpdateTopBar(); }
        bool dual = r.Speeds != null;
        bool spark = r.Spark is { Length: >= 3 };
        _widgetW = IslandLayout.WidgetWidth(dual ? "" : r.Title, r.Subtitle, r.Action1, r.Expandable ? "Collapse" : r.Action2, dual, spark);
        WidgetPanel.Width = _widgetW;
        NetSparkHost.Visibility = spark ? Visibility.Visible : Visibility.Collapsed;
        // the line of text stops short of the small line (and sits at the left: a stretched, narrower text would sit in the middle)
        WidgetSub.MaxWidth = spark ? Math.Max(90, _widgetW - 170) : double.PositiveInfinity;
        WidgetSub.HorizontalAlignment = spark ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        if (spark) DrawSpark(r.Spark!);
        WidgetTitle.Visibility = dual ? Visibility.Collapsed : Visibility.Visible;
        WidgetDual.Visibility = dual ? Visibility.Visible : Visibility.Collapsed;
        if (dual) { DualDownVal.Text = r.Speeds!.DownValue; DualDownUnit.Text = r.Speeds.DownUnit; DualUpVal.Text = r.Speeds.UpValue; DualUpUnit.Text = r.Speeds.UpUnit; }
        WidgetGlyph.FontFamily = new FontFamily(r.EmojiGlyph ? "Segoe UI Symbol" : "Segoe Fluent Icons, Segoe MDL2 Assets");
        WidgetGlyph.FontSize = r.EmojiGlyph ? 24 : 20;
        WidgetGlyph.Text = r.Glyph;
        var colored = r.IconKey.StartsWith("app:", StringComparison.Ordinal) ? AppIcons.Get(r.IconKey[4..])
            : r.IconKey.Length > 0 ? WeatherIcons.Get(r.IconKey) : null;   // coloured vector icon (weather) or the app's own icon replaces the glyph text
        WidgetIcon.Source = colored;
        WidgetIcon.Visibility = colored != null ? Visibility.Visible : Visibility.Collapsed;
        WidgetGlyph.Visibility = colored != null ? Visibility.Collapsed : Visibility.Visible;
        // live animations: background layer for every kind, the tile picture replaces glyph / icon
        CardFxBack.Set(r.Fx, _effectsReduced);
        bool tileFx = CardFx.DrawsTile(r.Fx);
        TileFx.Set(tileFx ? r.Fx : null, _effectsReduced);
        if (tileFx) { WidgetGlyph.Visibility = Visibility.Collapsed; WidgetIcon.Visibility = Visibility.Collapsed; }
        PaintCard(r, colored != null || tileFx);
        StatBlock.Set(WidgetTitle, r.Title, _s.HighlightText && StatBlock.IsStatTitle(r.Kind));
        WidgetTile.Cursor = r.Kind == IslandKind.Shelf && DragOutProvider?.Invoke(IslandKind.Shelf) != null ? Cursors.SizeAll : null;
        WidgetTile.ToolTip = WidgetTile.Cursor != null ? "Drag out to drop the files anywhere" : null;
        StatBlock.Set(WidgetSub, r.Subtitle, _s.HighlightText && StatBlock.IsStatSub(r.Kind));
        WidgetSub.Visibility = string.IsNullOrEmpty(r.Subtitle) ? Visibility.Collapsed : Visibility.Visible;

        bool hasBody = !string.IsNullOrEmpty(r.Body);
        WidgetBody.Visibility = hasBody ? Visibility.Visible : Visibility.Collapsed;
        WidgetBody.Text = r.Body;
        WidgetBody.MaxHeight = r.Tall ? 228 : _widgetExpanded ? 150 : 34;
        // Arabic reads from the right: the words, not the whole card
        var flow = r.Rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        WidgetTitle.FlowDirection = WidgetSub.FlowDirection = flow;
        // An Arabic line reads from the right even in a card that isn't. The notification history is the exception: every line there
        // starts with its time, and one Arabic message used to turn the whole list around and scramble the English lines.
        WidgetBody.FlowDirection = r.Rtl || (r.Kind != IslandKind.History && HasArabic(r.Body)) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        if (r.Tall) { _widgetW = Math.Max(_widgetW, 460); WidgetPanel.Width = _widgetW; }

        bool hasBar = r.Progress >= 0;
        WidgetBarHost.Visibility = hasBar ? Visibility.Visible : Visibility.Collapsed;
        if (hasBar)
        {
            var c = r.Tint ?? (CardColors.For(r.Kind) is var kc and not 0 ? C(kc) : _accent.Color);
            if (_barBrush.Color != c) _barBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(c, TimeSpan.FromMilliseconds(300)));
            double fill = Math.Clamp(r.Progress, 0, 1) * Math.Max(0, double.IsFinite(_widgetW) ? _widgetW - 32 : 0);
            DoubleAnimation Glide(double to) => new(to, TimeSpan.FromMilliseconds(300 / Speed)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            WidgetBarFill.BeginAnimation(WidthProperty, Glide(fill));
            // the battery's bar: a glowing cap on its end, and after it a warning mark when the charge is critical (both ride along with the fill)
            bool battery = r.Kind == IslandKind.Battery;
            WidgetBarCap.Visibility = battery && r.Progress > 0.01 ? Visibility.Visible : Visibility.Collapsed;
            WidgetBarWarn.Visibility = battery && r.Warn ? Visibility.Visible : Visibility.Collapsed;
            if (battery)
            {
                WidgetBarCap.BeginAnimation(Canvas.LeftProperty, Glide(fill - 4.5));
                WidgetBarWarn.BeginAnimation(Canvas.LeftProperty, Glide(fill + 8));
                if (c != _capGlow)
                {
                    _capGlow = c;
                    WidgetBarCap.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = c, BlurRadius = 9, ShadowDepth = 0, Opacity = 0.95 };
                }
            }
        }

        WidgetBtn1.Visibility = string.IsNullOrEmpty(r.Action1) ? Visibility.Collapsed : Visibility.Visible;
        WidgetBtn1.Content = r.Action1;
        string a2 = r.Expandable ? (_widgetExpanded ? "Collapse" : "Expand") : r.Action2;
        WidgetBtn2.Visibility = string.IsNullOrEmpty(a2) ? Visibility.Collapsed : Visibility.Visible;
        WidgetBtn2.Content = a2;

        double h = 68 + (hasBar ? 14 : 0);
        if (hasBody && r.Tall) { WidgetBody.Measure(new Size(_widgetW - 34, 228)); h += Math.Min(228, WidgetBody.DesiredSize.Height) + 10; }
        else if (hasBody) h += (_widgetExpanded ? Math.Min(150, 18 * Math.Max(2, WidgetCards.BodyLines(r.Body))) : 34) + 8;
        // the rain map under the text: a wider card, 160 px taller
        RainMapView.Map = r.Rain;
        RainMapView.Visibility = r.Rain != null ? Visibility.Visible : Visibility.Collapsed;
        if (r.Rain != null) { h += 160; _widgetW = Math.Max(_widgetW, 420); WidgetPanel.Width = _widgetW; }
        // the iftar cannon sits under the text the same way
        CannonArt.Show = r.Cannon;
        CannonArt.Visibility = r.Cannon != null ? Visibility.Visible : Visibility.Collapsed;
        if (r.Cannon != null) { h += 114; _widgetW = Math.Max(_widgetW, 380); WidgetPanel.Width = _widgetW; }
        _widgetH = Math.Min(h, r.Rain != null || r.Cannon != null ? 420 : r.Tall ? 340 : 250);
        WidgetPanel.Height = _widgetH;
    }

    /// <summary>The network card's small line: the last download speeds, left (oldest) to right (now), over a soft fill.</summary>
    private void DrawSpark(double[] v)
    {
        const double w = 76, h = 20;
        int n = v.Length;
        double top = Math.Max(v.Max(), 256 * 1024);                 // a quiet connection stays a low line instead of jumping to the top
        var pts = new List<Point>(n);
        for (int i = 0; i < n; i++) pts.Add(new Point(w * i / (n - 1), h - 1.5 - (h - 3) * Math.Clamp(v[i] / top, 0, 1)));
        var line = new StreamGeometry();
        using (var ctx = line.Open()) { ctx.BeginFigure(pts[0], false, false); ctx.PolyLineTo(pts.GetRange(1, n - 1), true, true); }
        var area = new StreamGeometry();
        using (var ctx = area.Open()) { ctx.BeginFigure(new Point(0, h), true, true); ctx.PolyLineTo(pts, false, true); ctx.LineTo(new Point(w, h), false, false); }
        line.Freeze(); area.Freeze();
        NetSparkLine.Data = line; NetSparkFill.Data = area;
    }

    /// <summary>Broadcast-style football card: the board draws everything, real buttons sit on top (Table / Expand / Line-ups).</summary>
    private void UpdateMatch(IslandRequest r)
    {
        var v = r.Match!;
        WidgetContent.Visibility = Visibility.Collapsed; CardGlow.Fill = null;
        var (w, h) = MatchViewLayout.Size(v, _widgetExpanded);
        _widgetW = w; _widgetH = h;
        WidgetPanel.Width = w; WidgetPanel.Height = h;
        Board.Width = w; Board.Height = h;
        // the board draws its own live dots and goal celebration
        CardFxBack.Set(r.Fx is { } fx ? fx with { Live = false, Kind = fx.Kind == FxKind.Goal ? FxKind.Football : fx.Kind } : null, Calm(r));
        TileFx.Set(null, true);
        Board.Set(v, _widgetExpanded, Calm(r));
        LoadMatchImages(v);
        double replayOver = -1;
        if (Board.DrawingLandsIn > 0 && v.Move is { } move)
        {
            double starts = Math.Max(0, Board.DrawingLandsIn - GoalStage.HitAt(move));
            FlashVeinsWhenItLands(r.Key, v, Board.DrawingLandsIn);
            GoalDrawingStarts?.Invoke(move, starts);
            replayOver = starts + GoalStage.OverviewAt(move);
        }
        string a2 = r.Expandable ? (_widgetExpanded ? "Collapse" : v.Kind == MatchViewKind.Prematch ? "Line-ups" : v.Kind == MatchViewKind.Live ? "More" : "Expand") : r.Action2;
        MatchBtn1.Content = r.Action1; MatchBtn1.Visibility = string.IsNullOrEmpty(r.Action1) ? Visibility.Collapsed : Visibility.Visible;
        MatchBtn2.Content = a2; MatchBtn2.Visibility = string.IsNullOrEmpty(a2) ? Visibility.Collapsed : Visibility.Visible;
        bool any = MatchBtn1.Visibility == Visibility.Visible || MatchBtn2.Visibility == Visibility.Visible;
        MatchBtns.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        // pre-match: the button sits between the two formations; scoreboard: top right of the header
        MatchBtns.HorizontalAlignment = v.Kind == MatchViewKind.Prematch ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        // a goal replay: its button sits in the top corner of the pitch, clear of the score
        MatchBtns.Margin = v.Kind == MatchViewKind.Prematch ? new Thickness(0, 96, 0, 0)
            : v is { Kind: MatchViewKind.Goal, Move: not null } ? new Thickness(0, 132, 20, 0) : new Thickness(0, 10, 14, 0);
        if (replayOver > 0 && any) HoldButtons(replayOver);
    }

    private DispatcherTimer? _holdBtns;
    /// <summary>The Replay button waits until the replay is over, so it doesn't sit on the pitch while the move plays.</summary>
    private void HoldButtons(double seconds)
    {
        _holdBtns?.Stop();
        MatchBtns.Visibility = Visibility.Hidden;
        _holdBtns = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _holdBtns.Tick += (s, _) => { ((DispatcherTimer)s!).Stop(); if (MatchBtns.Visibility == Visibility.Hidden) MatchBtns.Visibility = Visibility.Visible; };
        _holdBtns.Start();
    }

    /// <summary>A check-up card: a ring, a row per thing that needs you, and what's fine.</summary>
    private void UpdateCheck(IslandRequest r)
    {
        ActBoard.SetVoice(null, true); ActBoard.Visibility = Visibility.Collapsed;
        Board.Set(null, false, true); Board.Visibility = Visibility.Collapsed; MatchBtns.Visibility = Visibility.Collapsed; WidgetContent.Visibility = Visibility.Collapsed;
        CardFxBack.Set(null, true); TileFx.Set(null, true); CardGlow.Fill = null;
        RainMapView.Map = null; RainMapView.Visibility = Visibility.Collapsed;
        CannonArt.Show = null;
        var view = new CheckupView(r.Check!, OpenFix, r.Action1, r.OnAction1 == null ? null : Action1Click, entrance: !_effectsReduced);
        CheckHost.Content = view;
        CheckHost.Visibility = Visibility.Visible;
        _widgetW = 470; WidgetPanel.Width = _widgetW;
        view.Measure(new Size(_widgetW - 28, double.PositiveInfinity));
        _widgetH = Math.Min(392, Math.Ceiling(view.DesiredSize.Height) + 24); WidgetPanel.Height = _widgetH;       // four rows and a button need more than 360
    }

    /// <summary>A card drawn whole by its own view (the focus garden, the link check), with its own buttons.</summary>
    private void UpdateArt(IslandRequest r)
    {
        ActBoard.SetVoice(null, true); ActBoard.Visibility = Visibility.Collapsed;
        Board.Set(null, false, true); Board.Visibility = Visibility.Collapsed; MatchBtns.Visibility = Visibility.Collapsed; WidgetContent.Visibility = Visibility.Collapsed;
        CheckHost.Visibility = Visibility.Collapsed; CheckHost.Content = null;
        CardFxBack.Set(null, true); TileFx.Set(null, true); CardGlow.Fill = null;
        RainMapView.Map = null; RainMapView.Visibility = Visibility.Collapsed; CannonArt.Show = null;
        if (r.Tint is { } tint) { _topColor = tint; UpdateTopBar(); }        // an answer can change the card's colour while it is up
        FrameworkElement view = r.Garden != null
            ? new GardenCardView(r.Garden, r.Title, r.Action1, Action1Click, animate: !_effectsReduced)
            : new LinkCardView(r.Link!, r.Action1, r.OnAction1 == null ? null : Action1Click, r.Action2, Action2Click);
        ArtHost.Content = view;
        ArtHost.Visibility = Visibility.Visible;
        _widgetW = 440; WidgetPanel.Width = _widgetW;
        view.Measure(new Size(_widgetW, double.PositiveInfinity));
        _widgetH = Math.Ceiling(view.DesiredSize.Height); WidgetPanel.Height = _widgetH;
    }

    private static void OpenFix(string what)
    {
        try
        {
            var psi = what.StartsWith("shell:", StringComparison.Ordinal) ? new System.Diagnostics.ProcessStartInfo("explorer.exe", what)
                : new System.Diagnostics.ProcessStartInfo(what) { UseShellExecute = true };
            System.Diagnostics.Process.Start(psi);
        }
        catch (Exception ex) { Logger.Info("Open fix: " + ex.GetType().Name); }
    }

    /// <summary>The drawn ball hits the net: the veins light up once more in the scoring side's colour, if that card is still on show.</summary>
    private void FlashVeinsWhenItLands(string key, MatchView v, double seconds)
    {
        bool lively = ReducedOnlyForIdle;
        if (v is not { Goal: { } goal, Match: { } m }) return;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (ShowingKey == key) PulseVeins(Argb(VeinGlowPlan.GoalArgb(goal.ForHome ? m.HomeArgb : m.AwayArgb)), VeinPulse.Goal, lively);
        };
        timer.Start();
    }

    /// <summary>The goal replay again from the start; -1 when there is nothing to replay.</summary>
    public double ReplayDrawing()
    {
        if (_mode != IslandMode.Widget || _widgetReq is not { Match: { Move: { } move } v } r) return -1;
        double lands = Board.RestartDrawing();
        if (lands > 0) { FlashVeinsWhenItLands(r.Key, v, lands); GoalDrawingStarts?.Invoke(move, 0.05); HoldButtons(0.05 + GoalStage.OverviewAt(move)); }
        return lands;
    }

    /// <summary>Discord voice room / evening recap: drawn board plus real buttons (Mute / Deafen).</summary>
    private void UpdateActivity(IslandRequest r)
    {
        WidgetContent.Visibility = Visibility.Collapsed; CardGlow.Fill = null;
        Board.Set(null, false, true); Board.Visibility = Visibility.Collapsed;
        var (w, h) = ActivityBoard.SizeFor(r.Voice, r.Summary);
        _widgetW = w; _widgetH = h;
        WidgetPanel.Width = w; WidgetPanel.Height = h;
        ActBoard.Width = w; ActBoard.Height = h;
        CardFxBack.Set(null, true); TileFx.Set(null, true);
        if (r.Voice != null)
        {
            ActBoard.SetVoice(r.Voice, _effectsReduced);
            foreach (var m in r.Voice.Members)
            {
                if (ActBoard.HasAvatar(m.Id) || m.AvatarUrl.Length == 0) continue;
                var id = m.Id;
                async void Load() { try { if (await FootballImages.ImageAsync(m.AvatarUrl, 64) is { } img) ActBoard.SetAvatar(id, img); } catch { } }
                Load();
            }
        }
        else ActBoard.SetSummary(r.Summary, _effectsReduced);
        MatchBtn1.Content = r.Action1; MatchBtn1.Visibility = string.IsNullOrEmpty(r.Action1) ? Visibility.Collapsed : Visibility.Visible;
        MatchBtn2.Content = r.Action2; MatchBtn2.Visibility = string.IsNullOrEmpty(r.Action2) ? Visibility.Collapsed : Visibility.Visible;
        MatchBtns.Visibility = MatchBtn1.Visibility == Visibility.Visible || MatchBtn2.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        MatchBtns.HorizontalAlignment = HorizontalAlignment.Right; MatchBtns.Margin = new Thickness(0, 10, 14, 0);
    }

    /// <summary>Crests and the scorer's photo arrive asynchronously; a newer card cancels older results.</summary>
    private void LoadMatchImages(MatchView v)
    {
        if (v.Kind == MatchViewKind.Table && v.Table != null)
        {
            foreach (var r in v.Table)
            {
                if (r.TeamId.Length == 0 || Board.HasTeamLogo(r.TeamId)) continue;
                string tid = r.TeamId;
                async void LoadCrest() { try { if (await FootballImages.LogoAsync(tid) is { } img) Board.SetTeamLogo(tid, img); } catch { } }
                LoadCrest();
            }
            return;
        }
        var m = v.Match; if (m == null) return;
        // same identity as the board's own reset key, so every card that resets the board also reloads its pictures
        string key = $"{v.Kind}|{v.Tag}|{m.Id}|{m.HomeScore}-{m.AwayScore}|{v.League.Id}|{v.Rows.Count}|{v.Goal?.Scorer}|{m.HomeId}|{m.AwayId}";
        if (key == _imgKey && Board.HomeLogo != null) return;      // a board cleared by another card in between has lost its pictures: load them again
        _imgKey = key;
        if (v.Kind == MatchViewKind.Board)
        {
            foreach (var id in v.Rows.Take(MatchViewLayout.BoardMaxRows).SelectMany(r => new[] { r.HomeId, r.AwayId }).Distinct())
            {
                if (id.Length == 0 || Board.HasTeamLogo(id)) continue;
                string tid = id;
                Apply(FootballImages.LogoAsync(tid), b => Board.SetTeamLogo(tid, b));
            }
            return;
        }
        async void Apply(System.Threading.Tasks.Task<BitmapSource?> t, Action<BitmapSource> set)
        {
            try { var b = await t; if (b != null && key == _imgKey) set(b); }
            catch (Exception ex) { Logger.Info("Match image failed: " + ex.GetType().Name); }
        }
        Apply(FootballImages.LogoAsync(m.HomeId), b => Board.HomeLogo = b);
        Apply(FootballImages.LogoAsync(m.AwayId), b => Board.AwayLogo = b);
        // no photo search while the scorer is unknown (the card then shows the team's name, not a player's)
        if (v.Kind == MatchViewKind.Goal && v.Goal != null && _s.FootballPhotos && v.Goal.Scorer != m.Home && v.Goal.Scorer != m.Away) Apply(FootballImages.PlayerAsync(v.Goal, m), b => Board.Photo = b);
    }

    private static string Strip(string s) => new string(s.Where(c => !char.IsDigit(c)).ToArray());

    /// <summary>Picture before the badge text (team crest, speaker's avatar); null hides it.</summary>
    public void SetCompactBadgeIcon(ImageSource? icon)
    {
        if (ReferenceEquals(BadgeIcon.Source, icon)) return;
        BadgeIcon.Source = icon;
        BadgeIconDisc.Visibility = icon == null ? Visibility.Collapsed : Visibility.Visible;
        RefreshChips();
    }

    /// <summary>Small text in the compact pill (focus countdown). null clears it.</summary>
    public void SetCompactBadge(string? text, bool dim = false)
    {
        string? old = _badge;
        bool clock = (text ?? "").Contains(':');
        // a new thing, or a changed score / label: pop it in (a ticking clock doesn't jump every second)
        if (!_effectsReduced && !string.IsNullOrEmpty(text) && text != old && (old == null || !clock || Strip(old) != Strip(text)))
        {
            var tr = new TranslateTransform(0, 7); CompactBadge.RenderTransform = tr;
            tr.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(7, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 } });
            CompactBadge.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
        }
        _badge = string.IsNullOrEmpty(text) ? null : text;
        CompactBadge.Text = _badge ?? "";
        CompactBadge.Opacity = dim ? 0.55 : 1;
        CompactBadge.Foreground = _skinText ?? _accent;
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

    /// <summary>The PC's mood in the resting island: a coloured dot and its word; with music playing only the dot (the word shows for a few
    /// seconds when the mood changes: <paramref name="flash"/>). Null removes it. A click on it asks for the card that says why.</summary>
    public void SetCompactMood(MoodChip? chip, bool flash = false)
    {
        if (flash && chip != null) { _moodFlashUntil = DateTime.UtcNow.AddSeconds(3.2); StartMoodFlashTimer(); }
        if (Equals(chip, _moodChip) && !flash) return;
        _moodChip = chip;
        RefreshChips();
        UpdateCornerLight();
        if (flash && chip != null) MoodRipple();
    }

    public event Action? MoodRequested;
    private DateTime _moodFlashUntil;
    private DispatcherTimer? _moodFlash;
    private bool _moodSession;

    private void ShowMood()
    {
        var c = _moodChip!;
        var brush = ChipBrush(c.Argb);
        bool word = !_info.HasSession || DateTime.UtcNow < _moodFlashUntil;
        MoodDot.Fill = brush; MoodHalo.Stroke = brush; MoodWord.Foreground = brush; MoodWord.Text = c.Word;
        MoodWord.Visibility = word ? Visibility.Visible : Visibility.Collapsed;
        // with its word the chip is a faint capsule of the mood's colour with a hairline; with only the dot it is just the orb
        uint rgb = c.Argb & 0x00FFFFFF;
        MoodCap.Background = word ? ChipBrush(rgb | 0x24000000) : Brushes.Transparent;
        MoodCap.BorderBrush = word ? ChipBrush(rgb | 0x58000000) : Brushes.Transparent;
        MoodCap.Padding = word ? new Thickness(5, 0, 8, 0) : new Thickness(2, 0, 2, 0);
    }

    /// <summary>The ring around the dot swells and fades once when the mood changes.</summary>
    private void MoodRipple()
    {
        if (_effectsReduced || MoodCap.Visibility != Visibility.Visible) return;
        var grow = new DoubleAnimation(1, 2.1, TimeSpan.FromMilliseconds(720)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
        MoodHaloScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow); MoodHaloScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        MoodHalo.BeginAnimation(OpacityProperty, new DoubleAnimation(0.95, 0, TimeSpan.FromMilliseconds(720)) { FillBehavior = FillBehavior.Stop });
    }

    private void StartMoodFlashTimer()
    {
        _moodFlash ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(3300) };
        _moodFlash.Stop();
        _moodFlash.Tick -= MoodFlashEnd; _moodFlash.Tick += MoodFlashEnd;
        _moodFlash.Start();
    }

    private void MoodFlashEnd(object? s, EventArgs e) { _moodFlash?.Stop(); if (_moodChip != null) RefreshChips(); }

    /// <summary>Live download / upload chip; null removes it.</summary>
    public void SetCompactNetwork(NetChip? chip)
    {
        if (Equals(chip, _netChip)) return;
        _netChip = chip;
        if (chip != null)
        {
            bool off = chip.Offline;
            bool dn = off || chip.Down.Length > 0, up = !off && chip.Up.Length > 0;
            NetDnArrow.Text = off ? "\u2715" : dn ? "\u2193" : ""; NetDnVal.Text = off ? " offline" : chip.Down;
            NetUpArrow.Text = up ? "\u2191" : ""; NetUpVal.Text = up ? chip.Up : "";
            NetGap.Text = dn && up ? (_cstyle == CompactStyle.Minimal ? " " : "  ") : "";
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
        bool priv = _privMic || _privCam;
        bool tv = TvOn, bugHere = tv && !SplitWanted;             // no music: the bug sits in the island itself
        bool b = _badge != null && !tv, bat = _batChip != null, net = _netChip != null, mood = _moodChip != null, any = b || bat || net || priv || bugHere || mood;
        MoodCap.Visibility = mood ? Visibility.Visible : Visibility.Collapsed;
        if (mood) ShowMood();
        PillBug.Visibility = bugHere ? Visibility.Visible : Visibility.Collapsed;
        PrivCap.Visibility = priv ? Visibility.Visible : Visibility.Collapsed;
        BadgeCap.Visibility = b ? Visibility.Visible : Visibility.Collapsed;
        BatCap.Visibility = bat ? Visibility.Visible : Visibility.Collapsed;
        NetCap.Visibility = net ? Visibility.Visible : Visibility.Collapsed;
        CompactChips.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        ChipPlate.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        double w = 0;
        if (any) { PillBug.InvalidateMeasure(); CompactChips.InvalidateMeasure(); CompactChips.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); w = Math.Max(0, CompactChips.DesiredSize.Width - CompactChips.Margin.Left - CompactChips.Margin.Right); }
        bool changed = any != _chipsVisible || Math.Abs(w - _chipsW) > 0.5;
        _chipsVisible = any; _chipsW = w;
        IdleDot.Visibility = any || (_info.HasSession && _s.ShowArtwork && _info.Art != null) || (_s.CalmLook && !_info.HasSession) ? Visibility.Collapsed : Visibility.Visible;
        UpdateSkinParts();
        if (changed) { Transition(_mode); UpdateIdleVisibility(); }
        UpdateSplit();
    }

    /// <summary>Fully rounded pill, or (docked to the top edge) flat top with rounded bottom like a notch.</summary>
    private void ApplyCorners()
    {
        if (MorphCorners()) return;
        double h = Pill.ActualHeight > 0 ? Pill.ActualHeight : 32;
        double r = Math.Min(h / 2, _mode is IslandMode.Compact or IslandMode.Glance ? 30 : Math.Max(14, _look.ExpandedCorner));
        Pill.CornerRadius = Docked ? new CornerRadius(0, 0, r, r) : new CornerRadius(r);
        double inner = Math.Max(0, r - 1.2);
        CoverPlate.CornerRadius = CoverShade.CornerRadius = Docked ? new CornerRadius(0, 0, inner, inner) : new CornerRadius(inner);
        ClipCover();
        double ir = Math.Max(0, r - 1);
        ShimmerBorder.CornerRadius = Docked ? new CornerRadius(0, 0, ir, ir) : new CornerRadius(ir);
        CardFxBack.Corner = ir;
        CardGlow.RadiusX = CardGlow.RadiusY = ir;
        CardTopBar.Margin = new Thickness(ir * 0.8 + 6, 1, ir * 0.8 + 6, 0);
        OccFx.Corner = ir;
        GlassLayer.CornerRadius = Docked ? new CornerRadius(0, 0, Math.Max(0, ir - 1), Math.Max(0, ir - 1)) : new CornerRadius(Math.Max(0, ir - 1));
        DimShade.CornerRadius = Docked ? new CornerRadius(0, 0, ir, ir) : new CornerRadius(ir);
        VeinGlow.CornerRadius = VeinBeat.CornerRadius = StarTwinkle.CornerRadius = Docked ? new CornerRadius(0, 0, ir, ir) : new CornerRadius(ir);
        SkyLayer.Corner = ir;
        AmbienceGlow.RadiusX = AmbienceGlow.RadiusY = BeatGlow.RadiusX = BeatGlow.RadiusY = ir;
        Backdrop.RadiusX = Backdrop.RadiusY = AmbientArt.RadiusX = AmbientArt.RadiusY = AmbientShade.RadiusX = AmbientShade.RadiusY = ir;
        UpdateInnerClip();
    }

    /// <summary>Every layer inside the pill is cut to the pill's own rounded shape (one border width in): a layer with square corners, like the
    /// glass sheen or the time-of-day light, no longer shows as a square past the curve, and the rim is the same all the way round.</summary>
    private void UpdateInnerClip()
    {
        if (Pill.Child is not FrameworkElement body) return;
        var bt = Pill.BorderThickness; var cr = Pill.CornerRadius;
        double w = Pill.ActualWidth - bt.Left - bt.Right, h = Pill.ActualHeight - bt.Top - bt.Bottom;
        if (w <= 1 || h <= 1) return;
        double tl = Math.Max(0, cr.TopLeft - bt.Left), tr = Math.Max(0, cr.TopRight - bt.Right), br = Math.Max(0, cr.BottomRight - bt.Right), bl = Math.Max(0, cr.BottomLeft - bt.Left);
        if (tl == tr && tr == br && br == bl)
        {
            if (body.Clip is RectangleGeometry rg && !rg.IsFrozen) { rg.Rect = new Rect(0, 0, w, h); rg.RadiusX = rg.RadiusY = tl; return; }
            body.Clip = new RectangleGeometry(new Rect(0, 0, w, h), tl, tl);
            return;
        }
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(tl, 0), true, true);
            c.LineTo(new Point(w - tr, 0), true, false);
            if (tr > 0) c.ArcTo(new Point(w, tr), new Size(tr, tr), 0, false, SweepDirection.Clockwise, true, false);
            c.LineTo(new Point(w, h - br), true, false);
            if (br > 0) c.ArcTo(new Point(w - br, h), new Size(br, br), 0, false, SweepDirection.Clockwise, true, false);
            c.LineTo(new Point(bl, h), true, false);
            if (bl > 0) c.ArcTo(new Point(0, h - bl), new Size(bl, bl), 0, false, SweepDirection.Clockwise, true, false);
            c.LineTo(new Point(0, tl), true, false);
            if (tl > 0) c.ArcTo(new Point(tl, 0), new Size(tl, tl), 0, false, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        body.Clip = g;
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

    /// <summary>Where the pill is on screen, in device-independent units (for the quick input box).</summary>
    public Rect PillScreenRect()
    {
        var src = PresentationSource.FromVisual(Pill);
        if (src?.CompositionTarget == null) return new Rect(SystemParameters.WorkArea.Right - 200, SystemParameters.WorkArea.Bottom - 50, 180, 34);
        var m = src.CompositionTarget.TransformFromDevice;
        var a = m.Transform(Pill.PointToScreen(new Point(0, 0)));
        var b = m.Transform(Pill.PointToScreen(new Point(Pill.ActualWidth, Pill.ActualHeight)));
        return new Rect(a, b);
    }

    /// <summary>The work area of the screen the island is on, in device-independent units (for the windows that open next to it).</summary>
    /// <summary>The work area of the island's screen in pixels, with that screen's scale (the edge ticker sits on it).</summary>
    public (int L, int T, int R, int B, double Scale) ScreenWorkPx()
    {
        var scr = PickScreen();
        var wa = scr.WorkingArea; var b = scr.Bounds;
        return (wa.Left, wa.Top, wa.Right, wa.Bottom, NativeMethods.MonitorScaleAt(b.Left + b.Width / 2, b.Top + 10));
    }

    public Rect WorkAreaDips()
    {
        var wa = System.Windows.Forms.Screen.FromHandle(_hwnd).WorkingArea;
        var src = PresentationSource.FromVisual(Pill);
        if (src?.CompositionTarget == null) return new Rect(wa.Left, wa.Top, wa.Width, wa.Height);
        var m = src.CompositionTarget.TransformFromDevice;
        return new Rect(m.Transform(new Point(wa.Left, wa.Top)), m.Transform(new Point(wa.Right, wa.Bottom)));
    }

    /// <summary>The window keeps one fixed canvas size (see <see cref="CanvasW"/>); only the pill inside it changes shape.</summary>
    private void ApplyWindow(double w, double h) { if (_winW == CanvasW && _winH == CanvasH) return; _winW = CanvasW; _winH = CanvasH; Reposition(); }

    private double Speed => Math.Clamp(_s.AnimationSpeed * (_effectsReduced ? AdaptivePolicy.ReducedSpeedFactor : 1.0), 0.3, 3.0);

    // ------------------------------------------------------------------ spring morph
    // The island's size follows a real spring (see SpringMotion): it keeps its momentum when a new card arrives mid-motion,
    // stretches a little past the new size and settles, like the phone. Frames run only while it moves.
    private double _sw = double.NaN, _sh, _vw, _vh;
    private Size _springTo;
    private (double Response, double Damping) _springP;
    private bool _springOn;
    private TimeSpan _springLast;

    private void AnimatePill(Size to, Action done)
    {
        if (double.IsNaN(_sw) || !_springOn) { _sw = double.IsNaN(Pill.Width) ? to.Width : Pill.Width; _sh = double.IsNaN(Pill.Height) ? to.Height : Pill.Height; if (!_springOn) { _vw = _vh = 0; } }
        bool grow = to.Width * to.Height >= _sw * _sh;
        var pers = Personality.For(_mode == IslandMode.Widget ? _widgetKind : null, _mode == IslandMode.Media, _mode is IslandMode.Notice or IslandMode.Glance);
        var p = !_effectsReduced && Personality.Spring(pers, grow) is { } ps ? ps : SpringMotion.For(_look.Entrance, grow, _effectsReduced);
        _springP = (p.Response / Speed, p.Damping);
        _springTo = to;
        Pill.BeginAnimation(WidthProperty, null); Pill.BeginAnimation(HeightProperty, null);
        if (!IsVisible) { _sw = to.Width; _sh = to.Height; _vw = _vh = 0; Pill.Width = to.Width; Pill.Height = to.Height; StopSpring(); done(); return; }
        if (!_springOn) { _springOn = true; _springLast = TimeSpan.Zero; CompositionTarget.Rendering += SpringFrame; }
        done();
    }

    private void SpringFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (_springLast != TimeSpan.Zero && (now - _springLast).TotalMilliseconds < FrameGate.MinMs) return;
        double dt = _springLast == TimeSpan.Zero ? 1 / 60.0 : Math.Min(1 / 30.0, (now - _springLast).TotalSeconds);
        _springLast = now;
        (_sw, _vw) = SpringMotion.Step(_sw, _vw, _springTo.Width, _springP.Response, _springP.Damping, dt);
        (_sh, _vh) = SpringMotion.Step(_sh, _vh, _springTo.Height, _springP.Response, _springP.Damping, dt);
        bool done = SpringMotion.Settled(_sw, _vw, _springTo.Width) && SpringMotion.Settled(_sh, _vh, _springTo.Height);
        if (done || !IsVisible) { _sw = _springTo.Width; _sh = _springTo.Height; _vw = _vh = 0; }
        Pill.Width = Math.Max(10, _sw); Pill.Height = Math.Max(10, _sh);
        if (done || !IsVisible) StopSpring();
    }

    private void StopSpring() { if (!_springOn) return; _springOn = false; CompositionTarget.Rendering -= SpringFrame; }

    private void ShowPanel(IslandMode m)
    {
        foreach (var (mode, panel) in _panels)
        {
            panel.BeginAnimation(OpacityProperty, null);
            if (_cardMorphing && (mode == m || panel.Visibility == Visibility.Visible))
            {
                // a card turning into a card: no cross-fade here, the morph moves the pieces itself
                if (mode == m) { panel.Visibility = Visibility.Visible; panel.Opacity = 1; panel.RenderTransform = Transform.Identity; }
                else { panel.Opacity = 0; panel.Visibility = Visibility.Collapsed; }
                continue;
            }
            if (mode == m)
            {
                bool wasShown = panel.Visibility == Visibility.Visible && panel.Opacity > 0.01;
                panel.Visibility = Visibility.Visible;
                if (!wasShown) panel.Opacity = 0;
                var begin = TimeSpan.FromMilliseconds(70 / Speed);
                panel.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(230 / Speed)) { BeginTime = begin, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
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
            else if (panel.Visibility == Visibility.Visible)
            {
                // cross-fade: the old content fades out while the island morphs, then collapses (unless it became current again)
                var p = panel; var me = mode;
                var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(140 / Speed)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
                if (!_effectsReduced && !LeaveWithMotion(p))
                {
                    // the old content sinks back softly instead of just vanishing
                    var sink = new ScaleTransform(1, 1); p.RenderTransformOrigin = new Point(0.5, 0.5); p.RenderTransform = sink;
                    var sa = new DoubleAnimation(0.94, TimeSpan.FromMilliseconds(160 / Speed)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
                    sink.BeginAnimation(ScaleTransform.ScaleXProperty, sa); sink.BeginAnimation(ScaleTransform.ScaleYProperty, sa);
                }
                fade.Completed += (_, _) => { if (_mode != me) { p.BeginAnimation(OpacityProperty, null); p.Opacity = 0; p.Visibility = Visibility.Collapsed; } };
                p.BeginAnimation(OpacityProperty, fade);
            }
        }
        UpdateBackdropMotion();
    }

    // ------------------------------------------------------------------ content updates
    public void UpdateMedia(MediaInfo info, bool force = false)
    {
        _info = info;
        if (info.HasSession != _moodSession) { _moodSession = info.HasSession; if (_moodChip != null) Dispatcher.BeginInvoke(new Action(RefreshChips), DispatcherPriority.Background); }
        bool hasTitle = info.HasSession && !string.IsNullOrEmpty(info.Title);
        string src = string.IsNullOrEmpty(info.SourceName) ? "Media" : info.SourceName;
        string newTitle = hasTitle ? info.Title : info.HasSession ? src : "Nothing playing";
        if (newTitle != _lastTrackTitle && _lastTrackTitle != null && !_effectsReduced && _mode == IslandMode.Media)
        {
            // next song: title and artist glide in, the artwork gives a small bounce
            foreach (var (el, dl) in new (FrameworkElement, int)[] { (TitleText, 0), (ArtistText, 60) })
            {
                var tr = new TranslateTransform(18 * _trackDir, 0); el.RenderTransform = tr;
                tr.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(18 * _trackDir, 0, TimeSpan.FromMilliseconds(360)) { BeginTime = TimeSpan.FromMilliseconds(dl), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                el.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)) { BeginTime = TimeSpan.FromMilliseconds(dl) });
            }
            var asc = new ScaleTransform(0.9, 0.9); var tilt = new RotateTransform(MotionOn ? -5 * _trackDir : 0);
            ArtBorder.RenderTransformOrigin = new Point(0.5, 0.5); ArtBorder.RenderTransform = new TransformGroup { Children = { asc, tilt } };
            var pop = new DoubleAnimation(0.9, 1, TimeSpan.FromMilliseconds(420)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 } };
            asc.BeginAnimation(ScaleTransform.ScaleXProperty, pop); asc.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            if (tilt.Angle != 0) tilt.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(tilt.Angle, 0, TimeSpan.FromMilliseconds(520)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 } });
            _trackDir = 1;
        }
        _lastTrackTitle = newTitle;
        TitleText.Text = newTitle;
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
        MorphPlayGlyph(info.IsPlaying);
        PlayBtn.IsEnabled = info.HasSession && info.CanPlayPause;
        PrevBtn.IsEnabled = info.HasSession && info.CanPrev;
        NextBtn.IsEnabled = info.HasSession && info.CanNext;
        DurationText.Text = info.Duration > TimeSpan.Zero ? Fmt(info.Duration) : "--:--";
        if (info.Accent.HasValue && info.Accent != _dynamicAccent) { _dynamicAccent = info.Accent; ApplyAccent(); }
        else if (!info.HasSession && _dynamicAccent.HasValue) { _dynamicAccent = null; ApplyAccent(); }

        UpdateProgress();
        UpdateSkinParts();
        if (_bug != null) RefreshChips();
        Transition(_mode);        // compact size may change (idle <-> playing)
        UpdateIdleVisibility();
        UpdateTimers();
    }

    /// <summary>How the pill shows: "Hide when idle" fades it out completely when there is no media session (fully transparent pixels of a
    /// layered window are click-through, and hit-testing is disabled so hover can't trigger an empty expansion). "Calm look" (the resting
    /// pill while idle / paused) and the night dim make it darker with a black veil inside it - never see-through; hovering or any
    /// expansion brings it back to full strength.</summary>
    private void UpdateIdleVisibility()
    {
        bool compact = _mode == IslandMode.Compact;
        bool hide = _s.HideWhenIdle && !_info.HasSession && !_chipsVisible && compact;
        bool playingNow = TvOn && _bug!.InPlay;                        // a match in play stays bright
        double calm = 1;
        if (!hide && _s.CalmLook && compact && !_hovering && !playingNow)
            calm = IslandDim.Calm(_info.HasSession, _info.IsPlaying, _chipsVisible);
        double night = playingNow ? Math.Max(_nightDim, 0.97) : _nightDim;
        double key = hide ? -1 : calm * night;
        if (Math.Abs(key - _idleOpacityKey) < 0.001) return;
        _idleOpacityKey = key;
        Pill.IsHitTestVisible = !hide;
        double target = hide ? 0 : 1, from = Pill.Opacity;
        var dur = TimeSpan.FromMilliseconds((target >= from ? 180 : 450) / Speed);
        if (_makingWay) return;
        Pill.BeginAnimation(OpacityProperty, new DoubleAnimation(target, dur) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        Shadow.BeginAnimation(OpacityProperty, new DoubleAnimation(target * 0.85, dur));
        DimShade.BeginAnimation(OpacityProperty, new DoubleAnimation(hide ? 0 : IslandDim.Veil(calm, night), dur));
        MatchShade.BeginAnimation(OpacityProperty, new DoubleAnimation(hide ? 0 : IslandDim.Veil(calm, night), dur));
    }
    private double _idleOpacityKey = 1;

    private void UpdateProgress()
    {
        if (CoverOn && _mode == IslandMode.Compact) { UpdateCoverProgress(); return; }
        if (_mode != IslandMode.Media) return;
        var pos = _info.PositionNow;
        ElapsedText.Text = _info.HasSession ? Fmt(pos) : "0:00";
        double ratio = _info.Duration > TimeSpan.Zero ? Math.Clamp(pos.TotalSeconds / _info.Duration.TotalSeconds, 0, 1) : 0;
        ProgressFill.Width = ratio * ProgressHost.ActualWidth;
        if (_info.HasSession) UpdateLyricLine(pos);
    }

    private void UpdateVolume(IslandRequest r)
    {
        // a level that isn't known yet arrives as NaN: an animation ending on NaN broke every later slider animation
        double lvl = double.IsFinite(r.Level) ? Math.Clamp(r.Level, 0, 1) : 0;
        VolPercent.Text = r.Muted ? "Muted" : $"{Math.Round(lvl * 100)}%";
        VolIcon.Text = r.Muted ? "\uE74F" : lvl <= 0.001 ? "\uE992" : lvl < 0.34 ? "\uE993" : lvl < 0.67 ? "\uE994" : "\uE995";
        VolDevice.Text = r.Title;
        VolFill.BeginAnimation(WidthProperty,
            new DoubleAnimation(r.Muted ? 0 : lvl * VolHost.Width, TimeSpan.FromMilliseconds(160 / Speed)));
    }

    private void UpdateNotice(IslandRequest r)
    {
        _noticeMotion = _s.NoticeMotions ? r.Motion : "";
        _noticeKey = r.IconKey.StartsWith("app:", StringComparison.Ordinal) ? r.IconKey : "";
        _noticeTint = r.Tint;
        NoticeGlyph.Foreground = r.Tint is { } t ? new SolidColorBrush(t) : Brushes.White;
        NoticeTile.Background = r.Tint is { } t2 ? new LinearGradientBrush(Color.FromArgb(0x4D, t2.R, t2.G, t2.B), Color.FromArgb(0x1A, t2.R, t2.G, t2.B), new Point(0, 0), new Point(1, 1))
            : new LinearGradientBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF), new Point(0, 0), new Point(1, 1));
        NoticeTile.BorderBrush = new SolidColorBrush(r.Tint is { } t3 ? Color.FromArgb(0x38, t3.R, t3.G, t3.B) : Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)); NoticeTile.BorderThickness = new Thickness(1);
        NoticeTitle.Text = r.Title;
        NoticeMsg.Text = r.Subtitle;
        NoticeMsg.Visibility = string.IsNullOrEmpty(r.Subtitle) ? Visibility.Collapsed : Visibility.Visible;
        // a message from an app: its name as a small tag under the text, and the time it arrived on the title line (the notice grows to hold the tag)
        bool tagged = r.Chip.Length > 0;
        NoticeChip.Visibility = NoticeTime.Visibility = tagged ? Visibility.Visible : Visibility.Collapsed;
        NoticeChipText.Text = r.Chip;
        if (tagged) NoticeTime.Text = Formatters.Time(DateTime.Now);
        _noticeH = tagged ? 96 : 76;
        NoticePanel.Height = _noticeH;
        NoticeGlyph.Text = string.IsNullOrEmpty(r.Glyph) ? "\uE8BD" : r.Glyph;
        // the app's own icon replaces the glyph; its tile turns a quiet neutral so the icon's colours stand on their own
        var appIcon = r.IconKey.StartsWith("app:", StringComparison.Ordinal) ? AppIcons.Get(r.IconKey[4..]) : null;
        NoticeAppIcon.Source = appIcon;
        NoticeAppIcon.Visibility = appIcon != null ? Visibility.Visible : Visibility.Collapsed;
        NoticeGlyph.Visibility = appIcon != null ? Visibility.Collapsed : Visibility.Visible;
        if (appIcon != null)
        {
            NoticeTile.Background = new LinearGradientBrush(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF), new Point(0, 0), new Point(1, 1));
            NoticeTile.BorderBrush = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
        }
    }

    private void ApplyAccent()
    {
        UpdateCornerLight();
        var c = ThemeService.Resolve(_s, _dynamicAccent, _wallAccent);
        var dur = TimeSpan.FromMilliseconds(600 / Speed);
        _accent.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(c, dur));
        // calm look: a barely visible neutral hairline instead of a coloured outline that glows around the pill
        ApplyBackdrop(c);
        var bc = _s.CalmLook ? Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x70, c.R, c.G, c.B);
        _border.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(bc, dur));
        BeatA.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(Color.FromArgb(0x8C, c.R, c.G, c.B), dur));
        ControlView.SetAccent(new SolidColorBrush(c));
        BeatB.Color = Color.FromArgb(0, c.R, c.G, c.B);
    }

    // ------------------------------------------------------------------ timers
    private void UpdateTimers()
    {
        bool show = IsVisible;
        bool viz = show && _info.HasSession && (_s.ShowVisualizer || (_s.MarbleFinish && _s.VeinDance)) && !_effectsReduced && (_mode == IslandMode.Compact || _mode == IslandMode.Media);
        // playing: in step with the screen's render clock, capped at 60 fps (smooth, and no extra cost on 144-260 Hz monitors);
        // paused / stopped: a slow timer lets the bars settle
        bool covered = _mode == IslandMode.Compact && (CoverOn || (DockRetracted && !CornerOn));       // the corner light pulses with the bass: it needs the frames     // nothing there moves: only the beat is listened for (RGB, tray)
        bool onFrame = viz && _info.IsPlaying && !covered;
        if (onFrame != _vizOnFrame)
        {
            _vizOnFrame = onFrame;
            if (onFrame) CompositionTarget.Rendering += VizFrame; else CompositionTarget.Rendering -= VizFrame;
            SpectrumWanted?.Invoke(onFrame);
            if (!onFrame) { _beat = 0; BeatGlow.Opacity = 0; StopDance(0); }
        }
        if (viz && !onFrame) { _vizTimer.Interval = TimeSpan.FromMilliseconds(100); _vizTimer.Start(); }
        else _vizTimer.Stop();
        if (show && _info.HasSession && (_mode == IslandMode.Media || (covered && !DockRetracted))) _progressTimer.Start(); else _progressTimer.Stop();
        UpdateDockHandle();
    }

    private void VizFrame(object? s, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if ((now - _vizLastFrame).TotalMilliseconds < FrameGate.AmbientMinMs) return;
        _vizLastFrame = now;
        VizTick(s, e);
    }

    private void VizTick(object? s, EventArgs e)
    {
        var now = DateTime.UtcNow; double dt = (now - _lastViz).TotalSeconds; _lastViz = now;
        float peak = -1;
        if (_info.IsPlaying) { try { peak = (_s.PerAppVisualizer ? AppPeakProvider?.Invoke(_info.Source) : null) ?? PeakProvider?.Invoke() ?? -1f; } catch { } }
        var st = _info.IsPlaying ? VizState.Playing : _info.HasSession ? VizState.Paused : VizState.Stopped;
        var viz = _mode == IslandMode.Media ? MediaViz : CompactViz;
        float[]? bands = null;
        if (_info.IsPlaying && _s.SpectrumVisualizer) { try { bands = BandsProvider?.Invoke(4); } catch { } }
        if (DockRetracted)
        {
            // the island is away: nothing of it is drawn, only the bass is kept (RGB, tray) and the corner light follows it
            if (_info.IsPlaying && (bands != null || peak >= 0)) { _bass = bands != null ? bands[0] : Math.Min(1, peak * 1.4f); System.Threading.Interlocked.Exchange(ref _bassTick, Environment.TickCount64); }
            if (_s.BeatGlow && _info.IsPlaying) { double tg = bands != null ? Math.Pow(bands[0], 1.6) : Math.Max(0, peak); _beat += (tg - _beat) * (tg > _beat ? 0.6 : 0.12); }
            PulseCorner();
            return;
        }
        if (bands != null && bands.Any(b => b > 0.01f)) viz.StepBands(bands, st, dt); else viz.Step(peak, st, dt);
        var ac = _accent.Color; _accentArgb = 0xFF000000u | ((uint)ac.R << 16) | ((uint)ac.G << 8) | ac.B;
        if (_info.IsPlaying && (bands != null || peak >= 0)) { _bass = bands != null ? bands[0] : Math.Min(1, peak * 1.4f); System.Threading.Interlocked.Exchange(ref _bassTick, Environment.TickCount64); }
        if (_mode == IslandMode.Compact && CoverOn) { if (BeatGlow.Opacity > 0) BeatGlow.Opacity = 0; StopDance(dt); return; }
        if (SkinWaveView.Visibility == Visibility.Visible)
        {
            var wb = bands != null && bands.Any(b => b > 0.01f) ? bands : peak >= 0 ? new[] { peak * 1.6f, peak * 1.2f, peak, peak * 0.8f } : null;
            SkinWaveView.Step(wb, SongProgress(), _info.IsPlaying, dt);
            UpdateSkinRing();
        }
        // the album-coloured glow breathes with the bass (compact pill only)
        if (_s.BeatGlow && _mode == IslandMode.Compact && _info.IsPlaying)
        {
            double target = bands != null ? Math.Pow(bands[0], 1.6) : Math.Max(0, peak);
            _beat += (target - _beat) * (target > _beat ? 0.6 : 0.12);
            double glow = (0.25 + 0.75 * _beat) * (WarmOn ? 0.3 : 1);
            if (Math.Abs(BeatGlow.Opacity - glow) >= 0.015) BeatGlow.Opacity = glow;
        }
        else if (BeatGlow.Opacity > 0) BeatGlow.Opacity = Math.Max(0, BeatGlow.Opacity - dt * 3);
        DanceVeins(bands, peak, dt);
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
