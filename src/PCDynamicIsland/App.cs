using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;
using PCDynamicIsland.Views;

namespace PCDynamicIsland;

public sealed partial class App : Application
{
    private readonly EventBus _bus = new();
    private AppSettings _s = null!;
    private IslandWindow _island = null!;
    private SmartExpansionManager _mgr = null!;
    private FullscreenDetector _fs = null!;
    private TrayManager _tray = null!;
    private ControlPipe _pipe = null!;
    private SettingsWindow? _settingsWin;
    private IIslandModule[] _modules = Array.Empty<IIslandModule>();
    private bool _userHidden, _playing;
    private MediaArbiter _arbiter = null!;
    private BatteryModule _battery = null!;
    private NetworkModule _network = null!;
    private WeatherModule _weather = null!;
    private ClipboardModule _clip = null!;
    private FocusTimerModule _focus = null!;
    private SystemStatsModule _sysStats = null!;
    private ReminderModule _reminders = null!;
    private GpuStatsModule _gpu = null!;
    private BrightnessModule _bright = null!;
    private readonly ProfileStore _profiles = new();
    private readonly AutoProfileSwitcher _autoProfile = new();
    private int _launchIdx;
    private UpdateModule _update = null!;
    private AdaptiveModule _adaptive = null!;
    private bool _softwareRendering;
    private UpdateStatusChanged? _updateStatus;
    private MouseBatteryModule _mouse = null!;
    private HeadsetBatteryModule _headset = null!;
    private BatterySnapshot? _lastBattery;
    private PrivacyModule _privacy = null!;
    private readonly NotificationHistory _history = new(20);
    private bool _privMic, _privCam;
    private NetworkSpeed? _speed;
    private readonly List<double> _netTrail = new();      // the last download speeds: the network card's small line
    private int _page;
    private bool? _startupApplied;
    private CalendarModule _calendar = null!;
    private FootballModule _football = null!;
    private ThermalModule _thermal = null!;
    private GameCenterModule _games = null!;
    private NetHogModule _nethog = null!;
    private LightingModule _lights = null!;
    private readonly List<string> _pausedThisGame = new();
    private DateTime _alertUntil = DateTime.MinValue;
    private TeamInfo? _team;
    private DateTime _teamAt = DateTime.MinValue;
    private readonly HashSet<string> _matchDayShown = new();
    private UsageModule _usage = null!;
    private DiscordVoiceModule _discord = null!;
    private AutoAssistModule _assist = null!;
    private VolumeModule _volume = null!;
    private bool _away;
    private readonly Dictionary<Cue, DateTime> _cueLast = new();
    private readonly AwayDigest _awayDigest = new();
    // Island IQ + Smart Awareness
    private IslandIQ _iq = new();
    private static string IqPath => System.IO.Path.Combine(Logger.Dir, "iq.json");
    private ActivityMode _activity;
    private DateTime _activitySince = DateTime.UtcNow;
    private string _fgProcess = "";
    private readonly AwayDigest _playDigest = new();
    private readonly DispatcherTimer _awareTick = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly HashSet<string> _apptSeen = new();
    private readonly DispatcherTimer _tickerTick = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime _fbPolledAt = DateTime.UtcNow;
    private DateTime? _callStart;
    private readonly List<string> _missed = new();
    private readonly DispatcherTimer _callTick = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _onCall;
    private VoiceRoom? _voice;
    private int _fbLeague; private bool _fbTable;
    private PredictionStore _predictions = null!;
    private PredictWindow? _predictWin;
    private List<TableRow>? _fbRows; private string _fbRowsLeague = "";
    private LyricsModule _lyrics = null!;
    private readonly FileShelf _shelf = new();
    private readonly QuickTimerState _timer = new();
    private readonly DispatcherTimer _timerTick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _minuteTick = new() { Interval = TimeSpan.FromSeconds(30) };
    private string? _focusBadge; private bool _focusDim;
    private int _trackCounter, _lookBump, _lookShown = -1;   // last StartWithWindows value pushed to the OS (registry / StartupTask)

    public App() { ShutdownMode = ShutdownMode.OnExplicitShutdown; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Logger.Info("---- PC Dynamic Island starting ----");
        DispatcherUnhandledException += (_, a) => { Logger.Error("UI exception", a.Exception); a.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Logger.Error("Fatal exception", a.ExceptionObject as Exception);
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, a) => { Logger.Error("Background task failed", a.Exception); a.SetObserved(); };
        // a normal exit is logged; if the log stops without this line, the process was ended from outside or crashed natively
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Logger.Info($"Process exit (code {Environment.ExitCode})");
        // if Windows sees the island crash or hang, it starts it again by itself (after it ran at least a minute)
        try { NativeMethods.RegisterApplicationRestart("--restarted", 0); } catch { }

        _s = AppSettings.Load();
        Formatters.Use12h = _s.Clock12h;
        ApplyRenderSettings();
        StartupManager.Set(_s.StartWithWindows); _startupApplied = _s.StartWithWindows;

        var spotify = new SpotifyModule();       // GSMTC: Spotify, YouTube Music, Chrome, Brave, VLC (if published), others
        var vlc = new VlcModule();
        var brave = new BraveBridgeModule();    // Brave MV3 extension bridge (loopback, token, off by default)               // VLC web interface fallback
        var volume = new VolumeModule(); _volume = volume;
        var toast = new WindowsToastListener();
        _battery = new BatteryModule(); _network = new NetworkModule(); _weather = new WeatherModule();
        _clip = new ClipboardModule(); _focus = new FocusTimerModule();
        _predictions = new PredictionStore(System.IO.Path.Combine(Logger.Dir, "predictions.json"));
        _sysStats = new SystemStatsModule(); _privacy = new PrivacyModule(); _reminders = new ReminderModule();
        _update = new UpdateModule(); _adaptive = new AdaptiveModule(); _gpu = new GpuStatsModule(); _bright = new BrightnessModule(); _mouse = new MouseBatteryModule(); _headset = new HeadsetBatteryModule();
        _calendar = new CalendarModule(); _lyrics = new LyricsModule(); _football = new FootballModule(); _thermal = new ThermalModule(); _tempLog = new ThermalLogModule(_thermal, () => _weather.Latest is { } wx && (DateTime.UtcNow - wx.FetchedUtc).TotalHours < 3 ? wx.TempC : null); var appAware = new AppAwareModule(); _usage = new UsageModule(); _discord = new DiscordVoiceModule(); _assist = new AutoAssistModule(); var care = new SystemCareModule(); var away = new AwayModule(); var spectrum = new SpectrumModule(); _games = new GameCenterModule(_thermal, _gpu); _nethog = new NetHogModule(_games); _lights = new LightingModule(); var wall = new WallpaperModule(); _spotifyQ = new SpotifyQueueModule(); var epic = new EpicModule();
        _arbiter = new MediaArbiter(_bus);
        _arbiter.Register(SpotifyModule.ProviderId, spotify);
        _arbiter.Register(VlcModule.ProviderId, vlc);
        _arbiter.Register(BraveBridgeModule.ProviderId, brave);
        _modules = new IIslandModule[] { spotify, vlc, brave, volume, toast, _battery, _network, _weather, _clip, _focus, _sysStats, _privacy, _reminders, _adaptive, _update, _gpu, _bright, _mouse, _headset, _calendar, _lyrics, _football, _thermal, appAware, _usage, _discord, _assist, care, away, spectrum, _games, _nethog, _lights, wall, _spotifyQ, epic, _tempLog };

        _island = new IslandWindow(_s, _arbiter) { PeakProvider = volume.GetPeak, AppPeakProvider = volume.GetPeakFor, BandsProvider = spectrum.Bands };
        _island.SpectrumWanted += spectrum.SetActive;
        // RGB lights: music breathes in the album colour (not during games or calls), notifications flash their colour
        _lights.Music = () =>
        {
            bool on = (_studio || _playing) && _activity is not (ActivityMode.Gaming or ActivityMode.Meeting);
            float b = _island.Bass;
            return (on, _island.AccentArgb, b >= 0 ? (float)Math.Pow(b, 1.3) : null);
        };
        _island.NoticeShown += c =>
        {
            if (!_studio) _tray?.Motion.Ping(c.R, c.G, c.B);
            if (!_studio && _s.RgbNotifications && !SoundCues.IsQuietHour(DateTime.Now.Hour, _s.QuietHoursStart, _s.QuietHoursEnd))
                _lights.Trigger(LightCue.Notice, new Rgb(c.R, c.G, c.B));
        };
        SettingsWindow.LightsStatus = () => _lights.Status;
        SettingsWindow.TestLights = TestLights;
        _mgr = new SmartExpansionManager(_s, _island);
        _island.Manager = _mgr;
        _island.GoalDrawingStarts += PlayMoveSound;
        _island.CardShown += OnCardShown;
        if (_softwareRendering) _island.EffectsReduced = true;   // graceful degradation: no GPU acceleration -> no visualizer, shorter animations
        _island.ActiveWidgetChanged += k => _bus.Publish(new WidgetVisibility(k));
        _island.PageScroll += CyclePage;
        _island.FocusHotkey += () => { if (_s.FocusTimer) _focus.Toggle(); };
        _island.QuickInputHotkey += OpenQuickInput;
        _island.LayoutFixHotkey += FixLayout;
        _island.FileDragEnter += () => { if (!_island.IsShowingWidget(IslandKind.Shelf)) _mgr.Show(ShelfCard(true), true); };
        _island.FilesDropped += OnFilesDropped;
        _island.DragOutProvider = k => k == IslandKind.Shelf && _shelf.Count > 0 ? new DataObject(DataFormats.FileDrop, _shelf.Items.ToArray()) : null;
        _timerTick.Tick += (_, _) => OnTimerTick();
        _minuteTick.Tick += (_, _) => { UpdateLook(false); UpdateBadge(); AdaptScreen(); CheckMatchDay(); CheckOccasion(); CheckBigMatches(); CheckDerby(); CheckDoctor(); };
        _minuteTick.Start();
        InitDanger();
        UpdateLook(false);

        WireEvents();
        InitPc();
        InitScreens();
        InitDaily();
        InitClaude();
        InitGames();
        InitRoom();
        InitMemory();

        _island.Show();
        _fs = new FullscreenDetector();
        _fs.Changed += _ => { UpdateVisibility(); UpdateAutoProfile(); UpdateGameBar(); UpdateTicker(); };
        InitGameBar();
        InitHealth();
        InitMood();
        UpdateVisibility();

        var ctx = new IslandContext(_bus, _s, Dispatcher);
        foreach (var m in _modules)
        {
            try { m.Start(ctx); Logger.Info($"Module started: {m.Name}"); }
            catch (Exception ex) { Logger.Error($"Module {m.Name} failed to start", ex); }
        }
        CheckOccasion();

        _tray = new TrayManager(_s, ShowSettings, h => { _userHidden = h; UpdateVisibility(); }, Quit, c => UI(() => WidgetCommand(c)),
            () => _profiles.List(), () => _s.ActiveProfile, SwitchProfile,
            () => _s.LauncherItems.ToArray(), LaunchItem);
        _tray.Sync(_s);
        _tray.Motion.Bass = () => _island.Bass;
        _tray.Motion.SetPace(_gameLite, _island.EffectsReduced);
        _pipe = new ControlPipe();
        _pipe.Received += parts => UI(() => HandleCommand(parts));
        _pipe.Start();

        _s.Changed += ApplySettings;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.PowerModeChanged += OnPowerChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    private void UI(Action a) => Dispatcher.BeginInvoke(a);

    private void WireEvents()
    {
        _bus.Subscribe<MediaUpdated>(m => UI(() => { if (m.Info.Key != _lastMedia?.Key) _island.SetUpNext(null); _lastMedia = m.Info; if (!_studio) _island.UpdateMedia(m.Info); _playing = m.Info.HasSession && m.Info.IsPlaying; UpdateTray(); }));
        _bus.Subscribe<TrackStarted>(t => UI(() =>
        {
            _trackCounter++;
            UpdateLook(false);       // a new song can bring a new look (before the island opens, so it arrives in the new style)
            _mgr.Submit(new IslandRequest(IslandKind.Track, 1, "track:" + t.Info.Key, _s.AutoCollapseSeconds, t.Info.Title, t.Info.Artist));
        }));
        _bus.Subscribe<FootballAlert>(a => UI(() => OnFootballAlert(a.Change)));
        _bus.Subscribe<FootballPrematch>(p => UI(() => OnPrematch(p)));
        _bus.Subscribe<AppThemeChanged>(a => UI(() => { _fgProcess = a.Process; if (!_studio) _island.SetAppTheme(a.Theme, a.Argb); GuardFocus(a); UpdateActivity(); UpdateGameBar(); }));
        _bus.Subscribe<SummaryDue>(d => UI(() => _mgr.Submit(SummaryCard(d.Summary))));
        _bus.Subscribe<DiscordVoiceChanged>(d => UI(() => OnVoice(d)));
        _bus.Subscribe<BreakDue>(b => UI(() => { _mgr.Submit(BreakCard(b.Streak)); Play(Cue.Break); }));
        _bus.Subscribe<MorningDue>(_ => UI(() => _mgr.Submit(MorningCard())));
        _bus.Subscribe<DownloadFinished>(d => UI(() => OnDownload(d)));
        _bus.Subscribe<DownloadsProgress>(d => UI(() => { _downloads = d.Items; UpdateBadge(); }));
        _mgr.Gate = r =>
        {
            if (_studio) return false;                 // recording the reel: nothing real shows
            // quiet (control center): only what matters opens; the rest just drops in
            if (_quiet && !IslandIQ.Urgent(r)) { if (r.Kind == IslandKind.Notification) _island.DropInto(string.IsNullOrEmpty(r.Glyph) ? "" : r.Glyph); return false; }
            // away: nothing pops up to an empty room; it's collected for the welcome-back card
            if (_away && _s.AwayDigest) { _awayDigest.Add(r); return false; }
            if (!_onCall || !_s.AutoQuietOnCall || CallQuiet.Allows(r)) return true;
            // held back during the call: its icon still drops into the island (nothing opens), and it's kept for the recap afterwards
            if (r.Kind == IslandKind.Notification && _s.DropIn) _island.DropInto(string.IsNullOrEmpty(r.Glyph) ? "\uE8BD" : r.Glyph);
            string line = MissedRecap.Line(r);
            if (line.Length > 0 && !_missed.Contains(line)) { _missed.Add(line); if (_missed.Count > 6) _missed.RemoveAt(0); }
            return false;
        };
        _callTick.Tick += (_, _) => UpdateBadge();
        _iq = LoadIq();
        IslandIQ.Current = _iq;
        _mgr.Brain = r =>
        {
            if (!_s.IslandIQ && !_s.SmartAwareness) return null;
            var mode = _s.SmartAwareness ? _activity : ActivityMode.Normal;
            bool typing = mode == ActivityMode.Work && NativeMethods.IdleSeconds() < 2.5;
            bool quiet = SoundCues.IsQuietHour(DateTime.Now.Hour, _s.QuietHoursStart, _s.QuietHoursEnd);
            var d = (_s.IslandIQ ? _iq : new IslandIQ()).Decide(r, mode, typing, quiet && _s.IslandIQ);
            if (d.Action == IQAction.Drop && mode == ActivityMode.Gaming) _playDigest.Add(r);
            return d;
        };
        _mgr.Dropped = r => { if (!_studio && r.Kind is IslandKind.Notification or IslandKind.Summary or IslandKind.Clipboard) _island.DropInto(string.IsNullOrEmpty(r.Glyph) ? "\uE8BD" : r.Glyph); };
        _mgr.StillBusy = () => _activity == ActivityMode.Work && NativeMethods.IdleSeconds() < 2.5;
        _mgr.Learned = (r, engaged, secs, action) =>
        {
            if (!_s.IslandIQ) return;
            _iq.Learn(r, engaged, secs, action, DateTime.UtcNow);
            SaveIq();
        };
        _bus.Subscribe<IQResetRequested>(_ => UI(() => { _iq.Reset(); SaveIq(); }));
        _awareTick.Tick += (_, _) => UpdateActivity();
        _awareTick.Start();
        _bus.Subscribe<AwayChanged>(a => UI(() => OnAway(a)));
        _bus.Subscribe<HabitSuggestion>(h => UI(() => _mgr.Submit(HabitCard(h))));
        _bus.Subscribe<FocusHourDue>(_ => UI(() => { if (_s.FocusTimer) _mgr.Submit(FocusHourCard()); }));
        _bus.Subscribe<LateNightNote>(n => UI(() => _mgr.Submit(new IslandRequest(IslandKind.Notification, 2, "late:" + n.Nights, 7,
            $"{n.Nights} late nights this week", "Sleep is a feature too - the island will still be here tomorrow", Glyph: "\uE708"))));
        _bus.Subscribe<HeatAnomaly>(h => UI(() => _mgr.Submit(MoreCards.Thermal(_thermal.Latest) with
        {
            Priority = 3, Key = "heat:" + h.App, Seconds = 9,
            Title = $"{Math.Round(h.Temp)}° - {Math.Round(h.Temp - h.Usual)}° hotter than usual in {h.App}",
            Subtitle = "Usually it's " + Math.Round(h.Usual) + "° here · dusty fans or blocked airflow?"
        })));
        _bus.Subscribe<DiskLow>(d => UI(() => _mgr.Submit(DiskCard(d))));
        _bus.Subscribe<NetProblem>(n => UI(() => _mgr.Submit(new IslandRequest(IslandKind.Notification, 3, "net:" + n.Issue, 10,
            n.Issue == NetIssue.RouterDown ? "No connection to your router" : "Internet is down", NetDoctor.Explain(n.Issue, n.PingMs), Glyph: "\uF384"))));
        _bus.Subscribe<NetBack>(b => UI(() => _mgr.Submit(new IslandRequest(IslandKind.Notification, 2, "netback:" + DateTime.Now.Ticks, 5,
            "Back online", $"The internet was gone for {Formatters.Duration(b.Down)}", Glyph: "\uE701"))));
        _bus.Subscribe<FootballLineups>(x => UI(() => { if (_s.FootballEnabled) { SubmitPrematch(MoreCards.Prematch(x.Match, x.Home, x.Away) with { Title = "Line-ups are out", Priority = 3 }, x.Match); Play(Cue.Whistle); } }));
        _tickerTick.Tick += (_, _) => UpdateBadge();
        _bus.Subscribe<FootballUpdated>(_ => UI(() =>
        {
            _fbPolledAt = DateTime.UtcNow;
            // the scoreboard, or the table as it stands while matches are live, follows every poll
            // (only the scoreboard / table: a goal, full-time or match-centre card on show is never swapped for the scoreboard)
            string shown = _island.ShowingKey;
            if ((shown.StartsWith("fb:", StringComparison.Ordinal) || shown.StartsWith("tbl:", StringComparison.Ordinal)) && (!_fbTable || _fbRowsLeague == CurrentLeague().Id)) _island.RefreshWidget(FootballCard());
            RefreshCentre();
            FollowShootout();
            UpdateBadge();
            UpdateTicker();
        }));
        _bus.Subscribe<ThermalChanged>(t => UI(() => { if (_island.IsShowingWidget(IslandKind.Thermal)) _island.RefreshWidget(MoreCards.Thermal(t.Reading)); }));
        _bus.Subscribe<ThermalAlert>(t => UI(() =>
        {
            _mgr.Submit(MoreCards.Thermal(_thermal.Latest) with { Priority = 3, Key = "therm:hot:" + DateTime.Now.Ticks, Title = $"{t.Part} is running hot \u00B7 {Math.Round(t.Temp)}\u00B0", Seconds = 8 });
        }));
        _bus.Subscribe<LyricsLoaded>(l => UI(() => { if (!_studio) _island.SetLyrics(l.TrackKey, l.Lines); }));
        _bus.Subscribe<CalendarAlert>(a => UI(() =>
        {
            _history.Add("Meeting: " + a.Meeting.Summary, IcsCalendar.Relative(a.Meeting, DateTime.Now), "calendar");
            _mgr.Submit(CalendarCard(true));
            UpdateBadge();
        }));
        _bus.Subscribe<CalendarUpdated>(_ => UI(() => { if (_island.IsShowingWidget(IslandKind.Calendar)) _island.RefreshWidget(CalendarCard(false)); UpdateBadge(); }));
        _bus.Subscribe<VolumeChanged>(v => UI(() =>
        {
            if (_s.RgbVolume) _lights.Trigger(LightCue.Level, v.Muted ? 0 : v.Level, Rgb.FromArgb(_island.AccentArgb));
            if (_island.ShowingControl) { RefreshControl(); return; }          // the control center's own slider moved it
            _mgr.Submit(new IslandRequest(IslandKind.Volume, 3, $"vol:{Math.Round(v.Level * 100)}:{v.Muted}", Math.Min(_s.AutoCollapseSeconds, 3),
                v.Device, "", v.Level, v.Muted));
        }));
        _island.ControlCenterRequested += OpenControl;
        _bus.Subscribe<GameStarted>(g => UI(() => OnGameStarted(g)));
        _bus.Subscribe<GameTick>(_ => UI(UpdateBadge));
        _bus.Subscribe<GameHot>(_ => _lights.Trigger(LightCue.Hot));
        _bus.Subscribe<GameHot>(h => UI(() => { if (BarOn) _bar!.Flash(new GameBarFlash("🌡", $"{h.Part} is running hot · {Math.Round(h.Temp)}°", GameBarLogic.Bad, 8)); else AlertOverGame(new IslandRequest(IslandKind.Notification, 3, "gamehot:" + h.Part, 8,
            $"{h.Part} is running hot · {Math.Round(h.Temp)}°", "Check the fans or lower the graphics a notch", Glyph: "\uE7BA",
            Tint: Color.FromRgb(0xFF, 0x45, 0x3A), Motion: "shake")); }));
        _bus.Subscribe<GameEnded>(g => UI(() => OnGameEnded(g)));
        _bus.Subscribe<WallpaperAccentChanged>(w => UI(() => _island.SetWallpaperAccent(w.Accent)));
        _bus.Subscribe<NetHogFound>(h => UI(() => ShowHog(h.Verdict, h.InGame, h.AutoPaused)));
        _bus.Subscribe<NetHogFound>(_ => _lights.Trigger(LightCue.Alert));
        _bus.Subscribe<ThermalAlert>(_ => _lights.Trigger(LightCue.Hot));
        _bus.Subscribe<NetProblem>(_ => _lights.Trigger(LightCue.Alert));
        _island.PauseHogHotkey += PauseHogNow;
        _island.ControlAction += OnControlAction;
        _bus.Subscribe<DeviceChanged>(d => UI(() =>
        {
            if (d.Kind == "connected" && d.Headphones && _s.HeadphonesCard) { HeadphonesConnected(d.Device); return; }
            _mgr.Submit(new IslandRequest(
            IslandKind.Device, 2, $"dev:{d.Kind}:{d.Device}", 3, d.Device,
            d.Kind switch { "connected" => "Connected", "disconnected" => "Disconnected", _ => "Now playing audio on this device" },
            0, false, d.Kind == "disconnected" ? "\uE7F6" : "\uE7F5"));
        }));
        _bus.Subscribe<NotificationPosted>(n =>
        {
            if (n.Source == "reminder") UI(() => Play(Cue.Reminder));
            if (_s.NotificationHistoryEnabled) _history.Add(n.Title, n.Message, n.Source);
            UI(() =>
            {
                var type = NoticeTypes.Classify(n.Source, n.Title, n.Message);
                var (glyph, argb, motion) = NoticeTypes.Look(type);
                bool own = n.Source is "reminder-set" or "focus";
                string iconKey = !own && _s.AppIconsInNotices && n.AppId.Length > 0 && AppIcons.Get(n.AppId) != null ? "app:" + n.AppId : "";
                // a one-time code: its own card with the code big and a Copy button
                if (!own && _s.OtpCodes && n.Source is not ("cli" or "reminder" or "timer") && OtpCodes.Find(n.Title, n.Message) is { } code)
                {
                    ShowCode(n, code, iconKey);
                    return;
                }
                _mgr.Submit(new IslandRequest(IslandKind.Notification, 2, $"n:{n.Source}|{n.Title}|{n.Message}", n.Seconds, n.Title, n.Message,
                    Glyph: own ? "" : glyph, Tint: own ? null : Color.FromRgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb), Motion: own ? "" : motion, IconKey: iconKey,
                    Chip: !own && n.AppId.Length > 0 && n.Source is not ("" or "Notification") ? n.Source : ""));      // a message from an app (a mirrored Windows notice) says which app, and when
                if (_s.AppointmentSuggest && !own && n.Source is not ("reminder" or "timer")) SuggestAppointment(n);
                if (_island.IsShowingWidget(IslandKind.History)) _island.RefreshWidget(HistoryCard());
            });
        });
        _bus.Subscribe<SystemStatsChanged>(s => UI(() => _island.RefreshWidget(WidgetCards.SystemStats(s))));
        _bus.Subscribe<GpuStatsChanged>(g => UI(() => _island.RefreshWidget(WidgetCards.Gpu(g))));
        _bus.Subscribe<BrightnessChanged>(b => UI(() => { _brightPercent = b.Percent; AdaptScreen(); RefreshControl(); if (_island.IsShowingWidget(IslandKind.Brightness)) _island.RefreshWidget(BrightnessCard()); }));
        _bus.Subscribe<UpdateStatusChanged>(u => UI(() =>
        {
            _updateStatus = u;
            if (_island.IsShowingWidget(IslandKind.Update)) _island.RefreshWidget(UpdateCard());
            else if (u.Available && u.Error.Length == 0) _mgr.Submit(UpdateCard());
            else if (u.Error.Length > 0) Toast("Updates", u.Error);
            else Toast("Updates", $"You're up to date ({UpdateModule.CurrentVersion})");
        }));
        _bus.Subscribe<AdaptiveChanged>(a => UI(() => { _adaptiveReduce = a.Decision.ReduceEffects; _adaptiveIdleOnly = a.Decision.IdleOnly; ApplyEffects(); _island.AdaptiveDim = a.Decision.Dim; }));
        _bus.Subscribe<PerfRequested>(_ => UI(RunPerf));
        _bus.Subscribe<UpdateRequested>(req => UI(() => { _ = _update.CheckAsync(true); }));
        _bus.Subscribe<UpdateProgress>(_ => UI(() => { if (_island.IsShowingWidget(IslandKind.Update)) _island.RefreshWidget(UpdateCard()); }));
        _bus.Subscribe<UpdateInstalling>(_ => UI(Quit));
        _bus.Subscribe<PrivacyChanged>(p => UI(() => OnPrivacy(p)));
        _bus.Subscribe<DeviceBatteriesChanged>(d => UI(() =>
        {
            if (_island.IsShowingWidget(DeviceCards.WidgetKind(d.Kind))) _island.RefreshWidget(DeviceCard(d.Kind));
            UpdateTray();
        }));
        _bus.Subscribe<DeviceBatteryAlerted>(a => UI(() => { FlashDeviceLow(a.Alert); _mgr.Submit(DeviceCards.Alert(a.Alert)); }));

        _bus.Subscribe<BatteryChanged>(b => UI(() =>
        {
            _lastBattery = b.Snapshot;
            if (b.Reason != "update" && b.Snapshot.PluggedIn && b.Snapshot.Charging) _island.Glow(Color.FromRgb(0x30, 0xD1, 0x58), GlowKind.Breathe);
            AdaptScreen();
            UpdateCompactChips();
            UpdateAutoProfile();
            UpdateTray();
            UpdateAdaptive();
            if (b.Reason != "update") { if (_s.BatteryNotifications) _mgr.Submit(WidgetCards.Battery(b.Snapshot, b.Reason)); }
            else _island.RefreshWidget(WidgetCards.Battery(b.Snapshot, "update"));
        }));
        _bus.Subscribe<NetworkStatusChanged>(n => UI(() => { if (_s.NetworkNotifications) _mgr.Submit(WidgetCards.NetworkStatus(n)); }));
        _bus.Subscribe<NetworkSpeed>(n => UI(() =>
        {
            _speed = n;
            _netTrail.Add(n.Online ? n.DownBytesPerSec : 0); if (_netTrail.Count > 40) _netTrail.RemoveAt(0);
            _island.RefreshWidget(WidgetCards.NetSpeed(n, _netTrail)); SetNetChip(n);
        }));
        _bus.Subscribe<WeatherUpdated>(w => UI(() => { _island.RefreshWidget(WeatherCard(w.Snapshot, w.Error)); MaybeMorningTip(w.Snapshot); }));
        _bus.Subscribe<SkyChanged>(c => UI(() => OnSky(c)));
        _bus.Subscribe<TempAlertDue>(t => UI(() => OnTempAlert(t)));
        _bus.Subscribe<EpicFreeChanged>(e => UI(() => OnEpicFree(e)));
        _bus.Subscribe<UpNextChanged>(u => UI(() => _island.SetUpNext(u.Title.Length > 0 && _s.SpotifyUpNext ? $"{u.Title} — {u.Artist}" : null)));
        SettingsWindow.SpotifyStatus = () => "Spotify: " + _spotifyQ.Status;
        SettingsWindow.SpotifyDisconnect = () => _spotifyQ.Disconnect();
        _bus.Subscribe<ClipboardCopied>(c => UI(() =>
        {
            if (AnswerCopiedLink(c.Text)) return;
            if (CheckLinkIn(c.Text, "")) return;
            if (_s.SmartClipboard && SmartClipCard(c.Text)) return;
            if (_s.ClipboardPreview) _mgr.Submit(WidgetCards.Clipboard(c.Text, () => _clip.CopyAgain(c.Text)));
        }));
        _bus.Subscribe<FocusTick>(f => UI(() => { OnFocusTick(f); RefreshControl(); }));
    }

