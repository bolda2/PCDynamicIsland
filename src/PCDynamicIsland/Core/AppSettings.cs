using System;
using System.IO;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCDynamicIsland.Core;

/// <summary>An entry of the App Launcher (only user-configured items can ever be launched).</summary>
public sealed class LauncherItem
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Arguments { get; set; } = "";
}

public sealed class AppSettings
{
    // General
    public bool StartWithWindows { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = true;
    public bool ShowTrayIcon { get; set; } = true;
    public int MonitorIndex { get; set; } = -1;          // -1 = primary
    public double OffsetX { get; set; }
    public double OffsetY { get; set; }
    public double IslandScale { get; set; } = DefaultScale;
    public const double DefaultScale = 0.88;              // a little smaller than the first versions: present, never in the way
    public bool QuietSize { get; set; } = true;           // migration marker: the 1.0 default of older versions was moved to DefaultScale once
    public bool AllowDrag { get; set; }
    // Appearance
    public bool DynamicThemes { get; set; } = true;
    public string ThemeName { get; set; } = "Aurora";      // preset name or "Custom"
    public string CustomAccentHex { get; set; } = "#5AC8FA";  // used when ThemeName == "Custom"
    public bool ClickThrough { get; set; }                // the island ignores the mouse completely (clicks / hover pass through to the windows below)
    public bool HideWhenIdle { get; set; }               // fade the compact pill out when no media session exists
    public double AnimationSpeed { get; set; } = 1.0;
    public int AnimationFrameRate { get; set; }          // 0 = WPF default (60); 30..240 = DesiredFrameRate override (needs restart; costs CPU/GPU)
    public bool HoverExpand { get; set; } = true;
    public int HoverDelayMs { get; set; } = 350;          // the cursor must rest on the island this long before it expands (no accidental pop-ups)
    public bool CalmLook { get; set; } = true;            // subtle look: neutral hairline border, dimmed idle pill, smoother compact visualizer
    public IslandPosition Position { get; set; } = IslandPosition.BottomRight;   // quiet corner above the taskbar clock by default
    public bool DockToTop { get; set; }                   // attach the island to the top edge of the screen (notch style)
    public int MotionLevel { get; set; } = 1;             // 0 plain motion, 1 comfortable (default), 2 expressive
    public bool TickerEnabled { get; set; }               // the edge ticker: a slim strip on the screen's edge with the live matches, one page at a time
    public bool TickerTop { get; set; }                   // on the top edge (default: the bottom one)
    public bool TickerHalf { get; set; } = true;          // half the width, on the island's side (off: the whole edge)
    public bool TickerAlways { get; set; }                // also when no match is live: today's kick-offs and what just finished
    public int TickerSeconds { get; set; } = 4;           // how long each match stays
    public bool Sidestep { get; set; } = true;            // click-through: a click under the resting island makes it step aside to the edge
    public bool CornerL { get; set; }                     // corner positions: a thin L of light hugging the screen's corner; the island unfolds from it
    public bool EdgeDock { get; set; }                    // stuck to the right screen edge as a slim tab; slides out for goals and cards
    /// <summary>Where the island sits for layout purposes: the right edge dock behaves like a top-right island (cards open away from the edge).</summary>
    [JsonIgnore] public IslandPosition EffectivePosition => EdgeDock ? IslandPosition.TopRight : Position;
    public LookRotationMode LookMode { get; set; } = LookRotationMode.EveryTrack;   // the island changes its look: every song / hour / day, or a fixed one
    public int LookIndex { get; set; }                    // the look used in Fixed mode (index into Looks.All)
    public int CompactStyleMode { get; set; } = -1;       // resting pill style: -1 = rotate every 20 min, else a CompactStyle index
    public bool AppAwareLook { get; set; } = true;
    public bool GameCenter { get; set; } = true;          // notices games: stats while playing, heat warning, after-game report
    public bool GameBoost { get; set; } = true;
    public bool NetHogAlerts { get; set; } = true;        // ping jumps in a game: tell who is using the connection (and offer to pause it)
    public bool AutoPauseDownloads { get; set; }          // pause downloaders (Steam, Epic, torrents, OneDrive...) by themselves during games
    public bool Clock12h { get; set; } = true;
    public bool WallpaperColors { get; set; } = true;
    public bool SkyWatch { get; set; } = true;
    public bool SpotifyUpNext { get; set; } = true;
    public bool LayoutFixHotkey { get; set; } = true;     // Ctrl+Alt+K: the selected text typed on the wrong layout comes back right (English <-> Arabic)
    public bool OtpCodes { get; set; } = true;            // a notification with a one-time code gets a Copy button
    public bool AppIconsInNotices { get; set; } = true;   // notifications show the app's own icon
    public bool FootballBigMatches { get; set; } = true;  // clasicos, derbies and top clashes: a reminder before kick-off and an evening card
    public bool ClasicoMode { get; set; } = true;         // derby day: a face-to-face card with the countdown and the last meetings
    public string DerbyShown { get; set; } = "";          // derby cards already shown ("match:day|match:soon")
    public bool WeeklyDoctor { get; set; } = true;        // once a week: start-up programs, disks, heat, dust, crashes, with a report
    public string DoctorDay { get; set; } = "";            // the day of the last check-up (yyyy-MM-dd)
    public bool CrashHelp { get; set; } = true;           // a game crashed: why (from Windows' event log) and what to try
    public bool GameDashboard { get; set; } = true;       // while a game runs: FPS, heat, ping, Discord and scores on the second screen
    public bool AskHotkey { get; set; } = true;           // Ctrl+Alt+Q: ask your PC
    public bool SummarizeHotkey { get; set; } = true;     // Ctrl+Alt+S: sum up the article in the browser, or the copied link / text
    public bool LocalAiSummaries { get; set; } = true;    // with Ollama installed, a model on this PC writes the summary (never during a game)
    public bool LocalAiAnswers { get; set; } = true;      // and answers questions Ask your PC doesn't know
    public bool DangerAlerts { get; set; } = true;        // my team's live matches: corners, close free kicks and penalties pulse the island
    public bool EpicFreeGames { get; set; } = true;       // the week's free games on the Epic Games Store
    public bool LiquidGlass { get; set; } = true;
    public bool MarbleFinish { get; set; } = true;        // black marble with gold veins for the island and its cards (wins over liquid glass's body)
    public bool GoldNumbers { get; set; } = true;         // on black marble the highlighted numbers are polished gold instead of white
    public bool VeinGlow { get; set; } = true;            // on black marble the gold veins light up in the colour of the moment (goal, notification, download, charging)
    public bool VeinDance { get; set; } = true;           // on black marble the veins flare with the music's bass, in the album's colour
    public bool ScreenVeins { get; set; } = true;         // my team scores: the veins break out of the island across the screen for two seconds
    public bool GoldDust { get; set; } = true;            // a download, a timer or a focus session finishes: gold dust bursts out of the island
    public bool ShapeShift { get; set; } = true;          // the resting island becomes a ball for a goal and a bell for a reminder, then opens
    public bool GalaxyNights { get; set; } = true;        // from midnight to dawn the marble turns into a night sky, the veins into trails of stars
    public bool HighlightText { get; set; } = true;      // numbers bold and bright with small quiet units; on marble the stone darkens softly behind the text
    public bool CardTopBar { get; set; } = true;          // a thin line in the card's colour along the top of every open card
    public string EpicFreeSeen { get; set; } = "";       // the free games already announced
    public string BigMatchesDay { get; set; } = "";      // the evening card of big matches: shown for this day
    public string TempAlertShown { get; set; } = "";     // heat / cold alerts already shown (key:day)         // see-through island with light catching its edges       // the next song in your Spotify queue on the music card (needs your own Spotify app's Client ID)
    public string SpotifyClientId { get; set; } = "";            // rain and dust storm alerts, and the island's live rain / dust look while it lasts     // the island's colour comes from the desktop wallpaper (album art still wins while music plays)
    public bool Occasions { get; set; } = true;
    public string OccasionShown { get; set; } = "";      // the last occasion moment shown ("Winter:2026-12-05"): once a day           // a short seasonal moment once a day: winter snow, Ramadan lanterns, Eid, New Year, Champions League nights
    public int CardSize { get; set; }                     // open cards: 0 small (default), 1 normal, 2 large; the resting pill keeps its size            // times on the island in the 12-hour clock (8:30 PM)
    public bool GameBar { get; set; } = true;             // in-game bar over fullscreen games: FPS, CPU / GPU, ping, Discord, goals
    public int GameBarCorner { get; set; } = 2;
    public string GameBarExclusiveTold { get; set; } = "";   // games already told that their exclusive fullscreen hides the bar           // GameBarCorner: 0 top left, 1 top centre, 2 top right, 3 bottom left, 4 bottom right
    public bool GameAlertsOverGames { get; set; } = true; // important game alerts show for a few seconds even over a fullscreen game           // High performance power plan while a game runs (your plan comes back afterwards)
    public bool RgbLighting { get; set; } = true;         // the island's moments on RGB lights (OpenRGB / Logitech G HUB, when one runs)
    public bool RgbMusic { get; set; } = true;            // lights breathe with the music's bass in the album colour (not while gaming)
    public bool RgbNotifications { get; set; } = true;
    public bool RgbVolume { get; set; } = true;           // volume / brightness changes fill the keys like a slider    // a notification flashes its app's colour once (never at quiet hours)
    public int OpenRgbPort { get; set; } = 6742;          // OpenRGB's SDK server port
    public bool TeamCenter { get; set; } = true;          // my team's card: form, position, next matches, headlines; match-day heads-up
    public bool ControlCenter { get; set; } = true;       // pull the island down (or up, for bottom corners) for volume, brightness, Wi-Fi, Bluetooth, focus
    public string SettingsTheme { get; set; } = "Follow Windows";   // Settings window + tray menu: Sand, Ember, Aurora Glass, Midnight
    public int IslandSkinMode { get; set; } = 1;          // 0 classic, 1 match the settings theme, 2.. Neo-Glass, Cyber, Nord Frost, Mocha
    public bool FootballTicker { get; set; } = true;      // live scores in the resting island, taking turns between the league's live matches
    public bool WarmLook { get; set; } = true;            // calm resting islands: warm marble, cream and soft gold, the wave shows how far
    public bool CoverLook { get; set; }                   // the resting music island filled with the song's artwork (off: the art, wave and ring)
    public bool TvScore { get; set; } = true;             // a match in the resting island as a TV score bug, in its own island beside the music
    public bool SmartGlowEnabled { get; set; } = true;    // light per activity, notification flash, charging breath, download sweep
    public bool DepthEffects { get; set; } = true;        // soft shadow, glass sheen, edge light, parallax under the cursor
    public bool MatchRefreshRate { get; set; }            // up to 120 fps on fast screens while plugged in (off: a steady 60 fps, smoother for the layered island)
    public bool Fps60Default { get; set; } = true;        // migration marker: 1.3 and earlier turned MatchRefreshRate on by default
    public bool MakeWay { get; set; } = true;             // dragging / selecting across the island, or Ctrl over it, fades it and lets clicks through
    public bool IslandIQ { get; set; } = true;            // learns what you open / ignore and decides what shows, when and for how long (kept on this PC)
    public bool SmartAwareness { get; set; } = true;      // gaming / watching / deep work / call change what pops up and the pill's style
    public bool AppointmentSuggest { get; set; } = true;  // a message with a time ("tomorrow at 8") offers to add it to the calendar
    public bool MorphingUI { get; set; } = true;          // volume becomes a circle with a ring, short glances a small card
    public bool NoticeMotions { get; set; } = true;       // each kind of notification has its own entrance
    public bool SecretAnimations { get; set; } = true;    // hidden moves (triple click, wheel flick, resting cursor, midnight)
    public bool SpectrumVisualizer { get; set; } = true;  // bars follow the real bass / mids / treble of the song (analysed in memory, never recorded)
    public bool BeatGlow { get; set; } = true;            // album-coloured glow in the resting pill that breathes with the bass
    public bool DropIn { get; set; } = true;              // a notification's icon drops into the island before it opens
    public bool HeadphonesCard { get; set; } = true;      // connect animation + battery when Bluetooth headphones connect
    public bool MatchStatsFlip { get; set; } = true;      // full-time card turns over to the match stats
    public bool GoalDrawing { get; set; } = true;         // the goal drawn pass by pass on a pitch under the goal card
    public bool FootballFastGoals { get; set; } = true;   // a goal is also read from ESPN's play-by-play, which runs some seconds ahead of its scoreboard
    public bool GoalSounds { get; set; } = true;          // the replay sounds: a knock per pass, the shot, the net (with the island sounds on)
    public bool SoundCues { get; set; } = true;           // the island's own short sounds (goal, reminder, timer, download, welcome back)
    public int SoundVolume { get; set; } = 60;
    public int QuietHoursStart { get; set; } = 23;        // at night only timers and reminders make a sound (quietly)
    public int QuietHoursEnd { get; set; } = 8;
    public bool AwayDigest { get; set; } = true;          // while you are away (locked / no input) hold everything back, then one summary
    public int AwayMinutes { get; set; } = 5;
    public bool NetChipSmart { get; set; } = true;
    public bool SmartClipboard { get; set; } = true;      // understands copied codes, meeting links, tracking numbers, prices (on this PC only)
    public bool ClipTranslate { get; set; }               // translate copied English sentences to Arabic (sends the sentence to MyMemory) - off by default
    public bool HabitTips { get; set; } = true;           // learned suggestions: usual apps, focus hour, late nights, hotter than usual
    public bool CallDucking { get; set; } = true;         // lower music / video during calls, restore after
    public bool NetDoctor { get; set; } = true;           // internet drops: router or provider? back-online note
    public bool DiskWatch { get; set; } = true;           // warn before a drive fills up        // network chip only while the connection is busy
    public bool AutoQuietOnCall { get; set; } = true;     // while the microphone is in use: only meetings, timers, reminders and warnings pop up
    public int BreakMinutes { get; set; } = 50;           // suggest a short break after this long without a pause (0 = never)
    public bool MorningBriefEnabled { get; set; } = true; // first use of the PC each morning: weather, meetings, matches, reminders
    public string MorningShownDay { get; set; } = "";
    public bool DownloadCards { get; set; } = true;       // a card when a download finishes (open / show / drag it out)
    public bool QuickInput { get; set; } = true;          // Ctrl+Alt+N: quick reminder / note box above the island
    public bool FocusGuardEnabled { get; set; } = true;   // gentle nudge when a chat / game app opens during a focus session
    public bool Ambience { get; set; } = true;            // time-of-day glow along the island's top edge (gold morning, blue night)
    public bool LiveBubble { get; set; } = true;          // second live activity as a bubble beside the island
    public bool UsageSummary { get; set; } = true;        // count time per app (stays on this PC) for the evening recap
    public int SummaryHour { get; set; } = 22;            // hour of the evening recap card (0 = never)
    public bool DiscordEnabled { get; set; }              // Discord voice card (needs your own Discord application, see Settings)
    public string DiscordClientId { get; set; } = "";        // the pill takes the colour and style of the app in front (brand colour or icon colour)
    // Calendar ("next meeting" from an iCal link; opt-in)
    [JsonIgnore] public string CalendarUrl { get => SecretProtector.Unprotect(CalendarUrlProtected); set => CalendarUrlProtected = SecretProtector.Protect(value); }
    public string CalendarUrlProtected { get; set; } = "";   // the secret iCal address, encrypted (DPAPI, current user)
    public int CalendarAlertMinutes { get; set; } = 5;
    // Lyrics, file shelf, quick timer
    public bool LyricsEnabled { get; set; } = true;       // synced lyrics line under the song (sends title / artist / length to lrclib.net)
    public bool ShelfEnabled { get; set; } = true;        // drop files on the island to keep them, drag them out anywhere
    public bool QuickTimerEnabled { get; set; } = true;
    // Live football (ESPN public feed)
    public bool FootballEnabled { get; set; } = true;
    public List<string> FootballLeagues { get; set; } = new() { "eng.1", "esp.1", "uefa.champions", "caf.champions" };
    public string FootballTeams { get; set; } = "";       // comma separated, e.g. "Liverpool, Real Madrid, Al Ahly"
    public bool FootballAlertAll { get; set; } = true;    // goals / kick-off / full-time of every match in the followed leagues (off = only my teams)
    public bool FootballPrematch { get; set; } = true;    // countdown card before kick-off, with the starting XIs when published
    public int FootballPrematchMinutes { get; set; } = 15;
    public bool FootballPhotos { get; set; } = true;      // scorer photo (Wikipedia) / shirt picture (ESPN) on goal cards
    // Temperatures (Argus Monitor data API)
    public bool ThermalWidget { get; set; } = true;
    public int ThermalAlertC { get; set; } = 88;
    // Media
    // Media sources (legacy "SpotifyOnly" was replaced by per-source switches; GSMTC for all except the VLC web fallback)
    public bool SrcSpotify { get; set; } = true;
    public bool SrcYouTubeMusic { get; set; } = true;
    public bool SrcChrome { get; set; } = true;
    public bool SrcBrave { get; set; } = true;
    public bool SrcVlc { get; set; } = true;
    public bool SrcOther { get; set; }                   // any other app that publishes media controls (Edge, Firefox, ...)
    public bool VlcWebEnabled { get; set; } = true;      // poll VLC's HTTP interface when vlc.exe runs and GSMTC doesn't expose it
    public int VlcPort { get; set; } = 8080;
    /// <summary>VLC's "Lua HTTP" password (use this). Stored encrypted (Windows DPAPI, current user) in <see cref="VlcPasswordProtected"/>.</summary>
    [JsonIgnore] public string VlcSecret { get => SecretProtector.Unprotect(VlcPasswordProtected); set => VlcPasswordProtected = SecretProtector.Protect(value); }
    public string VlcPasswordProtected { get; set; } = "";
    /// <summary>Plain-text password written by versions before DPAPI; read once, migrated and removed on load.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? VlcPassword { get; set; }
    public bool ShowArtwork { get; set; } = true;
    public bool ShowVisualizer { get; set; } = true;
    public bool MediaHotkeys { get; set; } = true;
    // Smart features
    public bool SmartExpansion { get; set; } = true;
    public double AutoCollapseSeconds { get; set; } = 5;
    public bool VolumeNotifications { get; set; } = true;
    public bool DeviceNotifications { get; set; } = true;
    public bool WindowsNotifications { get; set; }       // experimental, off by default
    public double NotificationSeconds { get; set; } = 4;
    // Widgets (all optional)
    public bool BatteryWidget { get; set; } = true;
    public bool BatteryNotifications { get; set; } = true;
    public int BatteryLowPercent { get; set; } = 20;
    public bool NetworkWidget { get; set; } = true;
    public bool NetworkLiveChip { get; set; }             // live download/upload speed in the compact island (samples once per second while on)
    public bool AlwaysShowBattery { get; set; }          // battery icon + percentage always visible in the compact island (hidden on PCs without a battery)
    public bool NetworkNotifications { get; set; } = true;
    public bool WeatherWidget { get; set; }              // opt-in: makes HTTPS requests to open-meteo.com
    public string WeatherLocation { get; set; } = "";    // empty = use Windows location (if permitted)
    public bool WeatherFahrenheit { get; set; }
    public int WeatherIntervalMinutes { get; set; } = 30;
    public bool DeviceMood { get; set; } = true;          // how the PC feels, in one word, in the resting island
    public bool WeatherAdvice { get; set; } = true;       // the felt temperature and a line on what to wear in the weather card
    public bool WeatherTipArabic { get; set; } = true;    // the line in Egyptian Arabic (off: English)
    public bool WeatherMorningTip { get; set; } = true;   // once a morning: how hot the day will feel and what to wear
    public string WeatherTipShown { get; set; } = "";     // the day the morning line was last shown (yyyy-MM-dd)
    public bool ClipboardPreview { get; set; }           // opt-in: reads copied text; memory only, never persisted
    public bool SystemWidget { get; set; } = true;        // CPU / RAM card; sampled once per second only while shown
    public bool NotificationHistoryEnabled { get; set; } = true; // last 20 notifications, memory only
    public bool PrivacyIndicator { get; set; } = true;    // "microphone / camera in use" card (reads Windows' own privacy registry keys)
    public bool PerAppVisualizer { get; set; } = true;    // visualizer follows the playing app's own audio level (falls back to master level)
    public bool AdaptiveEffects { get; set; } = true;     // drop visualizer / shorten animations on battery below the threshold
    public int AdaptiveLowBatteryPercent { get; set; } = 30;
    public bool FocusHotkey { get; set; } = true;         // Ctrl+Alt+F start / pause the focus timer
    public bool FocusTimer { get; set; } = true;
    public int FocusWorkMinutes { get; set; } = 25;
    public int FocusBreakMinutes { get; set; } = 5;
    public int FocusLongBreakMinutes { get; set; } = 15;
    public int FocusSessionsBeforeLong { get; set; } = 4;
    public bool FocusAutoStartNext { get; set; }
    public bool FocusSound { get; set; } = true;
    // Wireless device batteries. Sources are tried in order and merged; nothing is ever estimated.
    public bool MouseBatteryWidget { get; set; } = true;
    public bool MouseBatteryNotifications { get; set; } = true;
    public int MouseLowPercent { get; set; } = 15;
    public bool MouseUseHidpp { get; set; } = true;       // read Logitech HID++ directly from the LIGHTSPEED receiver (e.g. G305)
    public bool MouseUseGHub { get; set; } = true;        // ask a running Logitech G HUB over its local websocket
    public bool MouseUseBluetooth { get; set; } = true;   // Windows Bluetooth / HID battery property
    public bool HeadsetBatteryWidget { get; set; } = true;
    public bool HeadsetBatteryNotifications { get; set; } = true;
    public int HeadsetLowPercent { get; set; } = 20;
    // More widgets
    public bool GpuWidget { get; set; } = true;           // GPU load + VRAM via Windows performance counters, sampled only while shown
    public bool BrightnessWidget { get; set; } = true;    // external monitors via DDC/CI (dxva2), changed only on request
    public int BrightnessStep { get; set; } = 10;
    public bool LauncherEnabled { get; set; } = true;
    public List<LauncherItem> LauncherItems { get; set; } = new();
    // Profiles
    public string ActiveProfile { get; set; } = "";
    public bool AutoProfileSwitch { get; set; }          // fullscreen game -> "Gaming", low battery -> "Battery saver", restored afterwards
    // Updates (opt-in: contacts api.github.com only when a repository is configured)
    public string UpdateRepo { get; set; } = DefaultUpdateRepo;   // "owner/repo"; empty = update checks disabled
    public const string DefaultUpdateRepo = "bolda2/PCDynamicIsland";
    public bool UpdateAutoInstall { get; set; } = true;   // a newer release is downloaded, verified and installed by itself (the island restarts)
    /// <summary>Read-only GitHub token for a private repository (fine-grained, Contents: read). Stored encrypted (DPAPI).</summary>
    [JsonIgnore] public string UpdateToken { get => SecretProtector.Unprotect(UpdateTokenProtected); set => UpdateTokenProtected = SecretProtector.Protect(value); }
    public string UpdateTokenProtected { get; set; } = "";
    // Discord voice: your own Discord application (secret typed by you in Settings) and the tokens Discord issues after you approve it
    [JsonIgnore] public string DiscordSecret { get => SecretProtector.Unprotect(DiscordSecretProtected); set => DiscordSecretProtected = SecretProtector.Protect(value); }
    public string DiscordSecretProtected { get; set; } = "";
    [JsonIgnore] public string DiscordAccessToken { get => SecretProtector.Unprotect(DiscordAccessTokenProtected); set => DiscordAccessTokenProtected = SecretProtector.Protect(value); }
    public string DiscordAccessTokenProtected { get; set; } = "";
    [JsonIgnore] public string SpotifyRefreshToken { get => SecretProtector.Unprotect(SpotifyRefreshTokenProtected); set => SpotifyRefreshTokenProtected = SecretProtector.Protect(value); }
    public string SpotifyRefreshTokenProtected { get; set; } = "";
    [JsonIgnore] public string DiscordRefreshToken { get => SecretProtector.Unprotect(DiscordRefreshTokenProtected); set => DiscordRefreshTokenProtected = SecretProtector.Protect(value); }
    public string DiscordRefreshTokenProtected { get; set; } = "";
    public DateTime DiscordTokenExpiryUtc { get; set; }
    public bool UpdateCheckOnStart { get; set; } = true;   // automatic checks (on start and every UpdateCheckIntervalHours)
    public DateTime? UpdateLastCheckUtc { get; set; }
    public int UpdateCheckIntervalHours { get; set; } = 2;
    public bool UpdateIncludePrereleases { get; set; }
    // Brave extension bridge (loopback only, token protected, off by default)
    public bool BraveBridgeEnabled { get; set; }
    public int BraveBridgePort { get; set; } = 47831;
    [JsonIgnore] public string BraveToken { get => SecretProtector.Unprotect(BraveTokenProtected); set => BraveTokenProtected = SecretProtector.Protect(value); }
    public string BraveTokenProtected { get; set; } = "";
    // Adaptive behaviour beyond the low-battery rule
    public bool AdaptiveBatterySaver { get; set; } = true;   // Windows Battery Saver on -> reduced effects
    public bool AdaptiveIdleReduce { get; set; } = true;     // no keyboard/mouse input for N minutes -> reduced effects
    public int AdaptiveIdleMinutes { get; set; } = 5;
    public bool AdaptiveNightDim { get; set; } = true;       // dim the island at night
    public int AdaptiveNightStartHour { get; set; } = 23;
    public int AdaptiveNightEndHour { get; set; } = 7;
    // Icons
    public bool ColoredWeatherIcons { get; set; } = true;
    public bool ColoredTrayIcon { get; set; } = true;
    public int TrayIconStyle { get; set; }                     // 0 the little island, 1 a marble gem, 2 a gold ring
    public bool TrayAnimation { get; set; } = true;
    public List<string> FavoriteColors { get; set; } = new();   // "#RRGGBB", max 12
    // Gaming
    public bool HideInFullscreen { get; set; } = true;
    // Second batch of everyday helpers
    public bool MouseLock { get; set; } = true;           // two screens: a fullscreen game keeps the mouse on its screen (Ctrl+Alt+L lets go)
    public bool MouseLockTold { get; set; }               // the "Ctrl+Alt+L lets go" hint was shown
    public bool GameWheelHotkey { get; set; } = true;     // Ctrl+Alt+G: all the installed games on a wheel
    public bool GamesInIsland { get; set; } = true;       // the installed games in a row in the open island; a click starts one
    public bool MatchRoomAuto { get; set; }               // open the match room on the second screen when two or more matches are live
    public bool DeviceMemory { get; set; } = true;        // what the island showed (30 days, encrypted on this PC) can be searched: Ctrl+Alt+M
    public bool LinkCheck { get; set; } = true;           // a copied or received link that imitates a known site gets a warning
    public bool LinkCheckCloudflare { get; set; } = true; // and Cloudflare's security DNS is asked about the site (only its name is sent)
    public bool RamadanCannon { get; set; } = true;       // in Ramadan: countdown to iftar, the cannon at maghrib, a suhoor reminder
    public int RamadanDayShift { get; set; }              // -1, 0 or +1 days against the calculated Hijri calendar (moon sighting)
    public bool DownloadCounter { get; set; }             // check this app's GitHub download counts and tell the new ones
    public bool FocusGarden { get; set; } = true;         // a palm grows with every finished focus session

    public event Action? Changed;

    [JsonIgnore] public string? FilePath { get; set; }   // null = default %AppData% location (tests inject a temp path)
    private string PathFile => FilePath ?? DefaultPath;
    private static string DefaultPath => Path.Combine(Logger.Dir, "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load(string? path = null)
    {
        var file = path ?? DefaultPath;
        try
        {
            if (File.Exists(file))
            {
                string json = File.ReadAllText(file);
                var s = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                s.FilePath = path;
                // settings from before corner placement: a dragged offset was relative to the top centre, so it is dropped
                if (!json.Contains("\"Position\"", StringComparison.Ordinal)) { s.OffsetX = 0; s.OffsetY = 0; }
                // older versions defaulted to 1.0; move that default (only an untouched default) to the calmer size once
                if (!json.Contains("\"QuietSize\"", StringComparison.Ordinal) && Math.Abs(s.IslandScale - 1.0) < 0.001) s.IslandScale = DefaultScale;
                // settings from before automatic updates: point them at the app's repository and turn automatic checks on
                if (!json.Contains("\"UpdateAutoInstall\"", StringComparison.Ordinal))
                {
                    if (string.IsNullOrWhiteSpace(s.UpdateRepo)) s.UpdateRepo = DefaultUpdateRepo;
                    s.UpdateCheckOnStart = true; s.UpdateCheckIntervalHours = Math.Min(s.UpdateCheckIntervalHours, 2);
                }
                // 1.3 and earlier: "match the refresh rate" was on by default; the steady 60 fps is smoother, so switch it off once
                if (!json.Contains("\"Fps60Default\"", StringComparison.Ordinal)) s.MatchRefreshRate = false;
                s.FavoriteColors ??= new List<string>();   // a hand-edited "FavoriteColors": null must not crash the colour picker
                s.LauncherItems ??= new List<LauncherItem>();
                s.FootballLeagues ??= new List<string>();
                if (!string.IsNullOrEmpty(s.VlcPassword))
                {
                    if (string.IsNullOrEmpty(s.VlcPasswordProtected)) s.VlcSecret = s.VlcPassword;   // migrate plain text -> encrypted
                    s.VlcPassword = null;
                    s.Save();
                }
                return s;
            }
        }
        catch (Exception ex) { Logger.Error("Failed to load settings; using defaults", ex); }
        return new AppSettings { FilePath = path };
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathFile)!);
            var tmp = PathFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, PathFile, true);
        }
        catch (Exception ex) { Logger.Error("Failed to save settings", ex); }
    }

    /// <summary>Persist and notify listeners (call after any edit).</summary>
    public void Commit() { Save(); Changed?.Invoke(); }
    /// <summary>Notify listeners without writing to disk (live previews).</summary>
    public void Notify() => Changed?.Invoke();
}