    private IslandRequest DeviceCard(DeviceKind kind)
    {
        bool mouse = kind == DeviceKind.Mouse;
        var module = mouse ? (DeviceBatteryModuleBase)_mouse : _headset;
        if (!module.HasScanned) return DeviceCards.Checking(kind);
        return DeviceCards.Card(kind, module.Latest, mouse ? _s.MouseLowPercent : _s.HeadsetLowPercent);
    }

    private IslandRequest BrightnessCard() =>
        WidgetCards.Brightness(_bright.LastPercent, "External monitor", _bright.Unsupported,
            () => _bright.Adjust(-_s.BrightnessStep), () => _bright.Adjust(_s.BrightnessStep));

    private IslandRequest HistoryCard() => WidgetCards.History(_history.Recent(6), _history.Count, ClearHistory);

    private void ClearHistory()
    {
        _history.Clear();
        UI(() => _island.RefreshWidget(HistoryCard()));
    }

    /// <summary>Shows the in-use card only when a device NEWLY becomes in use (not when it is released).</summary>
    private void OnPrivacy(PrivacyChanged p)
    {
        bool rose = (p.MicInUse && !_privMic) || (p.CameraInUse && !_privCam);
        _privMic = p.MicInUse; _privCam = p.CameraInUse;
        if (!_studio) _island.SetPrivacy(_s.PrivacyIndicator && p.MicInUse, _s.PrivacyIndicator && p.CameraInUse, p.MicApp, p.CameraApp);
        if (_onCall != p.MicInUse) OnCallChanged(p.MicInUse, p.MicApp);
        if (rose && _s.PrivacyIndicator) _mgr.Submit(WidgetCards.Privacy(p));
    }

    private IslandRequest FocusCard(FocusSnapshot s) => WidgetCards.Focus(s, _focus.Toggle, _focus.Reset);

    private void OnFocusTick(FocusTick f)
    {
        var snap = f.Snapshot;
        _focusSnap = snap;
        bool show = _s.FocusTimer && snap.Run != FocusRun.Idle;
        _focusBadge = show ? Formatters.Clock(snap.Remaining) : null; _focusDim = snap.Run == FocusRun.Paused;
        UpdateBadge();
        var card = FocusCard(snap);
        if (_island.IsShowingWidget(IslandKind.Focus)) _island.RefreshWidget(card);
        else if (f.Reason is "started" or "paused" or "resumed" or "reset") _mgr.Show(card, false);
    }

    /// <summary>Builds the current card for a widget (used by the tray menu and mouse-wheel paging). Never fabricates data.</summary>
    private IslandRequest? BuildCard(IslandKind k)
    {
        switch (k)
        {
            case IslandKind.Battery:
                return _s.BatteryWidget ? WidgetCards.Battery(_battery.Read(), "update") : WidgetCards.Disabled(k, "Battery widget");
            case IslandKind.Network:
                if (!_s.NetworkWidget) return WidgetCards.Disabled(k, "Network widget");
                return _speed != null ? WidgetCards.NetSpeed(_speed, _netTrail) : WidgetCards.NetworkMeasuring(_network.Online, _network.NetworkKind, _network.NetworkName);
            case IslandKind.Weather:
                if (!_s.WeatherWidget) return WidgetCards.Disabled(k, "Weather widget");
                var wc = WeatherCard(_weather.Latest, _weather.LastError);
                return _weather.Latest != null && wc.Action1.Length == 0 ? wc with { Action1 = "Rain map", OnAction1 = () => ShowRainMap(false) } : wc;
            case IslandKind.Clipboard:
                if (!_s.ClipboardPreview) return WidgetCards.Disabled(k, "Clipboard preview");
                if (_clip.Latest is { } t) return WidgetCards.Clipboard(t, () => _clip.CopyAgain(t));
                return new IslandRequest(IslandKind.Clipboard, 1, "clip:none", 4, "Nothing copied yet", "Copy some text to preview it", Glyph: "\uE8C8");
            case IslandKind.Focus:
                return _s.FocusTimer ? FocusCard(_focus.Snapshot) : WidgetCards.Disabled(k, "Focus timer");
            case IslandKind.SystemStats:
                if (!_s.SystemWidget) return WidgetCards.Disabled(k, "System widget");
                return _sysStats.Fresh is { } st ? WidgetCards.SystemStats(st) : WidgetCards.SystemMeasuring();
            case IslandKind.Update:
                return UpdateCard();
            case IslandKind.Launcher:
                return _s.LauncherEnabled ? LauncherCard() : WidgetCards.Disabled(k, "App launcher");
            case IslandKind.Brightness:
                if (!_s.BrightnessWidget) return WidgetCards.Disabled(k, "Brightness widget");
                _bright.Refresh();
                return BrightnessCard();
            case IslandKind.GpuStats:
                if (!_s.GpuWidget) return WidgetCards.Disabled(k, "GPU widget");
                return _gpu.Fresh is { } gs ? WidgetCards.Gpu(gs) : WidgetCards.GpuMeasuring(_gpu.Unavailable);
            case IslandKind.MouseBattery:
                return _s.MouseBatteryWidget ? DeviceCard(DeviceKind.Mouse) : WidgetCards.Disabled(k, "Mouse battery widget");
            case IslandKind.HeadsetBattery:
                return _s.HeadsetBatteryWidget ? DeviceCard(DeviceKind.Headset) : WidgetCards.Disabled(k, "Headphones battery widget");
            case IslandKind.History:
                return _s.NotificationHistoryEnabled ? HistoryCard() : WidgetCards.Disabled(k, "Notification history");
            case IslandKind.Calendar: return CalendarCard(false);
            case IslandKind.Shelf: return _s.ShelfEnabled ? ShelfCard(false) : WidgetCards.Disabled(k, "File shelf");
            case IslandKind.Timer: return _s.QuickTimerEnabled ? TimerCard() : WidgetCards.Disabled(k, "Quick timer");
            case IslandKind.Football:
                if (!_s.FootballEnabled || _s.FootballLeagues.Count == 0) return WidgetCards.Disabled(k, "Live football");
                _fbTable = false; _football.Poke(); return FootballCard();
            case IslandKind.Thermal: return _s.ThermalWidget ? MoreCards.Thermal(_thermal.Latest) : WidgetCards.Disabled(k, "Temperatures");
            case IslandKind.Summary: return SummaryCard(_usage.Today());
            case IslandKind.Discord: return VoiceCard();
        }
        return null;
    }

    private void WidgetCommand(string cmd)
    {
        switch (cmd)
        {
            case "battery": _mgr.Show(BuildCard(IslandKind.Battery), false); break;
            case "network": _mgr.Show(BuildCard(IslandKind.Network), false); break;
            case "weather": _mgr.Show(BuildCard(IslandKind.Weather), false); break;
            case "weather-hot": case "weather-cold": case "weather-rain": case "weather-mild": DemoWeather(cmd); break;
            case "tuck": _island.PreviewTuck(); break;
            case "ticker-edge": DemoTicker(); break;
            case "mood-ok": case "mood-busy": case "mood-hot": case "mood-ram": case "mood-tired": DemoMood(cmd); break;
            case "clipboard": _mgr.Show(BuildCard(IslandKind.Clipboard), false); break;
            case "focus": _mgr.Show(BuildCard(IslandKind.Focus), false); break;
            case "system": _mgr.Show(BuildCard(IslandKind.SystemStats), false); break;
            case "history": _mgr.Show(BuildCard(IslandKind.History), false); break;
            case "perf": RunPerf(); break;
            case "update": _mgr.Show(BuildCard(IslandKind.Update), false); break;
            case "launcher": _mgr.Show(BuildCard(IslandKind.Launcher), false); break;
            case "brightness": _mgr.Show(BuildCard(IslandKind.Brightness), false); break;
            case "gpu": _mgr.Show(BuildCard(IslandKind.GpuStats), false); break;
            case "mouse": _mgr.Show(BuildCard(IslandKind.MouseBattery), false); break;
            case "headset": _mgr.Show(BuildCard(IslandKind.HeadsetBattery), false); break;
            case "calendar": _mgr.Show(BuildCard(IslandKind.Calendar), false); break;
            case "shelf": _mgr.Show(BuildCard(IslandKind.Shelf), false); break;
            case "timer": _mgr.Show(BuildCard(IslandKind.Timer), false); break;
            case "timer-stop": StopTimer(); break;
            case "football": _mgr.Show(BuildCard(IslandKind.Football), true); break;
            case "thermal": _mgr.Show(BuildCard(IslandKind.Thermal), false); break;
            case "fx-demo": FxDemo(); break;
            case "ticker": _island.Collapse(); DemoCompact(); break;
            case "split": DemoSplit(true); break;
            case "bug": DemoSplit(false); break;
            case "skins": DemoSkins(); break;
            case "control": OpenControl(); break;
            case "snap": Logger.Info("Snapshot: " + _island.SaveSnapshot(System.IO.Path.Combine(Logger.Dir, "island.png"))); break;
            case "team": ShowTeam(false); break;
            case "predictions": ShowPredictions(); break;
            case var oc when oc.StartsWith("occasion", StringComparison.Ordinal): DemoOccasion(oc); break;
            case var sk when sk.StartsWith("sky-", StringComparison.Ordinal): DemoSky(sk); break;
            case var vc when vc.StartsWith("veins-", StringComparison.Ordinal): _island.DemoVeins(vc[6..]); break;
            case "rainmap": ShowRainMap(false); break;
            case "rainmap-demo": ShowRainMap(true); break;
            case "centre": if ((_tickerMatch is { Live: true } tm ? tm : AllMatches().FirstOrDefault(m => m.Live)) is { } cm) ShowMatchCentre(Fresh(cm)); break;
            case "freeram": ShowFreeRam(); break;
            case "netuse": WhoUsesTheInternet(); break;
            case "lights": TestLights(); break;
            case "reel": StudioReel(); break;
            case "tour": case "tour-test": case "tour-looks": case "tour-extra": case "tour-shots": case "tour-shots-cards": case "tour-film": case "tour-film-long": case "tour-swap": StudioTour(cmd); break;
            case "perf-idle": case "perf-music": case "perf-game": case "perf-player": DemoPerf(cmd); break;
            case "settings": ShowSettings(); break;
            case "summary": _mgr.Show(BuildCard(IslandKind.Summary), false); break;
            case "discord": _mgr.Show(BuildCard(IslandKind.Discord), true); break;
            case "note": OpenQuickInput(); break;
            case "table": _mgr.Show(BuildCard(IslandKind.Football), true); ShowTable(); break;
            case "goal-draw": DemoGoalDraw(); break;
            case "goal-draw-top": DemoGoalDraw("top"); break;
            case "goal-draw-mid": DemoGoalDraw("mid"); break;
            case "goal-draw-pen": DemoGoalDraw("pen"); break;
            case "goal-draw-fk": DemoGoalDraw("fk"); break;
            case "goal-draw-corner": DemoGoalDraw("corner"); break;
            case "goal-draw-throw": DemoGoalDraw("throw"); break;
            case "goal-draw-counter": DemoGoalDraw("counter"); break;
            case "replay": _island.ReplayDrawing(); break;
            case "screen-veins": case "dust": DemoScreenFx(cmd); break;
            case "galaxy": _island.PreviewGalaxy(); break;
            case "morph-ball": _island.PreviewMorph(Views.MorphShape.Ball); break;
            case "morph-bell": _island.PreviewMorph(Views.MorphShape.Bell); break;
            case "shot-map": DemoShotMap(); break;
            case "clasico": DemoDerby(); break;
            case "league-sim": OpenLeagueLab(false); break;
            case "league-race": OpenLeagueLab(true); break;
            case "ask": OpenAsk(); break;
            case var aq when aq.StartsWith("ask:", StringComparison.Ordinal): OpenAsk(aq[4..]); break;
            case "doctor": ShowDoctorNow(); break;
            case "crash-demo": DemoCrash(); break;
            case "dashboard": ToggleDashboard(); break;
            case "dashboard-demo": DemoDashboard(); break;
            case "summarize": SummarizeNow(); break;
            case "summary-demo": DemoSummary(); break;
            case "danger": DemoDanger(); break;
            case "notes": OpenNotes(); break;
            case "look-next": _lookBump++; UpdateLook(true); break;
            case var c when c.StartsWith("timer-", StringComparison.Ordinal):
                if (QuickTimerState.TryParse(c.Substring(6), out var len)) StartTimer(len);
                break;
            case "focus-toggle": _focus.Toggle(); break;
            case "wheel": OpenGameWheel(); break;
            case "player": _mgr.Show(null, true); break;
            case "where": _island.LogWhere(); break;
            case "wheel-demo": DemoWheel(); break;
            case "room": ToggleRoom(); break;
            case "room-demo": DemoRoom(); break;
            case "memory": OpenMemory(); break;
            case "memory-demo": DemoMemory(); break;
            case "linkcheck": OpenLinkBox(); break;
            case var lb when lb.StartsWith("linkbox:", StringComparison.Ordinal): OpenLinkBox(lb[8..]); break;
            case var lk when lk.StartsWith("link-demo", StringComparison.Ordinal): DemoLink(lk); break;
            case "claude-demo": DemoClaude(false); break;
            case "claude-wait-demo": DemoClaude(true); break;
            case "downloads": ShowDownloads(); break;
            case "iftar": ShowIftar(false); break;
            case "iftar-demo": ShowIftar(true); break;
            case "garden": _mgr.Show(GardenCard(false), false); break;
            case "garden-demo": DemoGarden(); break;
            case "focus-reset": _focus.Reset(); break;
        }
    }

    /// <summary>Mouse wheel over the island: media page, then every enabled widget.</summary>
    private void CyclePage(int dir)
    {
        var pages = new System.Collections.Generic.List<IslandKind?> { null };
        if (_s.BatteryWidget) pages.Add(IslandKind.Battery);
        if (_s.NetworkWidget) pages.Add(IslandKind.Network);
        if (_s.WeatherWidget) pages.Add(IslandKind.Weather);
        if (_s.FocusTimer) pages.Add(IslandKind.Focus);
        if (_s.QuickTimerEnabled) pages.Add(IslandKind.Timer);
        if (_s.FootballEnabled && _s.FootballLeagues.Count > 0) pages.Add(IslandKind.Football);
        if (_s.ThermalWidget) pages.Add(IslandKind.Thermal);
        if (_voice != null) pages.Add(IslandKind.Discord);
        if (_calendar.Configured) pages.Add(IslandKind.Calendar);
        if (_s.ShelfEnabled && _shelf.Count > 0) pages.Add(IslandKind.Shelf);
        if (_s.ClipboardPreview) pages.Add(IslandKind.Clipboard);
        if (_s.SystemWidget) pages.Add(IslandKind.SystemStats);
        if (_s.LauncherEnabled) pages.Add(IslandKind.Launcher);
        if (_s.BrightnessWidget) pages.Add(IslandKind.Brightness);
        if (_s.GpuWidget) pages.Add(IslandKind.GpuStats);
        if (_s.MouseBatteryWidget) pages.Add(IslandKind.MouseBattery);
        if (_s.HeadsetBatteryWidget) pages.Add(IslandKind.HeadsetBattery);
        if (_s.NotificationHistoryEnabled) pages.Add(IslandKind.History);
        _page = Math.Clamp(_page, 0, pages.Count - 1);
        _page = ((_page + dir) % pages.Count + pages.Count) % pages.Count;
        var k = pages[_page];
        _mgr.Show(k == null ? null : BuildCard(k.Value), true);
    }

    private void HandleCommand(string[] p)
    {
        if (p.Length == 0) return;
        switch (p[0])
        {
            case "NOTIFY":
                _bus.Publish(new NotificationPosted(p.Length > 1 ? p[1] : "", p.Length > 2 ? p[2] : "", "cli", _s.NotificationSeconds));
                break;
            case "TIMER":
                if (p.Length > 1 && QuickTimerState.TryParse(p[1], out var tl)) StartTimer(tl);
                else Toast("Timer", "Try: --timer 10m, --timer 1h30m, --timer 90s");
                break;
            case "REMIND": _bus.Publish(new ReminderRequested(p.Length > 1 ? p[1] : "")); break;
            case "SETTINGS": ShowSettings(); break;
            case "WIDGET": if (p.Length > 1) WidgetCommand(p[1]); break;
            case "LAUNCH": if (p.Length > 1) LaunchByName(p[1]); break;
            case "UPDATE": _ = _update.CheckAsync(true); break;
            case "PERF": RunPerf(); break;
            case "PROFILE": if (p.Length > 1) SwitchProfile(p[1]); break;
            case "CLAUDE": OnClaude(p); break;
        }
    }

    // ------------------------------------------------------------------ calendar, shelf, timer, looks
    private IslandRequest CalendarCard(bool alert)
    {
        var next = _calendar.Upcoming(4);
        Action? join = next.Count > 0 && next[0].JoinUrl.Length > 0 ? () => OpenLink(next[0].JoinUrl) : null;
        return MoreCards.Calendar(next, DateTime.Now, _calendar.Configured, _calendar.Loaded, _calendar.LastError, join,
            () => _ = _calendar.RefreshAsync(), alert);
    }

    private static void OpenLink(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return;   // meeting links only, never local files
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Logger.Error("Open link failed", ex); }
    }

    private IslandRequest ShelfCard(bool dropping) => MoreCards.Shelf(_shelf.Items, dropping, CopyShelf, () =>
    {
        _shelf.Clear();
        _island.RefreshWidget(ShelfCard(false));
    });

    private void CopyShelf()
    {
        try
        {
            var col = new System.Collections.Specialized.StringCollection();
            col.AddRange(_shelf.Items.ToArray());
            Clipboard.SetFileDropList(col);
            Toast("Copied", $"{col.Count} item{(col.Count == 1 ? "" : "s")} - paste them in any folder");
        }
        catch (Exception ex) { Logger.Error("Shelf copy failed", ex); }
    }

    private void OnFilesDropped(string[] paths)
    {
        int added = _shelf.Add(paths);
        Logger.Info($"Shelf: {added} added, {_shelf.Count} total");
        _mgr.Show(ShelfCard(false), true);
    }

    private IslandRequest TimerCard() => MoreCards.Timer(_timer, DateTime.UtcNow,
        () => { _timer.Add(TimeSpan.FromMinutes(1), DateTime.UtcNow); OnTimerTick(); },
        StopTimer, () => StartTimer(TimeSpan.FromMinutes(5)), () => StartTimer(TimeSpan.FromMinutes(10)));

    private void StartTimer(TimeSpan length)
    {
        if (!_s.QuickTimerEnabled) { Toast("Quick timer", "Turn it on in Settings > Widgets"); return; }
        _timer.Start(length, DateTime.UtcNow);
        _timerTick.Start();
        _mgr.Show(TimerCard(), false);
        UpdateBadge();
    }

    private void StopTimer()
    {
        _timer.Stop(); _timerTick.Stop();
        if (_island.IsShowingWidget(IslandKind.Timer)) _island.RefreshWidget(TimerCard());
        UpdateBadge();
    }

    private void OnTimerTick()
    {
        var now = DateTime.UtcNow;
        string label = Formatters.Clock(_timer.Total);
        if (_timer.TakeFinished(now))
        {
            _timerTick.Stop();
            Play(Cue.Timer);
            _bus.Publish(new NotificationPosted("Time's up", $"{label} timer finished", "timer", 10));
        }
        if (_island.IsShowingWidget(IslandKind.Timer)) _island.RefreshWidget(TimerCard());
        UpdateBadge();
    }

    /// <summary>Live Activities in priority order: focus, quick timer, my live match, a kick-off countdown, a meeting about to start,
    /// the Discord call. The first one is the badge inside the island, the second splits off as a bubble beside it.</summary>
    private void UpdateBadge()
    {
        if (_studio) return;
        var acts = new List<LiveActivity?>();
        var now = DateTime.UtcNow;
        if (_onCall && _callStart is { } cs)
        {
            // meeting timer: the calendar's title when a meeting is on now, else "On call"; elapsed time beside it
            var meeting = _calendar.Configured ? _calendar.Upcoming(3).FirstOrDefault(o => o.Start <= DateTime.Now && o.End > DateTime.Now) : null;
            string label = meeting != null ? Formatters.Truncate(meeting.Summary, 16) : "On call";
            acts.Add(new LiveActivity("call", $"{label} {Formatters.Clock(DateTime.UtcNow - cs)}", -1, 0xFFFF453A, Glyph: "🎙", Pulse: true, Opens: IslandKind.Discord));
        }
        if (_focusBadge != null) acts.Add(new LiveActivity("focus", _focusBadge, -1, 0xFF5AC8FA, Glyph: "🎯", Opens: IslandKind.Focus));
        if (_iftarChip != null) acts.Add(_iftarChip);
        if (_downloads.Count > 0 && _s.DownloadCards)
            acts.Add(new LiveActivity("download", LiveDownloads.Chip(_downloads), -1, 0xFF4C9DFF, Glyph: "⬇", Opens: IslandKind.Shelf));
        if (_timer.Running) acts.Add(new LiveActivity("timer", Formatters.Clock(_timer.Remaining(now)), 1 - _timer.Fraction(now), 0xFFFF9F0A, Glyph: "⏱", Opens: IslandKind.Timer));
        if (_games.Current is { } gs)
            acts.Add(new LiveActivity("game", GameCenter.Chip(now - gs.StartUtc, gs.LastHottest, gs.LastPing), -1, 0xFFBF5AF2, Glyph: "🎮", Opens: IslandKind.Thermal));
        if (_s.FootballEnabled && _s.FootballTicker)
        {
            // live scores ticker: my match and the other live matches of its league take turns, the minute ticks between polls
            var lineup = LiveTicker.Lineup(AllMatches().ToList(), _s.FootballLeagues, _s.FootballTeams);
            if (lineup.Count > 0)
            {
                bool mineFirst = Football.IsFollowed(lineup[0], _s.FootballTeams);
                var lm = lineup[LiveTicker.Index(lineup.Count, mineFirst, now)];
                // a goal just went in: that match stays on the island for a while, whatever its turn in the rotation
                if (now < _goalFocusUntil && lineup.FirstOrDefault(x => x.Id == _goalFocusId) is { } gm) lm = gm;
                _tickerMatch = lm;
                acts.Add(new LiveActivity("match", LiveTicker.Text(lm, now - _fbPolledAt), -1, lm.HomeArgb, Crest(lm), true, IslandKind.Football, "⚽", ScoreBugData.ForScore(lm, now - _fbPolledAt)));
            }
            bool tick = lineup.Count > 0;
            if (tick && !_tickerTick.IsEnabled) _tickerTick.Start(); else if (!tick && _tickerTick.IsEnabled) _tickerTick.Stop();
        }
        else if (_s.FootballEnabled && LiveBadgeMatch() is { } lm)
            acts.Add(new LiveActivity("match:" + lm.Id, $"{lm.HomeTag} {lm.HomeScore}-{lm.AwayScore} {lm.AwayTag}", -1, lm.HomeArgb, Crest(lm), true, IslandKind.Football, "⚽", ScoreBugData.ForScore(lm, now - _fbPolledAt)));
        if (_s.FootballEnabled && _s.FootballPrematch && PrematchBadgeMatch() is { } pm)
        {
            double mins = (pm.StartUtc - now).TotalMinutes, win = Math.Clamp(_s.FootballPrematchMinutes, 1, 120);
            acts.Add(new LiveActivity("pre:" + pm.Id, $"{pm.HomeTag}\u2013{pm.AwayTag} {Math.Max(1, Math.Ceiling(mins))}m", Math.Clamp(1 - mins / win, 0, 1), Leagues.Find(pm.LeagueId).Argb, Crest(pm), false, IslandKind.Football, "⚽", ScoreBugData.ForComing(pm, $"{Math.Max(1, Math.Ceiling(mins))}m")));
        }
        bool meetingDim = false;
        if (_calendar.Configured)
        {
            var n = _calendar.Upcoming(1);
            if (n.Count > 0)
            {
                double mins = (n[0].Start - DateTime.Now).TotalMinutes;
                if (mins is > 0 and <= 15) acts.Add(new LiveActivity("meet", $"{Math.Ceiling(mins)}m", 1 - mins / 15, 0xFFFF375F, Glyph: "📅", Opens: IslandKind.Calendar));
                else if (mins <= 0 && n[0].End > DateTime.Now) { acts.Add(new LiveActivity("meet", "now", -1, 0xFFFF375F, Glyph: "📅", Opens: IslandKind.Calendar)); meetingDim = true; }
            }
        }
        // match day: my team plays later today -> a quiet reminder with the kick-off time (lowest priority)
        if (_s.FootballEnabled && !string.IsNullOrWhiteSpace(_s.FootballTeams)
            && AllMatches().Where(m => m.State == "pre" && m.StartUtc.ToLocalTime().Date == DateTime.Today && Football.IsFollowed(m, _s.FootballTeams)).OrderBy(m => m.StartUtc).FirstOrDefault() is { } md
            && (md.StartUtc - now).TotalMinutes > Math.Clamp(_s.FootballPrematchMinutes, 1, 120))
            acts.Add(new LiveActivity("matchday:" + md.Id, $"{md.HomeTag}\u2013{md.AwayTag} {Formatters.Time(md.StartUtc.ToLocalTime())}", -1, Leagues.Find(md.LeagueId).Argb, Crest(md), false, IslandKind.Football, "⚽", ScoreBugData.ForComing(md, Formatters.Time(md.StartUtc.ToLocalTime()))));
        if (_voice != null)
        {
            var talk = _voice.Speakers.FirstOrDefault();
            acts.Add(new LiveActivity("discord", talk?.Name ?? $"{_voice.Members.Count} in call", -1, 0xFF5865F2, talk?.AvatarUrl ?? "", talk != null, IslandKind.Discord, "🎧"));
        }
        var (badge, bubble) = LiveActivities.Split(acts);
        bool dim = badge?.Id == "focus" ? _focusDim : badge?.Id == "meet" && meetingDim;
        bool pic = badge != null && badge.ImageKey.Length > 0;
        _island.SetScoreBug(badge?.Bug, badge?.Bug == null ? null : () => OpenActivity(badge));
        _island.SetCompactBadge(badge == null ? null : (!pic && badge.Glyph.Length > 0 && badge.Id != "focus" ? badge.Glyph + " " : "") + badge.Text, dim);
        SetBadgeIcon(pic ? badge!.ImageKey : "");
        SetBubble(bubble);
    }

    /// <summary>The crest to show for a match: my team's when I follow one of the two, else the home team's.</summary>
    private string Crest(FootballMatch m)
    {
        bool homeMine = Football.IsFollowed(m with { Away = "", AwayTag = "" }, _s.FootballTeams);
        bool away = !homeMine && Football.IsFollowed(m, _s.FootballTeams);
        return FootballMatch.LogoUrl(away ? m.AwayId : m.HomeId);
    }

    private string _badgeImg = "";
    private void SetBadgeIcon(string url)
    {
        if (url == _badgeImg) return;
        _badgeImg = url;
        if (url.Length == 0) { _island.SetCompactBadgeIcon(null); return; }
        async void Load()
        {
            try { if (await FootballImages.ImageAsync(url, 48) is { } img && _badgeImg == url) _island.SetCompactBadgeIcon(img); }
            catch (Exception ex) { Logger.Info("Badge icon failed: " + ex.GetType().Name); }
        }
        Load();
    }

    private string _bubbleImg = "";
    private void SetBubble(LiveActivity? a)
    {
        Action? click = a == null ? null : () => OpenActivity(a);
        _island.SetBubble(a, null, click);
        if (a == null || a.ImageKey.Length == 0) { _bubbleImg = ""; return; }
        string key = a.ImageKey;
        _bubbleImg = key;
        async void Load()
        {
            try { if (await FootballImages.ImageAsync(key, 48) is { } img && _bubbleImg == key) _island.SetBubble(a, img, click); }
            catch (Exception ex) { Logger.Info("Bubble image failed: " + ex.GetType().Name); }
        }
        Load();
    }

    // ------------------------------------------------------------------ Discord voice and the evening recap
    // ------------------------------------------------------------------ quick input (Ctrl+Alt+N) and the focus guard
    private FocusSnapshot? _focusSnap;
    private readonly Dictionary<string, DateTime> _guardNudges = new();
    private QuickInputWindow? _quick;
    private static string NotesPath => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCDynamicIsland", "notes.txt");

    /// <summary>A small box above the island: "10m stretch" / "18:30 call mum" becomes a reminder, anything else a note.</summary>
    private void OpenQuickInput()
    {
        if (!_s.QuickInput) return;
        if (_quick != null) { _quick.Activate(); return; }
        _quick = new QuickInputWindow(_island.PillScreenRect(), IslandPlacement.IsBottom(_s.EffectivePosition), _island.WorkAreaDips(), IslandPlacement.Horizontal(_s.EffectivePosition));
        _quick.Submitted += text =>
        {
            if (ReminderParser.TryParse(text, DateTime.Now, out _)) { _reminders.Add(text); return; }
            try
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(NotesPath)!);
                System.IO.File.AppendAllText(NotesPath, $"{DateTime.Now:yyyy-MM-dd HH:mm}  {text}{Environment.NewLine}");
                _mgr.Submit(new IslandRequest(IslandKind.Notification, 2, "note:" + DateTime.Now.Ticks, 4, "Note saved", Formatters.Truncate(text, 60), Glyph: ""));
            }
            catch (Exception ex) { Logger.Error("Saving note failed", ex); }
        };
        _quick.Closed += (_, _) => _quick = null;
        _quick.Show();
    }

    /// <summary>Notes typed with Ctrl+Alt+N (tray > Widgets > Notes opens them).</summary>
    private void OpenNotes()
    {
        try
        {
            if (!System.IO.File.Exists(NotesPath)) { System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(NotesPath)!); System.IO.File.WriteAllText(NotesPath, ""); }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(NotesPath) { UseShellExecute = true });
        }
        catch (Exception ex) { Logger.Error("Opening notes failed", ex); }
    }

    // ------------------------------------------------------------------ Island IQ, Smart Awareness, appointments
    private static IslandIQ LoadIq()
    {
        try { return IslandIQ.FromJson(System.IO.File.Exists(IqPath) ? System.IO.File.ReadAllText(IqPath) : null); }
        catch { return new IslandIQ(); }
    }

    private void SaveIq()
    {
        try { System.IO.File.WriteAllText(IqPath, _iq.ToJson()); } catch (Exception ex) { Logger.Error("Saving Island IQ failed", ex); }
    }

    /// <summary>What you're doing now (game, film, deep work, call): changes what pops up and the pill's style. Leaving a game you played
    /// for a while shows what was held back.</summary>
    private void UpdateActivity()
    {
        var m = _s.SmartAwareness ? Awareness.Classify(_fgProcess, _onCall, NativeMethods.IdleSeconds()) : ActivityMode.Normal;
        if (m == _activity) return;
        var was = _activity; var since = _activitySince;
        _activity = m; _activitySince = DateTime.UtcNow;
        _island.SetActivityMode(m);
        if (SmartGlow.ActivityArgb(m) is var ga and not 0) _island.Glow(Color.FromRgb((byte)(ga >> 16), (byte)(ga >> 8), (byte)ga), GlowKind.Tint);
        else _island.ClearTint();
        Logger.Info($"Activity: {m}");
        if (m == ActivityMode.Gaming) _playDigest.Clear();
        if (was == ActivityMode.Gaming && _playDigest.Any && !_s.GameCenter)
        {
            var played = DateTime.UtcNow - since;
            var lines = _playDigest.Lines();
            _mgr.Submit(WelcomeBackCard(_playDigest.Headline(), lines, "") with
            {
                Key = "played:" + DateTime.Now.Ticks,
                Title = "While you were playing" + (played.TotalMinutes >= 1 ? " · " + Formatters.Duration(played) : ""),
                Glyph = "\uE7FC",
            });
            _playDigest.Clear();
        }
    }

    /// <summary>A message with a time in it ("tomorrow at 8", "الخميس الساعة 9 بالليل") offers to add it to your calendar or remind you.</summary>
    private void SuggestAppointment(NotificationPosted n)
    {
        var a = AppointmentParser.Find(n.Title + " " + n.Message, DateTime.Now);
        if (a == null || !_apptSeen.Add(n.Source + "|" + a.Start.ToString("O"))) return;
        string when = a.Start.Date == DateTime.Today ? "Today" : a.Start.Date == DateTime.Today.AddDays(1) ? "Tomorrow" : a.Start.ToString("ddd d MMM", System.Globalization.CultureInfo.InvariantCulture);
        string title = $"{n.Source}: {n.Title}";
        _mgr.Submit(new IslandRequest(IslandKind.Summary, 2, "appt:" + a.Start.Ticks, 12, "Add to calendar?",
            $"{when} {Formatters.Time(a.Start)} \u00B7 from {n.Title}", Glyph: "\uE787", Body: n.Message.Length > 0 ? n.Message : n.Title,
            Action1: "Add", OnAction1: () => AddToCalendar(a, title, n.Message),
            Action2: "Remind me", OnAction2: () => _reminders.AddItem(new ReminderItem(a.Start.AddMinutes(-15), $"{n.Title} at {Formatters.Time(a.Start)}")),
            Motion: "swing"));
    }

    /// <summary>Opens the event in your calendar app (an .ics file): you save it there yourself.</summary>
    private void AddToCalendar(Appointment a, string title, string note)
    {
        try
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PCDynamicIsland");
            System.IO.Directory.CreateDirectory(dir);
            string file = System.IO.Path.Combine(dir, $"event-{a.Start:yyyyMMdd-HHmm}.ics");
            System.IO.File.WriteAllText(file, AppointmentParser.Ics(a, title, note, DateTime.UtcNow));
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true });
        }
        catch (Exception ex) { Logger.Error("Add to calendar failed", ex); }
    }

    /// <summary>One gentle nudge when a chat / social / game app comes to the front during a focus session.</summary>
    private void GuardFocus(AppThemeChanged a)
    {
        bool running = _s.FocusGuardEnabled && _s.FocusTimer && _focusSnap is { Run: FocusRun.Running, Phase: FocusPhase.Work };
        if (!FocusGuard.ShouldNudge(a.Process, running, DateTime.UtcNow, _guardNudges)) return;
        _mgr.Submit(new IslandRequest(IslandKind.Notification, 2, "guard:" + a.Process, 5, $"Still focusing? {Formatters.Clock(_focusSnap!.Remaining)} left",
            $"{a.Theme.Name} can wait - you're doing great", Glyph: ""));
    }

    // ------------------------------------------------------------------ things the island does by itself
    private IslandRequest BreakCard(TimeSpan streak) => new(IslandKind.Timer, 2, "break:" + DateTime.Now.ToString("HHmm"), 12,
        "Time for a short break", $"{Formatters.Duration(streak)} without a pause - stand up, look far away, drink water",
        Glyph: "", Action1: "5 min break", OnAction1: () => { StartTimer(TimeSpan.FromMinutes(5)); _mgr.Show(null, false); _island.Collapse(); },
        Action2: "Later", OnAction2: () => { _assist.SnoozeBreak(TimeSpan.FromMinutes(15)); _mgr.Show(null, false); _island.Collapse(); });

    private IslandRequest MorningCard()
    {
        var local = DateTime.Now;
        var meetings = _calendar.Configured ? _calendar.Upcoming(8).Where(o => o.Start.Date == local.Date).Select(o => (o.Start, o.Summary)).ToList() : new List<(DateTime, string)>();
        var mine = _s.FootballEnabled ? AllMatches().Where(m => m.State == "pre" && m.StartUtc.ToLocalTime().Date == local.Date
            && (Football.IsFollowed(m, _s.FootballTeams) || string.IsNullOrWhiteSpace(_s.FootballTeams))).OrderBy(m => m.StartUtc).ToList() : new List<FootballMatch>();
        int rem = _reminders.Pending.Count(r => r.Due.Date == local.Date);
        var lines = MorningBrief.Lines(_weather.Latest, meetings, mine, rem, local);
        return new IslandRequest(IslandKind.Weather, 2, "morning:" + local.ToString("yyyyMMdd"), 14, MorningBrief.Greeting(local), lines[0],
            Glyph: "☀", EmojiGlyph: true, Body: string.Join("\n", lines.Skip(1)), Expandable: lines.Count > 3,
            Fx: new FxSpec(local.Hour < 8 ? FxKind.Sun : FxKind.Cloud));
    }

    private void OnDownload(DownloadFinished d)
    {
        if (!_s.DownloadCards) return;
        string name = System.IO.Path.GetFileName(d.Path);
        if (_s.ShelfEnabled) _shelf.Add(new[] { d.Path });          // ready to drag straight out of the island
        Play(Cue.Pop);
        _island.Glow(Color.FromRgb(0x0A, 0x84, 0xFF), GlowKind.Sweep);
        _lights.Trigger(LightCue.Success, new Rgb(0x0A, 0x84, 0xFF));
        _mgr.Submit(new IslandRequest(IslandKind.Shelf, 2, "dl:" + d.Path, 9, Formatters.Truncate(name, 38),
            $"{Downloads.Kind(d.Path)} · {Formatters.Size(d.Size)} · downloaded" + (_s.ShelfEnabled ? " · drag it from the icon" : ""), Glyph: "",
            Action1: "Open", OnAction1: () => Launch(d.Path, null),
            Action2: "Show", OnAction2: () => Launch("explorer.exe", $"/select,\"{d.Path}\""), Progress: 1, Tint: Color.FromRgb(0x0A, 0x84, 0xFF)));
    }

    private static void Launch(string file, string? args)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true, Arguments = args ?? "" }); }
        catch (Exception ex) { Logger.Error("Launch failed", ex); }
    }

    private bool _netChipOn;
    private void SetNetChip(NetworkSpeed? n)
    {
        if (_studio) return;                         // recording the reel: no live network numbers in the pill
        var chip = CompactChips.Network(n, _s.NetworkLiveChip, _s.NetChipSmart, _netChipOn);
        _netChipOn = chip != null;
        _island.SetCompactNetwork(chip);
    }

    // ------------------------------------------------------------------ sounds
    /// <summary>Plays one of the island's own sounds if the moment allows it (not on a call, not at night, not while away...).</summary>
    private void Play(Cue c)
    {
        var (play, gain) = SoundCues.Decide(c, _s.SoundCues, _onCall, _focusSnap is { Run: FocusRun.Running }, _away, DateTime.Now.Hour, _s.QuietHoursStart, _s.QuietHoursEnd);
        if (!play || !SoundCues.NotRepeated(c, DateTime.UtcNow, _cueLast)) return;
        double vol = Math.Clamp(_s.SoundVolume, 0, 100) / 100.0 * gain;
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try { using var ms = new System.IO.MemoryStream(SoundCues.Wav(c, vol)); using var p = new System.Media.SoundPlayer(ms); p.PlaySync(); }
            catch (Exception ex) { Logger.Info("Sound cue failed: " + ex.GetType().Name); }
        });
    }

    // ------------------------------------------------------------------ away mode
    private void OnAway(AwayChanged a)
    {
        if (a.Away) { _away = true; _awayDigest.Clear(); return; }
        _away = false;
        if (!_awayDigest.Any) return;
        var lines = _awayDigest.Lines();
        string took = a.Duration.TotalMinutes >= 1 ? " · " + Formatters.Duration(a.Duration) : "";
        _mgr.Submit(WelcomeBackCard(_awayDigest.Headline(), lines, took));
        Play(Cue.Welcome);
        _awayDigest.Clear();
    }

    private IslandRequest WelcomeBackCard(string headline, IReadOnlyList<string> lines, string took) =>
        new(IslandKind.Summary, 3, "away:" + DateTime.Now.Ticks, 15, "While you were away" + took, headline,
            Glyph: "\uE823", Body: string.Join("\n", lines), Expandable: lines.Count > 2,
            Action1: lines.Count > 0 ? "History" : "", OnAction1: () => _mgr.Show(BuildCard(IslandKind.History), true));

    // ------------------------------------------------------------------ calls, smart clipboard, learned habits, care
    private void OnCallChanged(bool on, string app)
    {
        _onCall = on;
        UpdateActivity();
        if (on) { _callStart = DateTime.UtcNow; _missed.Clear(); _callTick.Start(); }
        else
        {
            _callTick.Stop();
            var dur = _callStart is { } s ? DateTime.UtcNow - s : TimeSpan.Zero;
            _callStart = null;
            if (_missed.Count > 0 && _s.AutoQuietOnCall)
            {
                var lines = _missed.ToList(); _missed.Clear();
                _mgr.Submit(new IslandRequest(IslandKind.Summary, 3, "missed:" + DateTime.Now.Ticks, 12,
                    "While you were on the call", lines[0] + (dur.TotalMinutes >= 1 ? $"  ·  call {Formatters.Duration(dur)}" : ""),
                    Glyph: "\uE81C", Body: string.Join("\n", lines.Skip(1))));
            }
        }
        if (_s.CallDucking) _volume.Duck(on, app);
        UpdateBadge();
    }

    /// <summary>Copied something useful? A meeting link, a one-time code, a tracking number, a price in another currency, an English
    /// sentence (translation only when switched on). Returns true when a smart card was shown.</summary>
    private bool SmartClipCard(string text)
    {
        var c = SmartClip.Analyze(text);
        switch (c.Kind)
        {
            case ClipKind.Article:
                _mgr.Submit(new IslandRequest(IslandKind.Clipboard, 2, "clip:article:" + c.Value.GetHashCode(), 8, "Article link copied", Formatters.Truncate(c.Value, 52),
                    Glyph: "\uE8A5", Action1: "Summarize", OnAction1: () => SummarizeNow(c.Value)));
                return true;
            case ClipKind.Meeting:
                _mgr.Submit(new IslandRequest(IslandKind.Clipboard, 3, "clip:meet:" + c.Value, 10, $"{c.Extra} link copied", Formatters.Truncate(c.Value, 48),
                    Glyph: "\uE8AA", Action1: "Join", OnAction1: () => Launch(c.Value, null)));
                return true;
            case ClipKind.Otp:
                string spaced = c.Value.Length == 6 ? c.Value[..3] + " " + c.Value[3..] : c.Value;
                _mgr.Submit(new IslandRequest(IslandKind.Clipboard, 3, "clip:otp:" + c.Value, 20, spaced, "Verification code · copied, ready to paste",
                    Glyph: "\uE72E", Action1: "Copy code", OnAction1: () => { try { _clip.CopyAgain(c.Value); } catch { } }));
                return true;
            case ClipKind.Tracking:
                _mgr.Submit(new IslandRequest(IslandKind.Clipboard, 2, "clip:track:" + c.Value, 10, "Parcel tracking number", c.Value,
                    Glyph: "\uE7B8", Action1: "Track", OnAction1: () => Launch(c.Extra, null)));
                return true;
            case ClipKind.Money:
            {
                double amount = double.Parse(c.Value, System.Globalization.CultureInfo.InvariantCulture);
                string key = "clip:money:" + c.Value + c.Extra;
                async void Convert()
                {
                    var rate = await SmartServices.EgpRateAsync(c.Extra);
                    if (rate == null) return;
                    _mgr.Submit(new IslandRequest(IslandKind.Clipboard, 2, key, 8, $"{c.Value} {c.Extra}  {SmartClip.Convert(amount, rate.Value)}",
                        $"1 {c.Extra} = {rate.Value:0.##} EGP · today's rate", Glyph: "\uE8C7"));
                }
                Convert();
                return true;
            }
            case ClipKind.Translate when _s.ClipTranslate:
            {
                async void Translate()
                {
                    var ar = await SmartServices.TranslateAsync(c.Value);
                    if (ar == null) return;
                    _mgr.Submit(new IslandRequest(IslandKind.Clipboard, 2, "clip:tr:" + c.Value.GetHashCode(), 12, "Translation", Formatters.Truncate(c.Value, 50),
                        Glyph: "\uE8C1", Body: ar, Expandable: ar.Length > 90, Action1: "Copy", OnAction1: () => { try { _clip.CopyAgain(ar); } catch { } }));
                }
                Translate();
                return true;
            }
        }
        return false;
    }

    private IslandRequest HabitCard(HabitSuggestion h) => new(IslandKind.Launcher, 2, "habit:" + h.Title + DateTime.Now.Hour, 12, h.Title,
        string.Join(" · ", h.Apps.Select(a => a.Name)), Glyph: "\uE7C4",
        Action1: "Open all", OnAction1: () => { foreach (var a in h.Apps) Launch(a.Path, null); _mgr.Show(null, false); _island.Collapse(); },
        Action2: "Not now", OnAction2: () => { _mgr.Show(null, false); _island.Collapse(); });

    private IslandRequest FocusHourCard() => new(IslandKind.Focus, 2, "focushour:" + DateTime.Now.ToString("yyyyMMdd"), 12, "Your focus hour",
        "You usually do your best work around now - start a focus session?", Glyph: "\uE7C1",
        Action1: "Start", OnAction1: () => { _focus.Toggle(); _mgr.Show(null, false); _island.Collapse(); },
        Action2: "Not now", OnAction2: () => { _mgr.Show(null, false); _island.Collapse(); });

    private IslandRequest DiskCard(DiskLow d) => new(IslandKind.SystemStats, 3, "disk:" + d.Drive, 12, $"{d.Drive} is almost full · {Formatters.Size(d.Free)} left",
        d.OldDownloads > 500L * 1024 * 1024 ? $"Downloads holds {Formatters.Size(d.OldDownloads)} you haven't opened in a month" : "Storage settings can clean temporary files",
        Glyph: "\uEDA2", Action1: "Downloads", OnAction1: () => Launch(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"), null),
        Action2: "Clean up", OnAction2: () => Launch("ms-settings:storagesense", null));

    private IslandRequest VoiceCard()
    {
        if (_voice == null)
            return new IslandRequest(IslandKind.Discord, 2, "discord:none", 8, "Discord voice",
                _s.DiscordEnabled ? _discord.Status : "Turn it on in Settings > Discord (needs your own Discord app)", Glyph: "\uE720");
        return new IslandRequest(IslandKind.Discord, 2, "discord:" + _voice.ChannelId, 10, _voice.Name, $"{_voice.Members.Count} in the call",
            Action1: _voice.SelfMuted ? "Unmute" : "Mute", OnAction1: () => _ = _discord.MuteAsync(),
            Action2: _voice.SelfDeafened ? "Undeafen" : "Deafen", OnAction2: () => _ = _discord.DeafenAsync(), Voice: _voice);
    }

    private void OnVoice(DiscordVoiceChanged d)
    {
        bool joined = _voice == null && d.Room != null;
        _voice = _s.DiscordEnabled ? d.Room : null;
        if (joined) _mgr.Submit(VoiceCard() with { Priority = 3 });
        else if (_island.IsShowingWidget(IslandKind.Discord)) _island.RefreshWidget(VoiceCard());
        UpdateBadge();
    }

    private static IslandRequest SummaryCard(DaySummary d) =>
        new(IslandKind.Summary, 2, "summary:" + d.Date.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture) + ":" + Math.Round(d.ActiveMinutes), 14,
            "Your day", d.Headline, Glyph: "\uE9D9", Summary: d);

    // ------------------------------------------------------------------ football
    private IEnumerable<FootballMatch> AllMatches() => _football.ByLeague.Values.SelectMany(x => x);

    /// <summary>The live match shown in the compact island: one of my teams first, else (alerts for all) any live match.</summary>
    private FootballMatch? LiveBadgeMatch()
    {
        var live = AllMatches().Where(m => m.Live).ToList();
        return live.FirstOrDefault(m => Football.IsFollowed(m, _s.FootballTeams)) ?? (_s.FootballAlertAll && live.Count == 1 ? live[0] : null);
    }

    /// <summary>Next kick-off within the pre-match window: one of my teams, else (no team set, alerts for all) the earliest one.</summary>
    private FootballMatch? PrematchBadgeMatch()
    {
        var now = DateTime.UtcNow; int win = Math.Clamp(_s.FootballPrematchMinutes, 1, 120);
        var soon = AllMatches().Where(m => m.State == "pre" && (m.StartUtc - now).TotalMinutes is > 0 and var x && x <= win).OrderBy(m => m.StartUtc).ToList();
        return soon.FirstOrDefault(m => Football.IsFollowed(m, _s.FootballTeams))
            ?? (string.IsNullOrWhiteSpace(_s.FootballTeams) && _s.FootballAlertAll ? soon.FirstOrDefault() : null);
    }

    private readonly List<FootballPrematch> _preQueue = new();
    private DispatcherTimer? _preFlush;

    /// <summary>Countdown card before kick-off: my teams always (with the starting XIs); with no team set and alerts for all, matches kicking
    /// off together are gathered into one card.</summary>
    private void OnPrematch(FootballPrematch p)
    {
        if (!_s.FootballEnabled || !_s.FootballPrematch) return;
        if (Football.IsFollowed(p.Match, _s.FootballTeams)) { SubmitPrematch(MoreCards.Prematch(p.Match, p.Home, p.Away), p.Match); Play(Cue.Whistle); UpdateBadge(); return; }
        if (PrematchIfBig(p)) return;
        if (!string.IsNullOrWhiteSpace(_s.FootballTeams) || !_s.FootballAlertAll) return;
        _preQueue.Add(p);
        _preFlush ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _preFlush.Tick -= FlushPrematch; _preFlush.Tick += FlushPrematch;
        _preFlush.Stop(); _preFlush.Start();
    }

    private void FlushPrematch(object? sender, EventArgs e)
    {
        _preFlush?.Stop();
        if (_preQueue.Count == 0) return;
        var q = _preQueue.ToList(); _preQueue.Clear();
        if (q.Count == 1) SubmitPrematch(MoreCards.Prematch(q[0].Match, q[0].Home, q[0].Away), q[0].Match);
        else _mgr.Submit(MoreCards.PrematchGroup(q.Select(x => x.Match).ToList()));
        UpdateBadge();
    }

    // ---------------------------------------------------------------- score predictions
    /// <summary>The pre-match card with the guess button, then both teams' last five results filled in when they arrive.</summary>
    private async void SubmitPrematch(IslandRequest card, FootballMatch m)
    {
        card = MoreCards.WithGuess(card, _predictions.For(m.Id), () => OpenPredict(m, card));
        _mgr.Submit(card);
        try
        {
            if (await _football.SummaryJsonAsync(m.LeagueId, m.Id) is not { } json) return;
            var hf = TeamCenter.ParseForm(json, m.HomeTag); var af = TeamCenter.ParseForm(json, m.AwayTag);
            if (hf.Count == 0 && af.Count == 0) return;
            card = MoreCards.WithGuess(card, _predictions.For(m.Id), () => OpenPredict(m, card), hf, af);
            _mgr.Refresh(card);
        }
        catch (Exception ex) { Logger.Info("Pre-match form: " + ex.GetType().Name); }
    }

    private void OpenPredict(FootballMatch m, IslandRequest card)
    {
        if (!PredictionStore.IsOpen(m, DateTime.UtcNow)) { _mgr.Submit(MoreCards.Info("predict:closed", "Guessing closed at kick-off", $"{m.Home} v {m.Away}")); return; }
        _predictWin?.Close();
        _predictWin = new PredictWindow(m, _predictions.For(m.Id), _island.PillScreenRect(), IslandPlacement.IsBottom(_s.EffectivePosition), _island.WorkAreaDips(), IslandPlacement.Horizontal(_s.EffectivePosition));
        _predictWin.Saved += (h, a) =>
        {
            if (!_predictions.Guess(m, h, a, DateTime.UtcNow)) return;
            Play(Cue.Pop);
            var updated = MoreCards.WithGuess(card, _predictions.For(m.Id), () => OpenPredict(m, card), card.Match?.HomeForm, card.Match?.AwayForm);
            if (!_mgr.Refresh(updated)) _mgr.Submit(MoreCards.Info("predict:" + m.Id, $"Your guess: {m.HomeTag} {h}–{a} {m.AwayTag}", "Points at full time"));
        };
        _predictWin.Closed += (_, _) => _predictWin = null;
        _predictWin.Show();
    }

    private void ShowPredictions()
    {
        var wk = _predictions.Week(DateTime.Now);
        _mgr.Show(MoreCards.Predictions(wk, _predictions.All), true);
    }

    private async void OnFootballAlert(MatchChange c)
    {
        if (c.Kind is "goal" or "red") _ticker?.Flash(c.Match.Id, c.Kind == "goal" ? "GOAL" : "RED CARD");
        bool mine = Football.IsFollowed(c.Match, _s.FootballTeams);
        if (c.Kind == "scorer")
        {
            // the scorer of a goal already on show: fill the name and photo in, no second celebration
            if (!_s.FootballEnabled || c.Goal == null) return;
            var upd = MoreCards.Goal(c.Match, c.Goal);
            if (upd.Match != null && Football.IsFollowed(c.Goal.ForHome ? c.Match with { Away = "", AwayTag = "" } : c.Match with { Home = "", HomeTag = "" }, _s.FootballTeams))
                upd = upd with { Match = upd.Match with { Tag = "mine" } };
            _filled[upd.Key] = upd;
            _mgr.Refresh(WithBuildUp(upd));
            return;
        }
        if (!_s.FootballEnabled || (!_s.FootballAlertAll && !mine)) return;
        if (c.Kind == "yellow" && !mine) return;                 // yellow cards only from my team's matches
        if (c.Kind == "shootout") { StartShootout(c.Match); return; }
        // playing a game: the moment slides into the in-game bar (the island rests behind the game)
        if (BarOn && (mine || c.Kind is "goal" or "var") && GameBarLogic.Football(c) is { } gf) _bar!.Flash(gf);
        // RGB: the moment on the keys (my team's matches)
        bool homeMine = Football.IsFollowed(c.Match with { Away = "", AwayTag = "" }, _s.FootballTeams);
        switch (c.Kind)
        {
            case "yellow" when mine: _lights.Trigger(LightCue.YellowCard); break;
            case "red" when mine: _lights.Trigger(LightCue.RedCard); break;
            case "penmiss" when mine: _lights.Trigger(LightCue.Penalty, 0); break;
            case "fulltime" when mine:
                _lights.Trigger(LightCue.FullTime, LightShow.Result(c.Match, homeMine), LightShow.GoalColors(homeMine ? c.Match.HomeArgb : c.Match.AwayArgb));
                break;
        }
        if (c.Kind == "var")
        {
            // VAR took a goal away: the scoring side's light goes out on the keys
            uint side = c.Goal?.ForHome != false ? c.Match.HomeArgb : c.Match.AwayArgb;
            if (mine) _lights.Trigger(LightCue.Disallowed, LightShow.GoalColors(side));
        }
        var card = c.Kind == "goal" && c.Goal != null ? MoreCards.Goal(c.Match, c.Goal) : MoreCards.MatchUpdate(c);
        // a goal: where the scoring team now sits in the table as it stands (from the cached table: the card never waits for it)
        if (c.Kind == "goal" && c.Goal != null && card.Match is { } gv && _football.CachedTable(c.Match.LeagueId) is { Count: > 0 } tbl)
        {
            _football.ByLeague.TryGetValue(c.Match.LeagueId, out var lms);
            string place = Standings.PlaceLine(Standings.AsItStands(tbl, (lms ?? new List<FootballMatch>()).Where(x => x.Id != c.Match.Id).Append(c.Match)),
                c.Goal.ForHome ? c.Match.HomeId : c.Match.AwayId);
            if (place.Length > 0) card = card with { Match = gv with { Detail = gv.Detail + " · " + place } };
        }
        // full time: the guess is scored
        if (c.Kind == "fulltime" && _predictions.Settle(c.Match) is { } settled && card.Match is { } fv)
        {
            var wk = _predictions.Week(DateTime.Now);
            card = card with { Match = fv with { Guess = PredictionStore.Line(settled) + $" · {wk.Points} pts this week" } };
        }
        // my team scored: the celebration is in my team's colours
        if (c.Kind == "goal" && c.Goal != null && card.Match != null
            && Football.IsFollowed(c.Goal.ForHome ? c.Match with { Away = "", AwayTag = "" } : c.Match with { Home = "", HomeTag = "" }, _s.FootballTeams))
            card = card with { Match = card.Match with { Tag = "mine" } };
        // full time: the stats on the back of the card, the player of the match and the highlights button (a few seconds at most)
        if (c.Kind == "fulltime") card = await FullTimeSummaryAsync(card, c.Match);
        if (c.Kind is "goal" or "var")
        {
            // the resting island jumps to this match at once, so the new score shows there too
            _goalFocusId = c.Match.Id; _goalFocusUntil = DateTime.UtcNow.AddSeconds(45);
            UpdateBadge();
        }
        if (c.Kind == "goal") _history.Add(card.Title, card.Subtitle, "football");
        if (c.Kind == "goal" && c.Goal != null)
        {
            uint team = c.Goal.ForHome ? c.Match.HomeArgb : c.Match.AwayArgb;
            _tray?.Motion.Goal(team);                          // a ball spins in the tray, ringed in the scorer's colour
            if (card.Match?.Tag == "mine")
            {
                if (c.Goal.Penalty) _lights.Trigger(LightCue.Penalty, 1, LightShow.GoalColors(team));
                else _lights.Trigger(LightCue.Goal, LightShow.GoalColors(team));
            }
            else if (_s.RgbNotifications) _lights.Trigger(LightCue.Notice, Rgb.FromArgb(team));
        }
        Play(c.Kind == "goal" ? Cue.Goal : c.Kind is "kickoff" or "fulltime" ? Cue.Whistle : Cue.Pop);
        if (c.Kind == "goal") ForgetGoal(card.Key);
        _mgr.Submit(card);
        if (c.Kind == "goal" && c.Goal != null) { _ = AddBuildUpAsync(card, c.Match, c.Goal); _ = AddGoalMoveAsync(card, c.Match, c.Goal); }
        UpdateBadge();
    }

    private League CurrentLeague()
    {
        var ids = _s.FootballLeagues;
        _fbLeague = ids.Count == 0 ? 0 : ((_fbLeague % ids.Count) + ids.Count) % ids.Count;
        return Leagues.Find(ids.Count == 0 ? "eng.1" : ids[_fbLeague]);
    }

    private IslandRequest FootballCard()
    {
        var lg = CurrentLeague();
        _football.ByLeague.TryGetValue(lg.Id, out var list);
        if (_fbTable)
        {
            // while matches are live: the table as it stands, with arrows for the teams moving
            var rows = _fbRowsLeague == lg.Id ? _fbRows : null;
            int live = list?.Count(m => m.Live) ?? 0;
            return MoreCards.Table(lg, rows != null && live > 0 ? Standings.AsItStands(rows, list!) : rows, NextLeague, live);
        }
        return MoreCards.Scoreboard(lg, list, _football.Loaded, _football.LastError, ShowTable, _s.FootballLeagues.Count > 1);
    }

    private async void ShowTable()
    {
        var lg = CurrentLeague();
        _fbTable = true;
        _island.RefreshWidget(FootballCard());
        var rows = await _football.TableAsync(lg.Id);
        _fbRows = rows ?? new List<TableRow>(); _fbRowsLeague = lg.Id;
        if (_fbTable && _island.IsShowingWidget(IslandKind.Football)) _island.RefreshWidget(FootballCard());
    }

    private void NextLeague() { _fbLeague++; _fbTable = false; _island.RefreshWidget(FootballCard()); }

    /// <summary>Bluetooth headphones connected: the connect ring right away, then (when Windows reports it) the battery fills the ring.</summary>
    private async void HeadphonesConnected(string endpoint)
    {
        Play(Cue.Connect);
        _mgr.Submit(DeviceCards.Connected(endpoint, null, null, _s.HeadsetLowPercent));
        string want = DeviceCards.FriendlyName(endpoint);
        for (int i = 0; i < 3; i++)
        {
            await System.Threading.Tasks.Task.Delay(i == 0 ? 1500 : 2500);
            if (!_island.IsShowingWidget(IslandKind.HeadsetBattery)) return;
            try
            {
                var list = await BluetoothBatteryScanner.Shared.ScanAsync(DeviceKind.Headset);
                var hit = list.FirstOrDefault(r => r.Name.Length > 0 && (want.Contains(r.Name, StringComparison.OrdinalIgnoreCase) || r.Name.Contains(want, StringComparison.OrdinalIgnoreCase)))
                    ?? (list.Count(r => r.Connected) == 1 ? list.First(r => r.Connected) : null);
                if (hit?.Percent is int p)
                {
                    _island.RefreshWidget(DeviceCards.Connected(endpoint, p, hit.Charging, _s.HeadsetLowPercent));
                    return;
                }
            }
            catch (Exception ex) { Logger.Info("Headphones battery: " + ex.GetType().Name); }
        }
    }

    /// <summary>Plays every card animation once (tray > Widgets > Preview effects): weather, charging, heat, goal styles.</summary>
    private void FxDemo()
    {
        var m = new FootballMatch("demo", "uefa.champions", "Liverpool", "LIV", 0xFFC8102E, 2, "Real Madrid", "RMA", 0xFFFFFFFF, 1, "in", "STATUS_IN_PROGRESS",
            "67'", "67'", DateTime.UtcNow, Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), "364", "86");
        var pl = m with { LeagueId = "eng.1", Away = "Everton", AwayTag = "EVE", AwayArgb = 0xFF003399, AwayId = "368" };
        var pre = pl with { State = "pre", StatusName = "STATUS_SCHEDULED", HomeScore = 0, AwayScore = 0, StartUtc = DateTime.UtcNow.AddMinutes(14).AddSeconds(32) };
        TeamLineup Xi(string f, params string[] names) => new(f, names.Select((n, k) => new LineupPlayer(n, (k + 1).ToString(), "")).ToList());
        var homeXi = Xi("4-3-3", "Alisson", "Alexander-Arnold", "Konate", "Van Dijk", "Robertson", "Mac Allister", "Gravenberch", "Szoboszlai", "Salah", "Gakpo", "Diaz");
        var awayXi = Xi("4-2-3-1", "Pickford", "O'Brien", "Tarkowski", "Branthwaite", "Mykolenko", "Gueye", "Garner", "Ndiaye", "McNeil", "Doucoure", "Beto");
        var ft = pl with { State = "post", StatusName = "STATUS_FULL_TIME", HomeScore = 3, AwayScore = 1, Goals = new[]
        {
            new GoalInfo("Mohamed Salah", "12'", true, false, false), new GoalInfo("Beto", "40'", false, false, false),
            new GoalInfo("Mohamed Salah", "67'", true, false, true), new GoalInfo("Cody Gakpo", "88'", true, false, false)
        } };
        var rows = new List<FootballMatch>
        {
            pl, ft with { Id = "d2", Home = "Arsenal", HomeTag = "ARS", HomeArgb = 0xFFEF0107, Away = "Chelsea", AwayTag = "CHE", AwayArgb = 0xFF034694, HomeScore = 1, AwayScore = 1, HomeId = "359", AwayId = "363" },
            pre with { Id = "d3", Home = "Man City", HomeTag = "MCI", HomeArgb = 0xFF6CABDD, Away = "Tottenham", AwayTag = "TOT", AwayArgb = 0xFFF5F5F5, HomeId = "382", AwayId = "367" },
            pre with { Id = "d4", Home = "Newcastle", HomeTag = "NEW", HomeArgb = 0xFFBBBBBB, Away = "Aston Villa", AwayTag = "AVL", AwayArgb = 0xFF95BFE5, HomeId = "361", AwayId = "362", StartUtc = DateTime.UtcNow.AddHours(3) },
        };
        var cards = new List<(IslandRequest Card, double Secs)>
        {
            (new(IslandKind.Weather, 2, "demo:rain", 4, "18\u00B0C  Light rain", "Preview", Glyph: "\uD83C\uDF27", EmojiGlyph: true, Fx: new FxSpec(FxKind.Rain)), 3.2),
            (new(IslandKind.Weather, 2, "demo:storm", 4, "16\u00B0C  Thunderstorm", "Preview", Glyph: "\u26C8", EmojiGlyph: true, Fx: new FxSpec(FxKind.Storm)), 3.2),
            (new(IslandKind.Weather, 2, "demo:snow", 4, "-2\u00B0C  Snow", "Preview", Glyph: "\u2744", EmojiGlyph: true, Fx: new FxSpec(FxKind.Snow)), 3),
            (new(IslandKind.Battery, 2, "demo:charge", 4, "Charging", "64% \u00B7 Preview", Progress: 0.64, Tint: Color.FromRgb(0x30, 0xD1, 0x58), Fx: new FxSpec(FxKind.Charge, 0.64)), 3),
            (MoreCards.Thermal(new ThermalReading(78, 66, 64, 91, 1)), 3),
            (MoreCards.Prematch(pre, homeXi, awayXi), 4.5),
            (MoreCards.Goal(m, new GoalInfo("Mohamed Salah", "67'", true, false, false)), 6),
            (MoreCards.Goal(pl, new GoalInfo("Mohamed Salah", "67'", true, false, false)), 6),
            (MoreCards.Goal(m with { LeagueId = "fifa.world", Home = "Egypt", HomeTag = "EGY", HomeArgb = 0xFFCE1126, HomeId = "" }, new GoalInfo("Mohamed Salah", "90'+2'", true, false, true)), 6),
            (MoreCards.WithStats(MoreCards.MatchUpdate(new MatchChange(ft, "fulltime")), new[]
            {
                new MatchStat("Possession", 61.4, 38.6, true), new MatchStat("Shots", 18, 9, false), new MatchStat("On target", 8, 3, false),
                new MatchStat("Corners", 7, 2, false), new MatchStat("Fouls", 9, 14, false)
            }), 8.5),
            (MoreCards.Scoreboard(Leagues.Find("eng.1"), rows, true, "", () => { }, false), 4.5),
            (MoreCards.Table(Leagues.Find("eng.1"), new List<TableRow>
            {
                new(1, "LIV", "Liverpool", 14, 34, 21, "364"), new(2, "ARS", "Arsenal", 14, 31, 17, "359"), new(3, "MCI", "Man City", 14, 29, 15, "382"),
                new(4, "CHE", "Chelsea", 14, 27, 9, "363"), new(5, "AVL", "Aston Villa", 14, 24, 4, "362"), new(6, "NEW", "Newcastle", 14, 23, 5, "361"),
                new(7, "TOT", "Tottenham", 14, 21, 6, "367"), new(8, "EVE", "Everton", 14, 18, -2, "368"),
            }, () => { }), 4.5),
            (new IslandRequest(IslandKind.Clipboard, 3, "demo:otp", 4, "482 913", "Verification code · copied, ready to paste", Glyph: "\uE72E", Action1: "Copy code"), 4),
            (new IslandRequest(IslandKind.Clipboard, 3, "demo:meet", 4, "Zoom link copied", "https://us02web.zoom.us/j/88123456789", Glyph: "\uE8AA", Action1: "Join"), 4),
            (HabitCard(new HabitSuggestion("Gaming night?", new[] { ("Spotify", ""), ("Discord", ""), ("VALORANT", "") })), 4),
            (new IslandRequest(IslandKind.Summary, 3, "demo:missed", 4, "While you were on the call", "⚽ LIV 2-1 EVE · Mohamed Salah 67'  ·  call 42m",
                Glyph: "\uE81C", Body: "🔔 Omar: are you coming tonight?"), 4.5),
            (new IslandRequest(IslandKind.Volume, 3, "demo:vol", 3, "Speakers", "", 0.64), 2.2),
            (new IslandRequest(IslandKind.Notification, 2, "n:Outlook|Sara|Report", 4, "Sara Ahmed", "The Q4 report is attached", Glyph: "\uE715", Tint: Color.FromRgb(0x0A, 0x84, 0xFF), Motion: "slide"), 3),
            (new IslandRequest(IslandKind.Notification, 2, "n:reminder|Reminder|Stand-up", 4, "Reminder", "Stand-up in 5 minutes", Glyph: "\uEA8F", Tint: Color.FromRgb(0xFF, 0x9F, 0x0A), Motion: "swing"), 3),
            (new IslandRequest(IslandKind.Notification, 2, "n:Windows Security|Threat", 4, "Threat blocked", "A file was blocked and removed", Glyph: "\uE7BA", Tint: Color.FromRgb(0xFF, 0x45, 0x3A), Motion: "shake"), 3),
            (new IslandRequest(IslandKind.Notification, 2, "n:Telegram|Mido", 3, "Mido", "sent a sticker", Glyph: "\uE8BD", Tint: Color.FromRgb(0x30, 0xD1, 0x58), Shape: IslandShape.Mini), 3),
            (new IslandRequest(IslandKind.Summary, 2, "appt:demo", 6, "Add to calendar?", "Tomorrow 20:00 \u00B7 from Omar", Glyph: "\uE787",
                Body: "نتقابل بكرة الساعة 8 بالليل عند الكافيه", Action1: "Add", Action2: "Remind me", Motion: "swing"), 4),
            (DeviceCards.Connected("Headphones (WH-1000XM5 Stereo)", null, null), 1.8),
            (DeviceCards.Connected("Headphones (WH-1000XM5 Stereo)", 82, false), 3.2),
            (new IslandRequest(IslandKind.Notification, 2, "n:WhatsApp|Omar|are you coming tonight?", 4, "Omar", "are you coming tonight?", Glyph: "\uE8BD"), 3.5),
            (new IslandRequest(IslandKind.Notification, 3, "demo:net", 4, "Internet is down", NetDoctor.Explain(NetIssue.IspDown, 0), Glyph: "\uF384"), 4),
            (WelcomeBackCard("4 notifications · 1 goal · 1 download", new[] { "WhatsApp ×3 · Omar: are you coming tonight?", "Discord · Sara: gg",
                "⚽ LIV 2-1 EVE · Mohamed Salah 67'", "📥 PCDynamicIsland-win-x64-v0.7.6.zip" }, " · 23m"), 5),
            (MorningCard(), 4.5),
            (BreakCard(TimeSpan.FromMinutes(52)), 4),
            (new IslandRequest(IslandKind.Shelf, 2, "dl:demo", 4, "PCDynamicIsland-win-x64-v0.6.0.zip", "Archive · 73.5 MB · downloaded · drag it from the icon", Glyph: "",
                Action1: "Open", Action2: "Show"), 4),
            (DemoVoice(0), 5.5),
            (SummaryCard(new DaySummary(DateTime.Today, new[]
            {
                new AppUsage("chrome", "Chrome", 154, 0xFF4285F4), new AppUsage("code", "VS Code", 96, 0xFF007ACC), new AppUsage("discord", "Discord", 51, 0xFF5865F2),
                new AppUsage("spotify", "Spotify", 38, 0xFF1DB954), new AppUsage("valorant-win64-shipping", "VALORANT", 27, 0xFFFF4655)
            }, 366, 3, 75, "6h 06m on screen · mostly Chrome")), 5),
        };
        int i = 0;
        var t = new DispatcherTimer();
        void Next()
        {
            if (i >= cards.Count) { t.Stop(); _mgr.Show(null, false); _island.Collapse(); DemoCompact(); return; }
            var (c, secs) = cards[i++];
            t.Interval = TimeSpan.FromSeconds(secs + 0.1);
            // the headphones' second step refreshes the same card (battery arrives), like the real flow
            if (c.Kind == IslandKind.HeadsetBattery && _island.IsShowingWidget(IslandKind.HeadsetBattery)) _island.RefreshWidget(c);
            else
            {
                if (c.Kind == IslandKind.Notification && i > 1) { _island.Collapse(); var shown = c; var d = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) }; d.Tick += (_, _) => { d.Stop(); _mgr.Show(shown with { Seconds = secs }, false); }; d.Start(); }
                else _mgr.Show(c with { Seconds = secs }, false);
            }
            if (c.Kind == IslandKind.HeadsetBattery && c.Progress < 0) Play(Cue.Connect);
            if (c.Key == "demo:vol") DemoVolume();
            if (c.Kind == IslandKind.Discord) DemoSpeaking();
            if (c.Match?.Kind == MatchViewKind.Goal && i == cards.FindIndex(x => x.Card.Match?.Kind == MatchViewKind.Goal) + 1) Play(Cue.Goal);   // hear it once
            if (c.Key.StartsWith("away:", StringComparison.Ordinal)) Play(Cue.Welcome);
        }
        t.Tick += (_, _) => Next();
        Next(); t.Start();
    }

    private static VoiceRoom DemoRoom(int talker) => new("demo", "Late-night ranked", new[]
    {
        new VoiceMember("1", "Bolda", DiscordRpc.AvatarUrl("80351110224678912", ""), talker == 0, false, false),
        new VoiceMember("2", "Omar", DiscordRpc.AvatarUrl("80351110224678913", ""), talker == 1, false, false),
        new VoiceMember("3", "Sara", DiscordRpc.AvatarUrl("80351110224678914", ""), talker == 2, true, false),
        new VoiceMember("4", "Youssef", DiscordRpc.AvatarUrl("80351110224678915", ""), talker == 3, false, false),
        new VoiceMember("5", "Mido", DiscordRpc.AvatarUrl("80351110224678916", ""), false, true, true),
    }, false, false);

    private IslandRequest DemoVoice(int talker) => new(IslandKind.Discord, 2, "discord:demo", 6, "Late-night ranked", "5 in the call",
        Action1: "Mute", Action2: "Deafen", Voice: DemoRoom(talker));

    /// <summary>Demo: the green ring moves from speaker to speaker.</summary>
    private void DemoSpeaking()
    {
        int n = 0;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1100) };
        t.Tick += (_, _) => { if (!_island.IsShowingWidget(IslandKind.Discord) || ++n > 4) { t.Stop(); return; } _island.RefreshWidget(DemoVoice(n % 4)); };
        t.Start();
    }

    /// <summary>Demo: the four island skins on a playing song, three seconds each, then back to your own setting.</summary>
    private MediaInfo _lastMedia = MediaInfo.Idle;
    // ------------------------------------------------------------------ gaming center
    private void OnGameStarted(GameStarted g)
    {
        UpdateGameMode();
        _playDigest.Clear();
        UpdateBadge();
        var heavy = GameCenterModule.HeavyApps();
        string sub = g.Boosted ? "Boost on: High performance power plan until you quit" : "Have a good game";
        if (heavy.Count == 0) { _mgr.Submit(new IslandRequest(IslandKind.Notification, 2, "game:" + g.Game, 5, g.Game, sub, Glyph: "\uE7FC", Tint: Color.FromRgb(0xBF, 0x5A, 0xF2), Motion: "pop")); return; }
        _mgr.Submit(FreeRamCard(g.Game, sub, heavy));
    }

    private IslandRequest FreeRamCard(string title, string sub, List<(string Name, long Bytes)> heavy) =>
        new(IslandKind.Summary, 2, "freeram:" + DateTime.Now.Ticks, 12, title, sub, Glyph: "\uE7FC",
            Body: "Using a lot of memory: " + string.Join(" · ", heavy.Select(h => $"{GameCenter.Name(h.Name)} {GameCenter.Size(h.Bytes)}")),
            Action1: heavy.Count == 1 ? $"Close {GameCenter.Name(heavy[0].Name)}" : $"Close {heavy.Count} apps",
            OnAction1: () =>
            {
                int n = GameCenterModule.CloseApps(heavy.Select(h => h.Name));
                _mgr.Submit(new IslandRequest(IslandKind.Notification, 2, "freed:" + DateTime.Now.Ticks, 4, n > 0 ? $"Closed {n} window{(n == 1 ? "" : "s")}" : "Nothing to close",
                    "They may ask to save first", Glyph: "\uE73E", Tint: Color.FromRgb(0x30, 0xD1, 0x58), Motion: "check"));
            });

    /// <summary>Tray > Widgets > Free memory for gaming: the heavy apps you could close, on your click.</summary>
    private void ShowFreeRam()
    {
        var heavy = GameCenterModule.HeavyApps();
        if (heavy.Count == 0) { _mgr.Show(new IslandRequest(IslandKind.Notification, 2, "freeram:none", 4, "Nothing heavy is running", "Your memory is free for the game", Glyph: "\uE73E"), false); return; }
        _mgr.Show(FreeRamCard("Free memory for gaming", "Close what you don't need while you play", heavy), true);
    }

    private void OnGameEnded(GameEnded g)
    {
        UpdateGameMode();
        var now = DateTime.UtcNow;
        var lines = g.Stats.Report(now, g.Boosted);
        if (_pausedThisGame.Count > 0) { lines.Add($"⏸ {string.Join(", ", _pausedThisGame.Distinct())} paused while you played · carrying on now"); _pausedThisGame.Clear(); }
        if (_playDigest.Any) { lines.Add("While you played: " + _playDigest.Headline()); lines.AddRange(_playDigest.Lines(4)); }
        _playDigest.Clear();
        UpdateBadge();
        if ((now - g.Stats.StartUtc).TotalMinutes < 2 && lines.Count == 0) return;      // a quick look at a launcher
        _mgr.Submit(new IslandRequest(IslandKind.Summary, 3, "gamereport:" + now.Ticks, 14, g.Stats.Headline(now),
            lines.Count > 0 ? lines[0] : "Game over", Glyph: "\uE7FC", Body: string.Join("\n", lines.Skip(1)), Expandable: lines.Count > 3));
        Play(Cue.Welcome);
    }

    // ------------------------------------------------------------------ who's eating the internet
    /// <summary>Shows a card even over a fullscreen game for a few seconds (setting), without taking the focus.</summary>
    private void AlertOverGame(IslandRequest r)
    {
        if (_s.GameAlertsOverGames && _fs.IsFullscreen)
        {
            _alertUntil = DateTime.UtcNow.AddSeconds(Math.Min(10, r.Seconds) + 0.5);
            UpdateVisibility();
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Min(10, r.Seconds) + 0.8) };
            t.Tick += (_, _) => { t.Stop(); UpdateVisibility(); };
            t.Start();
        }
        _mgr.Submit(r);
    }

    private IslandRequest HogCard(HogVerdict v, bool inGame, bool paused)
    {
        var (title, sub) = NetHog.Describe(v);
        string body = paused ? $"Paused until the game ends · it carries on by itself afterwards"
            : v.CanPause ? (inGame ? "Ctrl+Alt+P pauses it from inside the game, until you quit" : "Pausing freezes it for 30 minutes; it carries on where it was")
            : v.Kind == HogKind.App ? $"Not paused automatically: {v.WhyNot}"
            : v.Kind == HogKind.WindowsUpdate ? "Pause updates on its settings page (the island can't without administrator rights)" : "";
        Action? act1 = null; string a1 = "";
        if (paused) { a1 = "Resume"; act1 = () => _nethog.ResumeAll(); }
        else if (v.CanPause) { a1 = inGame ? "Pause till I quit" : "Pause 30 min"; act1 = () => PauseHog(v, inGame); }
        else if (v.Kind == HogKind.WindowsUpdate) { a1 = "Open Windows Update"; act1 = () => Launch("ms-settings:windowsupdate", null); }
        return new IslandRequest(IslandKind.Summary, 3, "nethog:" + NetHog.Key(v) + ":" + DateTime.Now.Ticks, 10, title, sub, Glyph: "\uE839",
            Body: body, Action1: a1, OnAction1: act1, Motion: "shake");
    }

    private void ShowHog(HogVerdict v, bool inGame, bool autoPaused)
    {
        if (autoPaused) _pausedThisGame.Add(v.Name);
        AlertOverGame(HogCard(v, inGame, autoPaused));
        Play(Cue.Pop);
    }

    private void PauseHog(HogVerdict v, bool inGame)
    {
        int n = _nethog.Pause(v, inGame ? null : DateTime.UtcNow.AddMinutes(30));
        if (n == 0) { _mgr.Submit(new IslandRequest(IslandKind.Notification, 3, "hogfail:" + DateTime.Now.Ticks, 5, $"Couldn't pause {v.Name}", "It may run as administrator", Glyph: "\uE7BA")); return; }
        if (inGame) _pausedThisGame.Add(v.Name);
        _lights.Trigger(LightCue.Success);
        AlertOverGame(new IslandRequest(IslandKind.Summary, 3, "hogpaused:" + DateTime.Now.Ticks, 6, $"{v.Name} paused", inGame ? "It carries on by itself when you quit the game" : "It carries on in 30 minutes",
            Glyph: "\uE769", Action1: "Resume", OnAction1: () => _nethog.ResumeAll(), Motion: "check"));
    }

    /// <summary>Ctrl+Alt+P: pause the last thing that ate the connection (from inside a game).</summary>
    private void PauseHogNow()
    {
        if (_nethog.Last is { CanPause: true } v) PauseHog(v, _games.Current != null);
        else WhoUsesTheInternet();
    }

    /// <summary>Tray > Widgets > Who's using the internet: a look right now.</summary>
    private async void WhoUsesTheInternet()
    {
        _mgr.Show(new IslandRequest(IslandKind.Summary, 2, "netuse:look", 4, "Who's using the internet?", "Looking for 2 seconds…", Glyph: "\uE839"), false);
        try
        {
            var v = await _nethog.AnalyzeAsync();
            var paused = _nethog.PausedNames;
            if (paused.Count > 0) { _mgr.Show(HogCard(v, false, false) with { Body = $"Paused now: {string.Join(", ", paused.Select(NetHog.Friendly))}", Action1 = "Resume all", OnAction1 = () => _nethog.ResumeAll() }, true); return; }
            if (v.Kind is HogKind.HomeNetwork or HogKind.Internet)
                _mgr.Show(new IslandRequest(IslandKind.Summary, 2, "netuse:quiet", 8, "Nothing on this PC is downloading", $"{NetHog.Speed(v.BytesPerSec)} in total" + (v.Router is { } r ? $" · router answers in {Math.Round(r)} ms" : ""), Glyph: "\uE839"), true);
            else _mgr.Show(HogCard(v, _games.Current != null, false), true);
        }
        catch (Exception ex) { Logger.Error("Who's using the internet failed", ex); }
    }

    // ------------------------------------------------------------------ my team's centre
    /// <summary>Builds (or reuses, 3 h) my team's info: position from the table, every coming match of the followed competitions,
    /// form and headlines from the next match's summary.</summary>
    private async System.Threading.Tasks.Task<TeamInfo?> TeamAsync(bool fresh)
    {
        if (!fresh && _team != null && (DateTime.UtcNow - _teamAt).TotalHours < 3) return _team;
        if (string.IsNullOrWhiteSpace(_s.FootballTeams) || _s.FootballLeagues.Count == 0) return null;
        var tables = new List<(string, IReadOnlyList<TableRow>)>();
        foreach (var lg in _s.FootballLeagues) if (await _football.TableAsync(lg) is { Count: > 0 } rows) tables.Add((lg, rows));
        var found = TeamCenter.FindInTables(tables, _s.FootballTeams);
        if (found == null) return null;
        var (id, name, tag, _, _, league) = found.Value;
        var fixtures = new List<TeamFixture>();
        foreach (var lg in _s.FootballLeagues) fixtures.AddRange(await _football.TeamScheduleAsync(lg, id, coming: true));
        var coming = TeamCenter.Merge(fixtures, DateTime.UtcNow);
        IReadOnlyList<char> form = Array.Empty<char>(); IReadOnlyList<string> news = Array.Empty<string>();
        if (coming.FirstOrDefault() is { } next && await _football.SummaryJsonAsync(next.LeagueId, next.Id) is { } js)
        {
            try { form = TeamCenter.ParseForm(js, tag); news = TeamCenter.ParseNews(js, 2); } catch { }
        }
        var table = tables.First(t => t.Item1 == league).Item2;
        _team = new TeamInfo(id, name, tag, league, TeamCenter.Standing(table, id, Leagues.Find(league).Name), coming, form, news);
        Logger.Info($"Team centre: {name} · {_team.Standing} · {coming.Count} coming matches · form {TeamCenter.FormText(form)} · {news.Count} headlines");
        _teamAt = DateTime.UtcNow;
        return _team;
    }

    private async void ShowTeam(bool announce)
    {
        if (!_s.TeamCenter) return;
        if (!announce) _mgr.Show(new IslandRequest(IslandKind.Summary, 2, "team:loading", 6, "My team", "Loading the season…", Glyph: "\uE7FC"), false);
        TeamInfo? t;
        try { t = await TeamAsync(false); } catch (Exception ex) { Logger.Error("Team centre failed", ex); t = null; }
        if (t == null) { if (!announce) _mgr.Show(new IslandRequest(IslandKind.Summary, 2, "team:none", 6, "My team", "Set your team and its league in Settings > Football", Glyph: "\uE7FC"), false); return; }
        var live = AllMatches().FirstOrDefault(m => m.Live && (m.HomeId == t.TeamId || m.AwayId == t.TeamId));
        var body = new List<string>();
        if (live != null) body.Add($"🔴 LIVE {live.ScoreLine} {LiveTicker.Clock(live, DateTime.UtcNow - _fbPolledAt)}");
        body.AddRange(t.Fixtures.Take(4).Select(f => TeamCenter.Line(f, t.Tag)));
        body.AddRange(t.News.Select(n => "📰 " + n));
        string sub = t.Standing + (t.Form.Count > 0 ? $"  ·  Form {TeamCenter.FormText(t.Form)}" : "");
        var card = new IslandRequest(IslandKind.Summary, announce ? 3 : 2, "team:" + t.TeamId + (announce ? ":md" : ""), announce ? 14 : 18, announce && t.Fixtures.Count > 0 ? $"Match day · {t.Fixtures[0].Home} v {t.Fixtures[0].Away}" : t.Name,
            sub, Glyph: "⚽", EmojiGlyph: true, Body: string.Join("\n", body), Expandable: body.Count > 2,
            Action1: live != null ? "Live stats" : "Season → calendar",
            OnAction1: live != null ? async () =>
            {
                var st = await _football.StatsAsync(live.LeagueId, live.Id);
                if (st.Count > 0) _mgr.Show(MoreCards.LiveStats(live, st, () => _ = ShowShotMapAsync(live)), true);
            } : () => AddSeasonToCalendar(t));
        if (announce) _mgr.Submit(card); else _mgr.Show(card, true);
    }

    /// <summary>Every coming match in one calendar file, opened in your calendar app (you save it there).</summary>
    private void AddSeasonToCalendar(TeamInfo t)
    {
        try
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PCDynamicIsland"); System.IO.Directory.CreateDirectory(dir);
            string file = System.IO.Path.Combine(dir, $"{t.Tag}-season.ics");
            System.IO.File.WriteAllText(file, TeamCenter.SeasonIcs(t.Name, t.Fixtures, DateTime.UtcNow));
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true });
        }
        catch (Exception ex) { Logger.Error("Season calendar failed", ex); }
    }

    /// <summary>Match day: two hours before my team's kick-off, its card shows once (form, position, the match).</summary>
    private async void CheckMatchDay()
    {
        if (!_s.TeamCenter || !_s.FootballEnabled || string.IsNullOrWhiteSpace(_s.FootballTeams)) return;
        try
        {
            var t = await TeamAsync(false);
            var next = t?.Fixtures.FirstOrDefault();
            if (next == null) return;
            double mins = (next.StartUtc - DateTime.UtcNow).TotalMinutes;
            if (mins is > 0 and <= 120 && _matchDayShown.Add(next.Id)) ShowTeam(true);
        }
        catch (Exception ex) { Logger.Info("Match day check: " + ex.GetType().Name); }
    }

    // ------------------------------------------------------------------ studio: the promo reel
    private bool _studio;
    private double _reelT0;

    /// <summary>
    /// Tray command "reel": plays a scripted 31-second tour on the island (music in the Tech Minimalist skin, the song card, a goal,
    /// a message, who's eating the internet, the control center) and records the island itself as PNG frames, with the RGB colours
    /// of every frame, into %APPDATA%\PCDynamicIsland\reel. While it records, your real music, notifications, badges and dots are
    /// held back, so nothing personal ends up in the video. Everything goes back to normal afterwards.
    /// </summary>
    private async void StudioReel()
    {
        if (_studio) return;
        _studio = true;
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PCDynamicIsland-reel");
        var oldPos = _s.Position; bool oldDock = _s.DockToTop, oldEdge = _s.EdgeDock; double oldScale = _s.IslandScale;
        var oldBands = _island.BandsProvider; var oldPeak = _island.PeakProvider;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double Now() => clock.Elapsed.TotalSeconds - _reelT0;
        async System.Threading.Tasks.Task At(double sec) { double w = sec - Now(); if (w > 0) await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(w)); }
        // a card stays until the next one takes its place: cards inside a scene morph straight into each other,
        // and the island only goes back to its small pill between scenes, with time to settle
        void Card(IslandRequest r) => _mgr.Show(r with { Seconds = 12 }, false);
        void Rest() { _mgr.Show(null, false); _island.Collapse(); }
        try
        {
            Logger.Info("Reel: setting up");
            _s.Position = IslandPosition.TopCenter; _s.DockToTop = false; _s.EdgeDock = false; _s.IslandScale = 1.0;     // the island at its own size: sharp at any zoom
            _island.ApplySettings();
            _island.SetShown(true);
            _island.SetPrivacy(false, false, "", "");
            _island.SetCompactBadge(null); _island.SetCompactBadgeIcon(null); _island.SetBubble(null, null, null); _island.SetScoreBug(null, null);
            _island.SetCompactNetwork(null);
            Rest();
            // the reel's own music: 120 beats a minute, a kick on every beat and hats in between (the soundtrack is made to match)
            _reelT0 = clock.Elapsed.TotalSeconds;
            _island.BandsProvider = n => ReelBands(Now(), n);
            _island.PeakProvider = () => ReelBands(Now(), 4)[0];
            var art = ReelArt();
            MediaInfo Fake() => new MediaInfo { HasSession = true, IsPlaying = true, Title = "Neon Nights", Artist = "Studio Session", Status = "Playing",
                Duration = TimeSpan.FromSeconds(214), BasePosition = TimeSpan.FromSeconds(71), SnapshotUtc = DateTime.UtcNow, Art = art, CanPlayPause = true, Key = "reel" };
            _island.UpdateMedia(Fake(), force: true);
            _island.PreviewSkin(6);                    // Tech Minimalist
            // the crests download once: show the goal card before the camera rolls
            var goal = ReelGoal();
            _mgr.Show(goal, false);
            await System.Threading.Tasks.Task.Delay(2200);
            Rest();
            await System.Threading.Tasks.Task.Delay(1800);

            _reelT0 = clock.Elapsed.TotalSeconds;
            _island.UpdateMedia(Fake(), force: true);
            var rec = new IslandRecorder((FrameworkElement)_island.Content, dir, ReelLength, 2.5, () => _island.PillBounds(),
                _ => string.Join(" ", (_lights.Show.Grid(_lights.Now, 16, 5) ?? Array.Empty<Rgb>()).Select(c => c.ToString())),
                () => _island.RefreshProgress());
            var done = rec.Start();
            Logger.Info("Reel: recording");
            var (m, fin) = ReelMatch();

            // the song
            await At(3.5); _mgr.Show(new IslandRequest(IslandKind.Track, 1, "track:reel", 12, "Neon Nights", "Studio Session"), false);
            await At(7.0); Rest();
            // the match: goal, yellow, red, penalty, full time - one card morphing into the next
            await At(7.5); Card(goal); _lights.Trigger(LightCue.Goal, LightShow.GoalColors(0xFFFFFFFF));
            await At(12.0);
            Card(MoreCards.MatchUpdate(new MatchChange(m with { Clock = "89'" }, "yellow", Card: new CardInfo("Gavi", "89'", false))));
            _lights.Trigger(LightCue.YellowCard);
            await At(13.5);
            Card(MoreCards.MatchUpdate(new MatchChange(m with { Clock = "90'+1'" }, "red", Card: new CardInfo("Araújo", "90'+1'", false))));
            _lights.Trigger(LightCue.RedCard);
            await At(15.5);
            var pen = MoreCards.Goal(m with { HomeScore = 3, Clock = "90'+3'" }, new GoalInfo("Kylian Mbappé", "90'+3'", true, false, true));
            Card(pen with { Match = pen.Match! with { Tag = "mine" } });
            _lights.Trigger(LightCue.Penalty, 1, LightShow.GoalColors(0xFFFFFFFF));
            await At(19.5);
            Card(MoreCards.MatchUpdate(new MatchChange(fin, "fulltime")));
            _lights.Trigger(LightCue.FullTime, 1, LightShow.GoalColors(0xFFFFFFFF));
            await At(22.0); Rest();
            // a message, then who's eating the internet (the message morphs into the alert)
            await At(22.6);
            Card(new IslandRequest(IslandKind.Notification, 2, "n:WhatsApp|Omar|reel", 4, "Omar", "جاي الماتش النهارده", Glyph: "",
                Tint: Color.FromRgb(0x30, 0xD1, 0x58), Motion: "slide"));
            _lights.Trigger(LightCue.Notice, new Rgb(0x30, 0xD1, 0x58));
            await At(26.0);
            var hog = new HogVerdict(HogKind.App, "steam", "Steam", 8.4 * 1024 * 1024, true, "", Array.Empty<int>(), Ping: 142, Usual: 38);
            Card(HogCard(hog, true, false) with { OnAction1 = null });
            _lights.Trigger(LightCue.Alert);
            await At(29.5);
            Card(new IslandRequest(IslandKind.Summary, 3, "hogpaused:reel", 4, "Steam paused", "It carries on by itself when you quit the game",
                Glyph: "", Action1: "Resume", Motion: "check"));
            _lights.Trigger(LightCue.Success);
            await At(31.4); Rest();
            // the control center: turning the volume up fills the keys like the slider
            await At(32.0);
            var cs = new ControlState(0.35, false, "Speakers", 70, true, "Home", true, false, "", false);
            Card(new IslandRequest(IslandKind.Control, 3, "control:reel", 4, Control: cs));
            for (int i = 1; i <= 10; i++)
            {
                await At(32.7 + i * 0.17);
                double vol = 0.35 + i * 0.05;
                _island.RefreshControl(cs with { Volume = vol });
                _lights.Trigger(LightCue.Level, vol, Rgb.FromArgb(_island.AccentArgb));
            }
            await At(35.9); Rest();
            int frames = await done;
            Logger.Info($"Reel: done, {frames} frames");
        }
        catch (Exception ex) { Logger.Error("Reel failed", ex); }
        finally
        {
            _island.BandsProvider = oldBands; _island.PeakProvider = oldPeak;
            _island.PreviewSkin(null);
            _s.Position = oldPos; _s.DockToTop = oldDock; _s.EdgeDock = oldEdge; _s.IslandScale = oldScale;
            _island.ApplySettings();
            _s.Save();                                   // in case anything saved the settings while the reel ran
            Rest();
            _island.UpdateMedia(_lastMedia, force: true);
            _studio = false;
            _island.SetPrivacy(_privMic && _s.PrivacyIndicator, _privCam && _s.PrivacyIndicator, "", "");
            SetNetChip(_speed);
            UpdateBadge(); UpdateVisibility();
        }
    }

    /// <summary>The reel's beat as music bands: a kick on every beat (120 a minute), hats on the off-beats, a moving middle.</summary>
    internal static float[] ReelBands(double t, int n)
    {
        t = Math.Max(0, t);
        double beat = t * 2, ph = beat - Math.Floor(beat);
        double off = beat + 0.5 - Math.Floor(beat + 0.5);
        double kick = Math.Exp(-ph * 7), hat = Math.Exp(-off * 14);
        var b = new float[Math.Max(1, n)];
        for (int i = 0; i < b.Length; i++)
        {
            double v = i switch
            {
                0 => 0.06 + 0.92 * kick,
                1 => 0.32 + 0.35 * kick + 0.15 * Math.Sin(t * 3.1),
                2 => 0.3 + 0.22 * Math.Sin(t * 5.3 + 1) + 0.25 * hat,
                _ => 0.22 + 0.6 * hat,
            };
            b[i] = (float)Math.Clamp(v, 0, 1);
        }
        return b;
    }

    /// <summary>Cover art for the reel's song: a dusk gradient with a sun.</summary>
    private static ImageSource ReelArt()
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xFF, 0x2D, 0x78), Color.FromRgb(0x4B, 0x2B, 0xD8), 60), null, new Rect(0, 0, 300, 300));
            dc.DrawEllipse(new RadialGradientBrush(Color.FromRgb(0xFF, 0xD3, 0x6E), Color.FromArgb(0, 0xFF, 0x9F, 0x43)), null, new Point(150, 170), 110, 110);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x57)), null, new Point(150, 170), 58, 58);
            for (int i = 0; i < 6; i++)
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0xC0, 0x2A, 0x14, 0x6E)), null, new Rect(0, 176 + i * 14, 300, 4 + i * 1.6));
            dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb(0, 0x10, 0x08, 0x30), Color.FromArgb(0xE0, 0x10, 0x08, 0x30), 90), null, new Rect(0, 200, 300, 100));
        }
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(300, 300, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv); bmp.Freeze();
        return bmp;
    }

    private const double ReelLength = 39.5;

    /// <summary>The reel's match (2-1 late in El Clásico) and how it ends (3-1).</summary>
    private static (FootballMatch Live, FootballMatch Final) ReelMatch()
    {
        var goals = new[] { new GoalInfo("Vinícius Júnior", "23'", true, false, false), new GoalInfo("Robert Lewandowski", "51'", false, false, false),
            new GoalInfo("Kylian Mbappé", "88'", true, false, false) };
        var m = new FootballMatch("reel", "esp.1", "Real Madrid", "RMA", 0xFFFFFFFF, 2, "Barcelona", "BAR", 0xFFA50044, 1, "in", "STATUS_IN_PROGRESS",
            "88'", "88'", DateTime.UtcNow, goals, Array.Empty<CardInfo>(), "86", "83");
        var fin = m with { HomeScore = 3, State = "post", StatusName = "STATUS_FULL_TIME", Clock = "FT",
            Goals = goals.Append(new GoalInfo("Kylian Mbappé", "90'+3'", true, false, true)).ToArray(), RedCards = new[] { new CardInfo("Araújo", "90'+1'", false) } };
        return (m, fin);
    }

    /// <summary>The reel's goal: your team scores late in El Clásico.</summary>
    private static IslandRequest ReelGoal()
    {
        var card = MoreCards.Goal(ReelMatch().Live, new GoalInfo("Kylian Mbappé", "88'", true, false, false));
        return card with { Seconds = 6, Match = card.Match! with { Tag = "mine" } };
    }

    // ------------------------------------------------------------------ RGB lights
    /// <summary>Settings > Test the lights (or tray command "lights"): connect again, then a rainbow sweep and what was found.</summary>
    private async void TestLights()
    {
        if (!_s.RgbLighting) { _mgr.Show(new IslandRequest(IslandKind.Notification, 2, "lights:off", 4, "RGB lighting is off", "Turn it on in Settings > Devices", Glyph: ""), false); return; }
        _lights.Reconnect();
        _mgr.Show(new IslandRequest(IslandKind.Summary, 2, "lights:test", 6, "Testing the lights", "Looking for OpenRGB and Logitech G HUB…", Glyph: ""), false);
        await System.Threading.Tasks.Task.Delay(1500);
        _lights.Trigger(LightCue.Test);
        string st = _lights.Status;
        bool found = !st.StartsWith("No RGB", StringComparison.Ordinal);
        _mgr.Show(new IslandRequest(IslandKind.Summary, 2, "lights:result", found ? 7 : 12, found ? "Your lights should sweep a rainbow now" : "No RGB program found",
            found ? st.Split('\n')[0] : "Install OpenRGB (free) and turn on its SDK Server, or open Logitech G HUB", Glyph: "", Body: found && st.Contains('\n') ? st : "", Motion: "pop"), true);
    }

    // ------------------------------------------------------------------ control center
    private bool _quiet;
    private (bool? Wifi, bool? Bt) _radios;

    private ControlState ControlNow()
    {
        var (lvl, muted, dev) = _volume.Current;
        bool focus = _focusSnap is { Run: FocusRun.Running };
        string ft = focus ? Formatters.Clock(_focusSnap!.Remaining) : "";
        return new ControlState(lvl, muted, dev, _bright.Unsupported ? null : _bright.LastPercent, _radios.Wifi, RadioControl.NetworkName(), _radios.Bt, focus, ft, _quiet);
    }

    private void RefreshControl() { if (_island.ShowingControl) _island.RefreshControl(ControlNow()); }

    /// <summary>Pull the island down (or tray > Control center): volume, brightness, Wi-Fi, Bluetooth, Focus, Quiet.</summary>
    private async void OpenControl()
    {
        if (!_s.ControlCenter) return;
        _mgr.Show(new IslandRequest(IslandKind.Control, 3, "control", 12, Control: ControlNow()), true);
        if (_bright.LastPercent == null && !_bright.Unsupported) _bright.Refresh();
        _radios = await RadioControl.StatesAsync();
        RefreshControl();
    }

    private async void OnControlAction(string id, double v)
    {
        switch (id)
        {
            case "volume": _volume.SetLevel(v); break;
            case "mute": _volume.ToggleMute(); break;
            case "brightness": _bright.SetPercent((int)Math.Round(v * 100)); if (_s.RgbVolume) _lights.Trigger(LightCue.Level, v, new Rgb(255, 214, 150)); break;
            case "focus": if (_s.FocusTimer) _focus.Toggle(); break;
            case "quiet": _quiet = !_quiet; Play(Cue.Pop); break;
            case "wifi" when _radios.Wifi is { } w: if (await RadioControl.SetAsync(true, !w)) _radios = (!w, _radios.Bt); break;
            case "bluetooth" when _radios.Bt is { } b: if (await RadioControl.SetAsync(false, !b)) _radios = (_radios.Wifi, !b); break;
        }
        RefreshControl();
        if (id is "wifi" or "bluetooth") { await System.Threading.Tasks.Task.Delay(1500); _radios = await RadioControl.StatesAsync(); RefreshControl(); }
    }

    private void DemoSkins()
    {
        int i = 0;
        _mgr.Show(null, false); _island.Collapse();
        var art = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/AppIcon.png"));
        var fake = new MediaInfo { HasSession = true, IsPlaying = true, Title = "Preview", Artist = "PC Dynamic Island", Status = "Playing", Duration = TimeSpan.FromMinutes(3.5),
            BasePosition = TimeSpan.FromSeconds(80), SnapshotUtc = DateTime.UtcNow, Art = art, CanPlayPause = true };
        _island.UpdateMedia(fake, force: true);
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.2) };
        void Next()
        {
            if (i >= 5) { t.Stop(); _island.PreviewSkin(null); _island.UpdateMedia(_lastMedia, force: true); return; }
            _island.PreviewSkin(2 + i++);
        }
        t.Tick += (_, _) => Next();
        Next(); t.Start();
    }

    /// <summary>Preview (<c>--widget split</c>): music beside a match as two islands (a red card, a goal with the scorer's name, added time),
    /// then back to normal. <c>--widget bug</c> is the same match with no music, inside the island.</summary>
    private void DemoSplit(bool music)
    {
        if (_studio) return;
        _studio = true;                                             // real updates wait while the preview runs
        _mgr.Show(null, false); _island.Collapse();
        var art = DemoCover();
        _island.UpdateMedia(!music ? MediaInfo.Idle : new MediaInfo { HasSession = true, IsPlaying = true, Title = "Tamally Maak", Artist = "Amr Diab", Status = "Playing",
            Duration = TimeSpan.FromMinutes(3.5), BasePosition = TimeSpan.FromSeconds(120), SnapshotUtc = DateTime.UtcNow, Art = art, CanPlayPause = true }, force: true);
        var match = new ScoreBugData("demo", "AEK", "GAL", "887", "432", 0xFFFFD100, 0xFFA32638, "2 – 2", "67'", 2, 2) { AwayReds = 1 };
        _island.SetBubble(null, null, null);
        _island.SetScoreBug(match, null);
        _island.SetCompactNetwork(new NetChip("214K", "", false));
        var steps = new (double At, ScoreBugData Data)[]
        {
            (4, match with { Middle = "2 – 3", AwayScore = 3, Status = "86'", Scorer = "Mauro Icardi 86'", ScorerHome = false }),
            (11, match with { Middle = "2 – 3", AwayScore = 3, Status = "90'+4'", Scorer = "Mauro Icardi 86'" }),
        };
        foreach (var (at, data) in steps)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(at) };
            t.Tick += (_, _) => { t.Stop(); _island.SetScoreBug(data, null); };
            t.Start();
        }
        var end = new DispatcherTimer { Interval = TimeSpan.FromSeconds(16) };
        end.Tick += (_, _) => { end.Stop(); _studio = false; _island.SetScoreBug(null, null); _island.SetCompactNetwork(null); _island.UpdateMedia(_lastMedia ?? MediaInfo.Idle, force: true); UpdateBadge(); UpdateCompactChips(); };
        end.Start();
    }

    /// <summary>A made-up album cover for the previews: an evening sky over two hills.</summary>
    private static System.Windows.Media.ImageSource DemoCover()
    {
        var dv = new System.Windows.Media.DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var sky = new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(0x35, 0x1B, 0x6B), System.Windows.Media.Color.FromRgb(0xFF, 0x9A, 0x52), 90);
            dc.DrawRectangle(sky, null, new System.Windows.Rect(0, 0, 300, 300));
            dc.DrawEllipse(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xE1, 0xA8)), null, new System.Windows.Point(60, 150), 60, 60);
            dc.DrawGeometry(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2A, 0x14, 0x50)), null,
                System.Windows.Media.Geometry.Parse("M0,180 C60,130 110,150 150,185 C190,215 240,160 300,150 L300,300 L0,300 Z"));
        }
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(300, 300, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Demo: the volume circle's ring and number follow the level.</summary>
    private void DemoVolume()
    {
        int n = 0;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        t.Tick += (_, _) => { if (++n > 8) { t.Stop(); return; } _island.Present(new IslandRequest(IslandKind.Volume, 3, "demo:vol" + n, 3, "Speakers", "", 0.64 + n * 0.03)); };
        t.Start();
    }

    /// <summary>Demo: the resting island with a Live Activity bubble and the mic / camera dots, then back to normal.</summary>
    private void DemoCompact()
    {
        // the clock counts down and the score changes: the digits roll like an odometer
        // the live-scores ticker: three live matches of the league take turns, the minute ticks
        var t0 = DateTime.UtcNow; int n = 0;
        var demo = new[]
        {
            new FootballMatch("t1", "eng.1", "Liverpool", "LIV", 0xFFC8102E, 2, "Everton", "EVE", 0xFF003399, 1, "in", "STATUS_IN_PROGRESS", "67'", "", t0, Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), "364", "368"),
            new FootballMatch("t2", "eng.1", "Arsenal", "ARS", 0xFFEF0107, 0, "Chelsea", "CHE", 0xFF034694, 0, "in", "STATUS_IN_PROGRESS", "52'", "", t0, Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), "359", "363"),
            new FootballMatch("t3", "eng.1", "Man City", "MCI", 0xFF6CABDD, 3, "Tottenham", "TOT", 0xFFF5F5F5, 2, "in", "STATUS_IN_PROGRESS", "88'", "", t0, Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), "382", "367"),
        };
        void Ticker()
        {
            int slot = (n / 3) % (demo.Length + 1);
            if (slot == demo.Length)
            {
                // a match later today: the kick-off time (the clock is the number, AM / PM its quiet unit)
                _island.SetScoreBug(new ScoreBugData("demo-pre", "ATH", "RMA", "93", "86", 0xFFC8102E, 0xFFF5F5F5, Formatters.Time(DateTime.Today.AddHours(17.25)), ""), null);
                _island.SetCompactBadge("ATH–RMA " + Formatters.Time(DateTime.Today.AddHours(17.25)), false);
                SetBadgeIcon(FootballMatch.LogoUrl("86"));
                return;
            }
            var m = demo[slot];
            _island.SetScoreBug(ScoreBugData.ForScore(m, TimeSpan.FromMinutes(n % 3 == 2 ? 1 : 0)), null);
            _island.SetCompactBadge(LiveTicker.Text(m, TimeSpan.FromMinutes(n % 3 == 2 ? 1 : 0)), false);
            SetBadgeIcon(FootballMatch.LogoUrl(m.HomeId));
        }
        Ticker();
        var bubble = new LiveActivity("demo-match", "LIV 2-1 EVE", -1, 0xFFC8102E, FootballMatch.LogoUrl("364"), true, IslandKind.Football, "⚽");
        SetBubble(bubble);
        _island.SetPrivacy(true, true, "Discord", "Camera");
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += (_, _) =>
        {
            n++;
            Ticker();
            if (n == 3) SetBubble(bubble with { Text = "LIV 3-1 EVE" });
            if (n < 12) return;
            t.Stop(); _island.SetPrivacy(_privMic && _s.PrivacyIndicator, _privCam && _s.PrivacyIndicator, "", ""); UpdateBadge();
            // the secret moves, once each
            var sec = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) }; int k = 0;
            sec.Tick += (_, _) =>
            {
                switch (k++)
                {
                    case 0: _island.PlayJelly(); break;
                    case 1: _island.PlayRainbow(); break;
                    case 2: _island.PlaySparkle(); break;
                    case 3: _island.ShowEyes(true); break;
                    default: _island.ShowEyes(false); sec.Stop(); break;
                }
            };
            sec.Start();
        };
        t.Start();
    }

    /// <summary>Picks the look for now (per song / hour / day / fixed) and applies it when it changes; <paramref name="showOff"/> opens the player to show it.</summary>
    private void UpdateLook(bool showOff)
    {
        int idx = Looks.Current(_s.LookMode, _s.LookIndex, DateTime.Now, _trackCounter);
        idx = ((idx + _lookBump) % Looks.All.Length + Looks.All.Length) % Looks.All.Length;
        if (idx == _lookShown && !showOff) return;
        _lookShown = idx;
        _island.ApplyLook(Looks.All[idx]);
        Logger.Info("Look: " + Looks.All[idx].Name);
        if (showOff)
        {
            _island.Collapse();                 // close, then reopen so the new look plays its own entrance
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(480) };
            t.Tick += (_, _) => { t.Stop(); _mgr.Show(null, true); };
            t.Start();
        }
    }

    private void ShowSettings()
    {
        if (_settingsWin == null || !_settingsWin.IsLoaded)
        {
            _settingsWin = new SettingsWindow(_s, _bus);
            _settingsWin.Closed += (_, _) => _settingsWin = null;
            _settingsWin.Show();
        }
        _settingsWin.Activate();
    }

    /// <summary>Resolves the tray colour (hidden > critical > warning > playing > normal) from the facts the app already tracks.</summary>
    private void UpdateTray()
    {
        if (_tray == null) return;
        bool hidden = _userHidden || (_s.HideInFullscreen && _fs.IsFullscreen);
        bool deviceLow =
            (_s.MouseBatteryWidget && IsLow(_mouse.Latest, _s.MouseLowPercent)) || (_s.HeadsetBatteryWidget && IsLow(_headset.Latest, _s.HeadsetLowPercent));
        _tray.SetState(TrayStateLogic.Resolve(hidden, _lastBattery, _s.AdaptiveLowBatteryPercent, deviceLow, _playing), _s.ColoredTrayIcon);
    }

    private static bool IsLow(System.Collections.Generic.IReadOnlyList<DeviceBatteryReading> list, int low)
    {
        foreach (var d in list) if (d.Connected && d.Percent is { } p && p <= low) return true;
        return false;
    }

    private void UpdateVisibility()
    {
        UpdateTray();
        // an important game alert shows for a few seconds even over a fullscreen game (it never takes the focus)
        bool alert = DateTime.UtcNow < _alertUntil;
        bool hide = _userHidden || (_s.HideInFullscreen && _fs.IsFullscreen && !alert);
        _island.SetShown(_studio || !hide);
        UpdateTicker();
    }

    /// <summary>Render tier check (software rendering -> reduced effects) and the optional animation frame-rate cap. Must run before any animation exists.</summary>
    private void ApplyRenderSettings()
    {
        try
        {
            _softwareRendering = (System.Windows.Media.RenderCapability.Tier >> 16) == 0;
            if (_softwareRendering) Logger.Info("Render tier 0 (software rendering): effects reduced");
            if (_s.AnimationFrameRate is >= 30 and <= 240)
                System.Windows.Media.Animation.Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(System.Windows.Media.Animation.Timeline),
                    new FrameworkPropertyMetadata(_s.AnimationFrameRate));
        }
        catch (Exception ex) { Logger.Error("Render settings failed", ex); }
    }

    private async void RunPerf()
    {
        if (PerfDiagnostics.Running) return;
        Toast("Performance", "Measuring for about 20 seconds - the island will animate by itself");
        try
        {
            var (session, report) = await PerfDiagnostics.RunAsync(Dispatcher, PerfScenario, "scripted expand/collapse: Battery, System, Weather, Network cards", 10, 5);
            string path = System.IO.Path.Combine(Logger.Dir, $"perf-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            System.IO.File.WriteAllText(path, report);
            var f = PerfMath.Frames(session.FrameIntervalsMs);
            Toast("Performance report", f.Frames == 0 ? "No frames were measured - details in the log folder"
                : $"{f.AvgFps:0} FPS avg, p95 {f.P95Ms:0.0} ms, idle CPU {session.CpuPercentIdle:0.0} % (report in the log folder)");
        }
        catch (Exception ex) { Logger.Error("Diagnostics failed", ex); Toast("Performance", "Diagnostics failed - see the log"); }
    }

    private async System.Threading.Tasks.Task PerfScenario()
    {
        var kinds = new IslandKind?[] { IslandKind.Battery, null, IslandKind.SystemStats, null, IslandKind.Weather, null, IslandKind.Network, null };
        foreach (var k in kinds) { _mgr.Show(k == null ? null : BuildCard(k.Value), true); await System.Threading.Tasks.Task.Delay(1250); }
    }

    private void Toast(string title, string message) =>
        _bus.Publish(new NotificationPosted(title, message, "app", _s.NotificationSeconds));

    private void LaunchByName(string name)
    {
        var it = LauncherLogic.Find(_s.LauncherItems, name);
        if (it == null) Toast("Launcher", $"\"{name}\" is not in your launcher list");
        else LaunchItem(it);
    }

    /// <summary>Starts ONLY an item the user configured (revalidated right before starting).</summary>
    private void LaunchItem(LauncherItem it)
    {
        try
        {
            string? err = LauncherLogic.Validate(it, System.IO.File.Exists);
            if (err != null) { Toast("Launcher", err); return; }
            System.Diagnostics.Process.Start(LauncherLogic.StartInfo(it))?.Dispose();
            Logger.Info("Launcher started: " + it.Name);
        }
        catch (Exception ex) { Logger.Error("Launcher failed", ex); Toast("Launcher", $"Could not start {it.Name}"); }
    }

    private IslandRequest UpdateCard() =>
        WidgetCards.Update(UpdateModule.CurrentVersion, _updateStatus, _update.Busy,
            () => _ = _update.CheckAsync(true), () => _ = _update.InstallAsync(), _update.OpenReleasePage);

    private IslandRequest LauncherCard() =>
        WidgetCards.Launcher(_s.LauncherItems, _launchIdx,
            () => { _launchIdx = LauncherLogic.Cycle(_launchIdx, _s.LauncherItems.Count, 1); _island.RefreshWidget(LauncherCard()); },
            () => { if (_s.LauncherItems.Count > 0) LaunchItem(_s.LauncherItems[LauncherLogic.Cycle(_launchIdx, _s.LauncherItems.Count, 0)]); });

    private void SwitchProfile(string name)
    {
        if (_profiles.Switch(name, _s)) Toast("Profile", ProfileLogic.SafeName(name));
        else Toast("Profile", $"Profile \"{name}\" not found");
    }

    /// <summary>Automatic profile switching (fullscreen game / low battery). Called when fullscreen, battery or settings change.</summary>
    private void UpdateAutoProfile()
    {
        var act = _autoProfile.Evaluate(new AutoProfileInputs(_s.AutoProfileSwitch, _fs.IsFullscreen, _lastBattery, _s.AdaptiveLowBatteryPercent, _s.ActiveProfile));
        if (act == null) return;
        if (act.SaveRestorePoint) _profiles.Save(AutoProfileSwitcher.RestorePoint, _s);
        if (!_profiles.Switch(act.Target, _s)) { Logger.Info("Auto profile missing: " + act.Target); return; }
        if (act.IsRestore) { _s.ActiveProfile = act.PriorActive; _s.Commit(); }
        Toast("Profile", act.IsRestore ? (act.PriorActive.Length > 0 ? act.PriorActive : "previous settings") + " restored" : act.Target + " (automatic)");
    }

    /// <summary>Always-visible battery chip and live network chip of the compact island (each only when its setting is on).</summary>
    private void UpdateCompactChips()
    {
        var bat = _lastBattery ?? (_s.AlwaysShowBattery ? _battery.Read() : null);
        _island.SetCompactBattery(CompactChips.Battery(bat, _s.AlwaysShowBattery, _s.AdaptiveLowBatteryPercent));
        SetNetChip(_speed);
    }

    private void UpdateAdaptive() => _adaptive.Reevaluate();

    /// <summary>Screen adaptation: frame rate from the monitor's refresh rate (60 on battery / reduced effects), glow strength from the
    /// screen's brightness and the night.</summary>
    private void AdaptScreen()
    {
        bool saving = _island.EffectsReduced || (_lastBattery is { HasBattery: true, PluggedIn: false });
        string? dev = null;
        try { var all = System.Windows.Forms.Screen.AllScreens; if (_s.MonitorIndex >= 0 && _s.MonitorIndex < all.Length) dev = all[_s.MonitorIndex].DeviceName; } catch { }
        FrameGate.Configure(NativeMethods.RefreshRate(dev), _s.MatchRefreshRate, saving);
        bool night = SoundCues.IsQuietHour(DateTime.Now.Hour, _s.QuietHoursStart, _s.QuietHoursEnd);
        _island.SetGlowStrength(ScreenAdapt.GlowStrength(_brightPercent, night), night);
    }
    private int? _brightPercent;

    private void ApplySettings()
    {
        UI(() =>
        {
            Formatters.Use12h = _s.Clock12h;
            if (_startupApplied != _s.StartWithWindows) { StartupManager.Set(_s.StartWithWindows); _startupApplied = _s.StartWithWindows; }
            _tray.Sync(_s);
            _island.ApplySettings();
            UpdateAdaptive();
            AdaptScreen();
            UpdateCompactChips();
            UpdateAutoProfile();
            UpdateVisibility();
            UpdateGameBar();
            UpdateLook(false);
        });
    }

    private void OnDisplayChanged(object? s, EventArgs e) => UI(() => { _island.Reposition(); _tray?.Motion.Resize(); UpdateTicker(); });
    private void OnPowerChanged(object? s, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) UI(() => _island.Reposition()); }
    private void OnSessionSwitch(object? s, SessionSwitchEventArgs e) { if (e.Reason == SessionSwitchReason.SessionUnlock) UI(() => _island.Reposition()); }

    private void Quit()
    {
        Logger.Info("Exit requested");
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        SystemEvents.PowerModeChanged -= OnPowerChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        _screenTick.Stop(); FreeMouse();
        if (_memorySave.IsEnabled) SaveMemory();
        _wheelWin?.Close(); _room?.Close(); _linkBox?.Close();
        _pipe.Dispose(); _fs.Dispose(); _tray.Dispose(); _arbiter.Dispose(); _fpsMeter.Dispose(); _bar?.Close(); _ticker?.Close();
        foreach (var m in _modules) { try { m.Dispose(); } catch (Exception ex) { Logger.Error("Dispose failed", ex); } }
        _ai.Dispose();                                 // the local model server, if the island started it
        _settingsWin?.Close();
        _island.Close();
        Shutdown();
    }
}
