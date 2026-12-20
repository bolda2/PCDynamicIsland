using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using PCDynamicIsland.Core;
using PCDynamicIsland.Views;

namespace PCDynamicIsland;

/// <summary>
/// The long promo tour (<c>--widget tour</c>): every feature of the island played with made-up data while the island itself is recorded
/// (never the screen), frame by frame, with the time each scene starts. Run it on a copy with its own data folder (the video tools do).
/// The island is invisible on the screen while it records. Nothing real is read: no messages, no clipboard, no calendar, no location.
/// </summary>
public sealed partial class App
{
    /// <summary>One bar of the soundtrack (72 beats a minute): scenes change on the beat.</summary>
    private const double TourBar = 60.0 / 72 * 4;

    private static float[] CalmBands(double t, int n)
    {
        var b = new float[Math.Max(1, n)];
        for (int i = 0; i < b.Length; i++)
        {
            double slow = 0.5 + 0.5 * Math.Sin(t * (0.9 + 0.17 * i) + i * 1.7), pulse = Math.Pow(0.5 + 0.5 * Math.Sin(t * Math.PI * 2 / 0.8333 - i * 0.4), 3);
            b[i] = (float)Math.Clamp(0.16 + 0.34 * slow + 0.26 * pulse * (1 - i * 0.12), 0, 1);
        }
        return b;
    }

    private static MoveStep TPass(double x1, double y1, double x2, double y2, string who) => new(MoveKind.Pass, x1, y1, x2, y2, who);
    private static MoveStep TRun(double x1, double y1, double x2, double y2, string who) => new(MoveKind.Carry, x1, y1, x2, y2, who);

    private static TeamLineup TourXI(string formation, params string[] names) =>
        new(formation, names.Select((n, i) => new LineupPlayer(n, (i == 0 ? 1 : i + 1).ToString(), i == 0 ? "GK" : i < 5 ? "D" : i < 8 ? "M" : "F")).ToList());

    private static TableRow TRow(int rank, string tag, string team, int played, int pts, int gd, string id, int move = 0, bool live = false) =>
        new(rank, tag, team, played, pts, gd, id, move, live);

    private async void StudioTour(string which)
    {
        if (_studio) return;
        _studio = true;
        bool test = which == "tour-test", looksOnly = which == "tour-looks", extra = which == "tour-extra", shots = which is "tour-shots" or "tour-shots-cards", onlyCards = which == "tour-shots-cards", film = which is "tour-film" or "tour-film-long" or "tour-swap", longFilm = which == "tour-film-long", swap = which == "tour-swap", skip = false;
        string dir = Path.Combine(Path.GetTempPath(), swap ? "PCDynamicIsland-swap" : longFilm ? "PCDynamicIsland-film2" : film ? "PCDynamicIsland-film" : extra ? "PCDynamicIsland-tour2" : "PCDynamicIsland-tour");
        string shotDir = Path.Combine(Logger.Dir, "shots");          // tour-shots: one picture per state instead of a film (the catalogue of looks)
        int shotN = 0;
        var oldPos = _s.Position; bool oldDock = _s.DockToTop, oldEdge = _s.EdgeDock, oldCorner = _s.CornerL; double oldScale = _s.IslandScale;
        var oldBands = _island.BandsProvider; var oldPeak = _island.PeakProvider;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double t0 = 0;
        double Now() => clock.Elapsed.TotalSeconds - t0;
        async Task At(double sec) { double w = sec - Now(); if (w > 0) await Task.Delay(TimeSpan.FromSeconds(w)); }
        void Card(IslandRequest r, double expandAfter = -1, double seconds = 40)
        {
            _mgr.Show(r with { Seconds = seconds }, false);
            if (expandAfter >= 0) After(expandAfter + (shots ? 1.4 : 0), () => _island.PressExpand());      // stills: the closed card is taken first
        }
        void Rest() { _mgr.Show(null, false); _island.Collapse(); }
        var marks = new List<(string Name, double At)>();
        void Mark(string name) => marks.Add((name, Now()));
        try
        {
            if (film) _afterPriority = System.Windows.Threading.DispatcherPriority.Normal;     // the cards' own delays stay on time while every frame is drawn
            Logger.Info("Tour: setting up");
            _island.SetStealth(true);
            _s.Position = IslandPosition.TopCenter; _s.DockToTop = false; _s.EdgeDock = false; _s.IslandScale = 1.0;
            _island.ApplySettings();
            _island.SetShown(true);
            _island.SetPrivacy(false, false, "", "");
            _island.SetCompactBadge(null); _island.SetCompactBadgeIcon(null); _island.SetBubble(null, null, null); _island.SetScoreBug(null, null);
            _island.SetCompactNetwork(null);
            Rest();
            t0 = clock.Elapsed.TotalSeconds;
            _island.BandsProvider = n => CalmBands(Now(), n);
            _island.PeakProvider = () => CalmBands(Now(), 4)[0];
            var art = ReelArt();
            MediaInfo Song() => new() { HasSession = true, IsPlaying = true, Title = "Neon Nights", Artist = "Studio Session", Status = "Playing",
                Duration = TimeSpan.FromSeconds(214), BasePosition = TimeSpan.FromSeconds(31 + Now()), SnapshotUtc = DateTime.UtcNow, Art = art, CanPlayPause = true, Key = "tour" };
            _island.UpdateMedia(Song(), force: true);
            if (!shots && !film) _island.PreviewSkin(6);      // the stills and the ad show the island's own look, the long film a showcase skin

            // ---- made-up football: El Clasico, late, my team scores
            var (live, fin) = ReelMatch();
            var pre = live with { State = "pre", StatusName = "STATUS_SCHEDULED", Clock = "", HomeScore = 0, AwayScore = 0, Goals = Array.Empty<GoalInfo>(), StartUtc = DateTime.UtcNow.AddMinutes(14) };
            var goalCard = ReelGoal();
            var xiHome = TourXI("4-3-3", "Courtois", "Carvajal", "Rudiger", "Militao", "Mendy", "Valverde", "Tchouameni", "Bellingham", "Rodrygo", "Mbappe", "Vinicius");
            var xiAway = TourXI("4-2-3-1", "Ter Stegen", "Kounde", "Cubarsi", "Martinez", "Balde", "Pedri", "De Jong", "Yamal", "Olmo", "Raphinha", "Lewandowski");
            var steps = new[]
            {
                TPass(30, 52, 38, 34, "Tchouameni"), TPass(38, 34, 50, 24, "Valverde"), TPass(50, 24, 62, 38, "Bellingham"), TPass(62, 38, 73, 63, "Camavinga"),
                TRun(73, 63, 79, 66, "Camavinga"), TPass(79, 66, 89, 42, "Vinicius Junior"), TPass(89, 42, 91, 53, "Rodrygo"),
                new MoveStep(MoveKind.Goal, 91, 53, 100, 46.2, "Kylian Mbappe"),
            };
            var move = new GoalMove(steps, 46.2, NetHeight.High, 6, "Kylian Mbappe", "Rodrygo", false, false, 24, false, 0.80, "top right corner");
            var steps2 = new[]
            {
                TPass(42, 70, 58, 62, "Valverde"), TPass(58, 62, 74, 70, "Bellingham"), TPass(74, 70, 86, 58, "Rodrygo"),
                new MoveStep(MoveKind.Goal, 86, 58, 100, 53.4, "Vinicius Junior"),
            };
            var move2 = new GoalMove(steps2, 53.4, NetHeight.Low, 3, "Vinicius Junior", "Rodrygo", false, false, 11, false, 0.14, "bottom left corner");
            var kicks = new[]
            {
                new Kick(true, true, "Vinicius"), new Kick(false, true, "Lewandowski"), new Kick(true, true, "Bellingham"), new Kick(false, false, "Yamal"),
                new Kick(true, true, "Rodrygo"), new Kick(false, true, "Pedri"), new Kick(true, true, "Mbappe"),
            };
            var pens = live with { State = "in", HomePens = 4, AwayPens = 2, Clock = "120'", Goals = Array.Empty<GoalInfo>() };
            var table = new[]
            {
                TRow(1, "BAR", "Barcelona", 18, 43, 24, "83"), TRow(2, "RMA", "Real Madrid", 18, 40, 20, "86", 1, true), TRow(3, "ATM", "Atletico", 18, 38, 15, "1068"),
                TRow(4, "ATH", "Athletic", 18, 33, 11, "93"), TRow(5, "VIL", "Villarreal", 18, 31, 9, "102"), TRow(6, "BET", "Betis", 18, 29, 4, "244"),
                TRow(7, "RSO", "R. Sociedad", 18, 27, 3, "89"), TRow(8, "SEV", "Sevilla", 18, 25, 1, "243"),
            };
            var laliga = Leagues.Find("esp.1");

            // crests download once: show cards that carry them before the camera rolls
            _mgr.Show(goalCard, false);
            await Task.Delay(2400);
            _mgr.Show(MoreCards.Table(laliga, table, () => { }, 1), false);
            await Task.Delay(2600);
            Rest();
            await Task.Delay(1200);

            t0 = clock.Elapsed.TotalSeconds;
            _island.UpdateMedia(Song(), force: true);
            Task<int> done;
            if (shots)
            {
                Directory.CreateDirectory(shotDir);
                foreach (var old in Directory.GetFiles(shotDir, "*.png")) File.Delete(old);
                done = Task.FromResult(0);
                Logger.Info("Tour: taking stills");
            }
            else
            {
                var rec = new IslandRecorder((System.Windows.FrameworkElement)_island.Content, dir, longFilm ? 134 : swap ? 17 : film ? 44 : extra ? 90 : test || looksOnly ? 40 : 380, film ? 2.3 : 2.2, () => _island.PillBounds(), null,
                    () => { _island.RefreshProgress(); }, film && !longFilm ? 60 : 30);
                done = rec.Start();
                Logger.Info("Tour: recording");
            }

            double T = 0;
            // stills: how long after a scene starts the picture is taken (the card has settled), and which scenes get a second one (the card opened, the goal in)
            double Settle(string name) => name switch { "replay" or "replay2" => 2.4, "shootout" => 3.0, "cannon" => 3.5, "prematch" or "table" or "calendar" or "history" => 1.6, "control" => 2.6, _ => 2.0 };
            var second = new Dictionary<string, double> { ["prematch"] = 5.4, ["table"] = 3.8, ["calendar"] = 4.1, ["history"] = 3.9, ["split"] = 6.0, ["replay"] = 5.5 };
            void Still(string name, bool whole = false) { try { _island.SaveStill(Path.Combine(shotDir, $"{++shotN:00}-{name}.png"), 2, whole); } catch (Exception ex) { Logger.Error("Still " + name, ex); } }
            async Task Scene(string name, double bars, Action show, double settle = -1)
            {
                if (onlyCards && name is not ("battery" or "battery-low" or "network" or "message")) return;       // tour-shots-cards: just the cards being redrawn
                if (skip && !name.StartsWith("x-", StringComparison.Ordinal) && name != "end") return;
                await At(T); if (longFilm) T = Math.Max(T, Now()); Mark(name); show(); T += bars * TourBar;    // a late scene still gets its whole length
                if (!shots || name == "end" || name.EndsWith("-end", StringComparison.Ordinal)) return;
                double first = settle > 0 ? settle : Settle(name);
                await Task.Delay(TimeSpan.FromSeconds(first));
                Still(name);
                if (second.TryGetValue(name, out var again)) { await Task.Delay(TimeSpan.FromSeconds(again - first)); Still(name + "-b"); }
            }
            string K() => ":" + DateTime.Now.Ticks;

            if (longFilm)
            {
                // the detailed ad (<c>--widget tour-film-long</c>): every feature in turn, each opening out of the pill, a rest between chapters
                Task Shot(string name, double seconds, Action show) => Scene(name, seconds / TourBar, show);
                var now = DateTime.Now;
                var history = new[]
                {
                    new HistoryItem(now.AddMinutes(-3), "Omar", "\u062C\u0627\u064A \u0627\u0644\u0645\u0627\u062A\u0634 \u0627\u0644\u0646\u0647\u0627\u0631\u062F\u0647\u061F", "WhatsApp"),
                    new HistoryItem(now.AddMinutes(-18), "Meeting soon", "Design review in 12 min", "calendar"),
                    new HistoryItem(now.AddMinutes(-42), "Download finished", "Setup.exe", "downloads"),
                    new HistoryItem(now.AddHours(-2), "Battery low", "9% - plug in your charger", "battery"),
                };
                var stats = new[] { new MatchStat("Possession", 56, 44, true), new MatchStat("Shots", 17, 9, false), new MatchStat("On target", 8, 3, false), new MatchStat("Corners", 7, 4, false) };
                _island.UpdateMedia(MediaInfo.Idle, force: true);
                await Shot("idle", 1.2, Rest);
                // ---- music
                _island.UpdateMedia(Song(), force: true);
                await Shot("music", 2.0, Rest);
                await Shot("player", 3.0, () => _mgr.Show(null, true));
                await Shot("looks", 4.8, () => { for (int i = 1; i <= Looks.All.Length; i++) { var look = Looks.All[i % Looks.All.Length]; After((i - 1) * 0.45, () => _island.ApplyLook(look)); } });
                await Shot("volume", 1.8, () => { Rest(); for (int i = 0; i < 9; i++) { int n = i; After(0.12 * n, () => _island.Present(new IslandRequest(IslandKind.Volume, 3, "film:vol" + n + K(), 2, "Speakers", "", 0.35 + n * 0.06))); } });
                await Shot("rest-1", 0.9, Rest);
                _island.UpdateMedia(MediaInfo.Idle, force: true);
                // ---- messages
                await Shot("message", 2.6, () => Card(new IslandRequest(IslandKind.Notification, 2, "n:WhatsApp|Omar|long", 4, "Omar", "\u062C\u0627\u064A \u0627\u0644\u0645\u0627\u062A\u0634 \u0627\u0644\u0646\u0647\u0627\u0631\u062F\u0647\u061F",
                    Glyph: "", Tint: Color.FromRgb(0x30, 0xD1, 0x58), Motion: "slide", Chip: "WhatsApp")));
                await Shot("code", 2.6, () => Card(CodeCard(new NotificationPosted("Bank", "Your verification code is 482915", "Bank", 4), "482915", "")));
                await Shot("history", 3.4, () => Card(WidgetCards.History(history, 12, () => { }), 1.0));
                await Shot("rest-2", 0.9, Rest);
                // ---- football
                await Shot("prematch", 4.0, () => Card(MoreCards.WithGuess(MoreCards.Prematch(pre, xiHome, xiAway), null, () => { }, new[] { 'W', 'W', 'D', 'W', 'W' }, new[] { 'W', 'L', 'W', 'W', 'D' }), 1.0));
                await Shot("goal", 2.4, () => { goalCard = goalCard with { Key = "goal:long" }; ForgetGoal(goalCard.Key); Card(goalCard); });
                await Shot("replay", 10.4, () => { if (_island.ShowingKey == goalCard.Key) AttachDrawing(goalCard, move); });
                await Shot("yellow", 1.5, () => Card(MoreCards.MatchUpdate(new MatchChange(live with { Clock = "89'" }, "yellow", Card: new CardInfo("Gavi", "89'", false)))));
                await Shot("red", 1.5, () => Card(MoreCards.MatchUpdate(new MatchChange(live with { Clock = "90'+1'" }, "red", Card: new CardInfo("Araujo", "90'+1'", false)))));
                await Shot("var", 1.8, () => Card(MoreCards.MatchUpdate(new MatchChange(live with { Clock = "90'+2'", HomeScore = 2 }, "var", new GoalInfo("Kylian Mbappe", "90'+2'", true, false, false)))));
                await Shot("shootout", 2.6, () => Card(MoreCards.Shootout(pens, kicks)));
                await Shot("shotmap", 2.6, () =>
                {
                    var rnd = new Random(7);
                    var dots = new List<ShotDot> { new(true, ShotOutcome.Goal, 97.3, 49, 23, "Vinicius"), new(false, ShotOutcome.Goal, 94.6, 51, 51, "Lewandowski"), new(true, ShotOutcome.Goal, 95.9, 50.7, 88, "Mbappe"), new(true, ShotOutcome.Goal, 88.5, 50, 93, "Mbappe") };
                    for (int i = 0; i < 24; i++)
                        dots.Add(new ShotDot(i % 7 < 4, i == 11 ? ShotOutcome.Woodwork : (i % 5) switch { 0 => ShotOutcome.Saved, 2 => ShotOutcome.Blocked, 4 => ShotOutcome.Saved, _ => ShotOutcome.Missed }, 70 + rnd.NextDouble() * 25, 22 + rnd.NextDouble() * 56, 3 + i * 3.6, ""));
                    Card(MoreCards.ShotMap(fin, dots));
                });
                await Shot("table", 3.2, () => Card(MoreCards.Table(laliga, table, () => { }, 1), 1.0));
                await Shot("fulltime", 3.2, () => Card(MoreCards.WithSummary(MoreCards.WithStats(MoreCards.MatchUpdate(new MatchChange(fin, "fulltime")), stats), new StarPlayer("Kylian Mbappe", true, "2 goals, 1 assist"), null)));
                await Shot("rest-3", 1.2, Rest);
                // ---- your day
                await Shot("calendar", 3.2, () => Card(MoreCards.Calendar(new[]
                {
                    new CalOccurrence("Design review", "Room 4", now.AddMinutes(12), now.AddMinutes(57), "https://meet.example.com/abc"),
                    new CalOccurrence("Lunch with Sara", "Cafe", now.AddHours(3), now.AddHours(4), ""),
                    new CalOccurrence("Football with the guys", "Pitch 2", now.AddHours(7), now.AddHours(8.5), ""),
                }, DateTime.Now, true, true, "", () => { }, () => { }), 1.2));
                await Shot("focus", 1.8, () => Card(FocusCard(new FocusSnapshot(FocusPhase.Work, FocusRun.Running, TimeSpan.FromMinutes(17) + TimeSpan.FromSeconds(42), TimeSpan.FromMinutes(25), 2))));
                await Shot("garden", 2.8, () => DemoGarden());
                await Shot("timer", 1.8, () => { var tm = new QuickTimerState(); tm.Start(TimeSpan.FromMinutes(10), DateTime.UtcNow); Card(MoreCards.Timer(tm, DateTime.UtcNow, () => { }, () => { }, () => { }, () => { })); });
                await Shot("shelf", 1.8, () => Card(MoreCards.Shelf(new[] { @"C:\Work\Proposal.pdf", @"C:\Work\Logo.png", @"C:\Work\Notes.txt" }, false, () => { }, () => { })));
                await Shot("clipboard", 1.6, () => Card(WidgetCards.Clipboard("https://example.com/trip-photos-2026", () => { })));
                await Shot("summary", 2.4, () => Card(SummaryCard(new DaySummary(DateTime.Today, new[] { new AppUsage("code", "Visual Studio Code", 142, 0xFF4FA8FF), new AppUsage("chrome", "Chrome", 96, 0xFFF5C451), new AppUsage("discord", "Discord", 38, 0xFF7A83FF) }, 312, 4, 100, "A long coding day, with four focus sessions"))));
                await Shot("rest-4", 1.0, Rest);
                // ---- the weather and Ramadan
                await Shot("weather", 2.8, () => DemoWeather("weather-hot"));
                await Shot("rain", 2.8, () => DemoWeather("weather-rain"));
                await Shot("iftar", 3.4, () => ShowIftar(true));
                await Shot("rest-5", 1.0, Rest);
                // ---- the PC
                await Shot("mood", 4.4, () => DemoMood("mood-ram"));
                await Shot("system", 1.6, () => { _island.SetCompactMood(null); Card(WidgetCards.SystemStats(new SystemStatsChanged(37, 61, 9UL * 1024 * 1024 * 1024 + 800_000_000, 16UL * 1024 * 1024 * 1024))); });
                await Shot("gpu", 1.6, () => Card(WidgetCards.Gpu(new GpuStatsChanged("Radeon RX 7800 XT", 58, 6UL * 1024 * 1024 * 1024, 16UL * 1024 * 1024 * 1024))));
                await Shot("thermal", 1.8, () => Card(MoreCards.Thermal(new ThermalReading(68, 74, 41, 63, 1))));
                await Shot("network", 3.4, () =>
                {
                    var down = new List<double>(new[] { 0.4, 2.1, 6.8, 14.2, 22.7, 31.5 }.Select(x => x * 1024 * 1024));
                    double[] next = { 38.2, 41.6, 40.9, 36.4, 29.8, 24.5, 24.9, 33.1, 18.3, 9.2, 24.0, 31.0 };
                    IslandRequest Net(double mb) => WidgetCards.NetSpeed(new NetworkSpeed(mb * 1024 * 1024, (0.2 + 0.07 * mb) * 1024 * 1024, true, "Home Wi-Fi", "Wi-Fi"), down);
                    Card(Net(31.5));
                    for (int i = 0; i < next.Length; i++) { int n = i; After(0.4 + 0.22 * n, () => { down.Add(next[n] * 1024 * 1024); _island.RefreshWidget(Net(next[n])); }); }
                });
                await Shot("hog", 2.6, () => Card(HogCard(new HogVerdict(HogKind.App, "steam", "Steam", 8.4 * 1024 * 1024, true, "", Array.Empty<int>(), Ping: 142, Usual: 38), true, false) with { OnAction1 = null }));
                await Shot("battery", 1.8, () => Card(WidgetCards.Battery(new BatterySnapshot(true, 64, true, true, null), "plugged")));
                await Shot("headset", 1.8, () => Card(DeviceCards.Connected("Wireless Headset", 82, true)));
                await Shot("rest-6", 1.0, Rest);
                // ---- safety and help
                await Shot("link", 3.2, () => DemoLink("link-demo"));
                await Shot("claude", 2.2, () => Card(ClaudeCard(new ClaudeNote("Stop", "", "MyProject", "خلّصت التعديل، والتستات كلها عدّت.", "demo"))));
                await Shot("claude-wait", 2.0, () => Card(ClaudeCard(new ClaudeNote("Notification", "permission_prompt", "MyProject", "Claude needs your permission to use Bash", "demo"))));
                await Shot("crash", 2.8, () => DemoCrash());
                await Shot("rest-end", 2.0, Rest);
                skip = true;                                    // the ordinary scenes below are not played in this recording
            }

            if (swap)
            {
                // one card straight after another, no rest between them (<c>--widget tour-swap</c>): how a card turns into the next
                Task Shot(string name, double seconds, Action show) => Scene(name, seconds / TourBar, show);
                IslandRequest Message(string who, string text, string app, Color tint) =>
                    new(IslandKind.Notification, 2, "n:" + app + "|" + who + "|swap", 4, who, text, Glyph: "\uE8BD", Tint: tint, Chip: app);
                _island.UpdateMedia(MediaInfo.Idle, force: true);
                await Shot("idle", 0.6, Rest);
                await Shot("message", 1.7, () => Card(Message("Omar", "\u062C\u0627\u064A \u0627\u0644\u0645\u0627\u062A\u0634 \u0627\u0644\u0646\u0647\u0627\u0631\u062F\u0647\u061F", "WhatsApp", Color.FromRgb(0x30, 0xD1, 0x58))));
                await Shot("code", 1.7, () => Card(CodeCard(new NotificationPosted("Bank", "Your verification code is 482915", "Bank", 4), "482915", "")));
                await Shot("timer", 1.7, () => { var tm = new QuickTimerState(); tm.Start(TimeSpan.FromMinutes(10), DateTime.UtcNow); Card(MoreCards.Timer(tm, DateTime.UtcNow, () => { }, () => { }, () => { }, () => { })); });
                await Shot("battery", 1.7, () => Card(WidgetCards.Battery(new BatterySnapshot(true, 64, true, true, null), "plugged")));
                await Shot("discord", 1.7, () => Card(Message("Sara", "see you at 9", "Discord", Color.FromRgb(0x58, 0x65, 0xF2))));
                await Shot("mail", 1.7, () => Card(Message("Design review", "starts in 12 minutes", "Outlook", Color.FromRgb(0x0A, 0x84, 0xFF))));
                await Shot("gpu", 1.7, () => Card(WidgetCards.Gpu(new GpuStatsChanged("Radeon RX 7800 XT", 58, 6UL * 1024 * 1024 * 1024, 16UL * 1024 * 1024 * 1024))));
                await Shot("clipboard", 1.7, () => Card(WidgetCards.Clipboard("https://example.com/trip-photos-2026", () => { })));
                await Shot("rest-end", 1.0, Rest);
                skip = true;
            }

            if (film && !longFilm && !swap)
            {
                // the ad's raw footage (<c>--widget tour-film</c>): every card opens out of the resting pill and folds back into it, so any two
                // shots cut together on the same frame
                Task Shot(string name, double seconds, Action show) => Scene(name, seconds / TourBar, show);
                var down = new[] { 0.4, 2.1, 6.8, 14.2, 22.7, 31.5, 38.2, 41.6, 40.9, 36.4, 29.8, 24.5, 24.9, 25.1, 18.3, 9.2, 15.0, 24.0, 31.0, 28.0, 24.5 }.Select(x => x * 1024 * 1024).ToArray();
                _island.UpdateMedia(MediaInfo.Idle, force: true);
                await Shot("idle", 1.6, Rest);
                await Shot("goal", 2.4, () => { goalCard = goalCard with { Key = "goal:film" }; ForgetGoal(goalCard.Key); Card(goalCard); });
                await Shot("replay", 7.6, () => { if (_island.ShowingKey == goalCard.Key) AttachDrawing(goalCard, move); });
                await Shot("rest-a", 1.3, Rest);
                await Shot("message", 2.4, () => Card(new IslandRequest(IslandKind.Notification, 2, "n:WhatsApp|Omar|film", 4, "Omar", "\u062C\u0627\u064A \u0627\u0644\u0645\u0627\u062A\u0634 \u0627\u0644\u0646\u0647\u0627\u0631\u062F\u0647\u061F",
                    Glyph: "", Tint: Color.FromRgb(0x30, 0xD1, 0x58), Motion: "slide", Chip: "WhatsApp")));
                await Shot("rest-b", 1.0, Rest);
                _island.UpdateMedia(Song(), force: true);
                await Shot("music", 1.8, Rest);
                await Shot("player", 2.8, () => _mgr.Show(null, true));
                await Shot("music-b", 1.2, Rest);
                _island.UpdateMedia(MediaInfo.Idle, force: true);
                await Shot("rest-c", 0.8, Rest);
                await Shot("weather", 2.8, () => DemoWeather("weather-hot"));
                await Shot("rest-d", 0.9, Rest);
                await Shot("mood", 4.0, () => DemoMood("mood-ram"));
                await Shot("rest-e", 1.0, () => { Rest(); _island.SetCompactMood(null); });
                // the flurry: one card straight after another, the island reshaping itself each time
                await Shot("m-table", 0.75, () => Card(MoreCards.Table(laliga, table, () => { }, 1)));
                await Shot("m-calendar", 0.75, () => { var n = DateTime.Now; Card(MoreCards.Calendar(new[] { new CalOccurrence("Design review", "Room 4", n.AddMinutes(12), n.AddMinutes(57), "https://meet.example.com/abc"), new CalOccurrence("Lunch with Sara", "Cafe", n.AddHours(3), n.AddHours(4), "") }, n, true, true, "", () => { }, () => { })); });
                await Shot("m-garden", 0.75, () => DemoGarden());
                await Shot("m-network", 0.75, () => Card(WidgetCards.NetSpeed(new NetworkSpeed(24.5 * 1024 * 1024, 3.2 * 1024 * 1024, true, "Home Wi-Fi", "Wi-Fi"), down)));
                await Shot("m-claude", 0.75, () => DemoClaude(false));
                await Shot("m-summary", 0.75, () => Card(SummaryCard(new DaySummary(DateTime.Today, new[] { new AppUsage("code", "Visual Studio Code", 142, 0xFF4FA8FF), new AppUsage("chrome", "Chrome", 96, 0xFFF5C451), new AppUsage("discord", "Discord", 38, 0xFF7A83FF) }, 312, 4, 100, "A long coding day, with four focus sessions"))));
                await Shot("m-shotmap", 1.0, () =>
                {
                    var rnd = new Random(7);
                    var dots = new List<ShotDot> { new(true, ShotOutcome.Goal, 97.3, 49, 23, "Vinicius"), new(false, ShotOutcome.Goal, 94.6, 51, 51, "Lewandowski"), new(true, ShotOutcome.Goal, 88.5, 50, 93, "Mbappe") };
                    for (int i = 0; i < 24; i++)
                        dots.Add(new ShotDot(i % 7 < 4, i == 11 ? ShotOutcome.Woodwork : (i % 5) switch { 0 => ShotOutcome.Saved, 2 => ShotOutcome.Blocked, 4 => ShotOutcome.Saved, _ => ShotOutcome.Missed }, 70 + rnd.NextDouble() * 25, 22 + rnd.NextDouble() * 56, 3 + i * 3.6, ""));
                    Card(MoreCards.ShotMap(fin, dots));
                });
                await Shot("rest-end", 2.0, Rest);
                skip = true;                                    // the ordinary scenes below are not played in this recording
            }

            // ---------------------------------------------------------------- the island and its music
            if (shots && !onlyCards)
            {
                // nothing playing: the resting island, then the PC's one-word mood (chip on the pill, then the card that opens from it)
                _island.UpdateMedia(MediaInfo.Idle, force: true);
                await Scene("idle", 0.6, Rest, 1.2);
                foreach (var mood in new[] { "mood-ok", "mood-busy", "mood-hot", "mood-ram", "mood-tired" })
                {
                    await Scene(mood + "-word", 0.4, () => { Rest(); DemoMood(mood); }, 0.8);
                    await Scene(mood, 0.9, () => { }, 2.4);
                }
                await At(T);
                _island.SetCompactMood(null);
                _island.UpdateMedia(Song(), force: true);
            }
            await Scene("rest", 1.5, Rest);
            if (extra)
            {
                // ---- the second, short recording: the goals from a dead ball and the live network meter (new since the first tour)
                async Task Kind(string name, string who, string minute, bool pen, GoalMove mv, double bars, int home, int away)
                {
                    var c = MoreCards.Goal(live with { HomeScore = home, AwayScore = away, Clock = minute }, new GoalInfo(who, minute, true, false, pen));
                    c = c with { Key = "goal:tour" + K() };
                    await Scene(name + "-goal", 0.9, () => { ForgetGoal(c.Key); Card(c); });
                    await Scene(name, bars, () => { if (_island.ShowingKey == c.Key) AttachDrawing(c, mv); });
                }
                await Kind("x-pen", "Kylian Mbappe", "62'", true, new GoalMove(new[] { new MoveStep(MoveKind.Goal, GoalMoves.PenaltySpotX, 50, 100, 46.2, "Kylian Mbappe") }, 46.2,
                    NetHeight.Low, 0, "Kylian Mbappe", "", true, false, 0, false, 0.14, "bottom right corner", GoalKind.Penalty), 3.0, 2, 1);
                await Kind("x-fk", "Vinicius Junior", "71'", false, new GoalMove(new[] { new MoveStep(MoveKind.Goal, 79.5, 30.4, 100, 47.8, "Vinicius Junior") }, 47.8,
                    NetHeight.High, 0, "Vinicius Junior", "", false, false, 0, false, 0.84, "top right corner", GoalKind.FreeKick), 3.0, 3, 1);
                await Kind("x-corner", "Eder Militao", "78'", false, new GoalMove(new[] { new MoveStep(MoveKind.Cross, 99.5, 99.5, 95.4, 50.7, "Rodrygo"),
                    new MoveStep(MoveKind.Goal, 95.4, 50.7, 100, 48.8, "Eder Militao") }, 48.8, NetHeight.Mid, 1, "Eder Militao", "Rodrygo", false, false, 4, true, 0.38, "centre of the goal",
                    GoalKind.Corner), 3.0, 4, 1);
                await Kind("x-throw", "Kylian Mbappe", "84'", false, new GoalMove(new[] { TPass(86, 97.5, 91, 62, "Carvajal"), new MoveStep(MoveKind.Goal, 91, 62, 100, 47.5, "Kylian Mbappe") },
                    47.5, NetHeight.Low, 1, "Kylian Mbappe", "Carvajal", false, false, 5, false, 0.14, "bottom right corner", GoalKind.ThrowIn), 2.4, 5, 1);
                await Scene("x-network", 1.8, () =>
                {
                    double[] mb = { 0.4, 2.1, 6.8, 14.2, 22.7, 31.5, 38.2, 41.6, 40.9, 36.4, 29.8, 24.5, 24.9, 25.1, 18.3, 9.2, 4.4, 1.3 };
                    Card(WidgetCards.NetSpeed(new NetworkSpeed(0, 0, true, "Home Wi-Fi", "Wi-Fi")));
                    for (int i = 0; i < mb.Length; i++)
                    {
                        int n = i;
                        After(0.25 * n, () => _island.RefreshWidget(WidgetCards.NetSpeed(new NetworkSpeed(mb[n] * 1024 * 1024, (0.2 + 0.07 * mb[n]) * 1024 * 1024, true, "Home Wi-Fi", "Wi-Fi"))));
                    }
                });
                skip = true;                     // the ordinary scenes below are not played in this recording
            }
            await Scene("track", 2, () => Card(new IslandRequest(IslandKind.Track, 1, "track:tour", 12, "Neon Nights", "Studio Session")));
            await Scene("player", 3, () => _mgr.Show(null, true));
            if (!test)
            {
                if (looksOnly) skip = true;
                await Scene("volume", 1.2, () => { for (int i = 0; i < 8; i++) { int n = i; After(0.14 * n, () => _island.Present(new IslandRequest(IslandKind.Volume, 3, "tour:vol" + n + K(), 3, "Speakers", "", 0.55 + n * 0.04))); } });
                await Scene("split", 2.0, () =>
                {
                    Rest();
                    var bug = new ScoreBugData("tour", "RMA", "BAR", "86", "83", 0xFFF5F5F5, 0xFFA50044, "2 \u2013 1", "88'", 2, 1);
                    After(0.5, () => _island.SetScoreBug(bug, null));
                    After(5, () => _island.SetScoreBug(bug with { Middle = "3 \u2013 1", HomeScore = 3, Status = "90'+3'", Scorer = "Kylian Mbappe 88'", ScorerHome = true }, null));
                });
                await Scene("split-end", 0.2, () => { _island.SetScoreBug(null, null); });
            }

            // ---------------------------------------------------------------- football
            await Scene("prematch", 2.6, () => Card(MoreCards.WithGuess(MoreCards.Prematch(pre, xiHome, xiAway), null, () => { },
                new[] { 'W', 'W', 'D', 'W', 'W' }, new[] { 'W', 'L', 'W', 'W', 'D' }), 2.6));
            if (!test) await Scene("kickoff", 1.4, () => Card(MoreCards.MatchUpdate(new MatchChange(live with { Clock = "1'", HomeScore = 0, AwayScore = 0, Goals = Array.Empty<GoalInfo>() }, "kickoff"))));
            if (!test) await Scene("danger", 1.2, () =>
            {
                var d = new Danger("tour" + K(), DangerKind.Corner, true, "86'", 0);
                var colour = Argb(VeinGlowPlan.GoalArgb(live.HomeArgb));
                Card(new IslandRequest(IslandKind.Football, 2, "danger:tour" + K(), 4, DangerWatch.Title(d, live), $"{d.Minute} \u00B7 {live.ScoreLine}", Glyph: "\uE7BA", Tint: colour, Shape: IslandShape.Mini));
                _island.PulseVeins(colour, VeinPulse.Danger, _island.ReducedOnlyForIdle);
            });
            await Scene("goal", 1.3, () => { goalCard = goalCard with { Key = "goal:tour" + K() }; ForgetGoal(goalCard.Key); Card(goalCard); });
            await Scene("replay", 3.1, () => { if (_island.ShowingKey == goalCard.Key) AttachDrawing(goalCard, move); });
            if (!test)
            {
                await Scene("yellow", 1.2, () => Card(MoreCards.MatchUpdate(new MatchChange(live with { Clock = "89'" }, "yellow", Card: new CardInfo("Gavi", "89'", false)))));
                await Scene("red", 1.2, () => Card(MoreCards.MatchUpdate(new MatchChange(live with { Clock = "90'+1'" }, "red", Card: new CardInfo("Araujo", "90'+1'", false)))));
                await Scene("var", 1.6, () => Card(MoreCards.MatchUpdate(new MatchChange(live with { Clock = "90'+2'", HomeScore = 2 }, "var", new GoalInfo("Kylian Mbappe", "90'+2'", true, false, false)))));
                await Scene("penalty", 1.6, () => { var pen = MoreCards.Goal(live with { HomeScore = 3, Clock = "90'+3'" }, new GoalInfo("Kylian Mbappe", "90'+3'", true, false, true)); Card(pen with { Match = pen.Match! with { Tag = "mine" } }); });
                await Scene("replay2", 2.4, () => { var c = MoreCards.Goal(live with { HomeScore = 3, AwayScore = 1, Clock = "73'" }, new GoalInfo("Vinicius Junior", "73'", true, false, false)); c = c with { Key = "goal:tour2" + K() }; Card(MoreCards.GoalReplay(c, move2)); });
                await Scene("shootout", 2.0, () => Card(MoreCards.Shootout(pens, kicks)));
                await Scene("shotmap", 2.2, () =>
                {
                    var rnd = new Random(7);
                    var shots = new List<ShotDot>
                    {
                        new(true, ShotOutcome.Goal, 97.3, 49, 23, "Vinicius"), new(false, ShotOutcome.Goal, 94.6, 51, 51, "Lewandowski"),
                        new(true, ShotOutcome.Goal, 95.9, 50.7, 88, "Mbappe"), new(true, ShotOutcome.Goal, 88.5, 50, 93, "Mbappe"),
                    };
                    for (int i = 0; i < 24; i++)
                        shots.Add(new ShotDot(i % 7 < 4, i == 11 ? ShotOutcome.Woodwork : (i % 5) switch { 0 => ShotOutcome.Saved, 1 => ShotOutcome.Missed, 2 => ShotOutcome.Blocked, 3 => ShotOutcome.Missed, _ => ShotOutcome.Saved },
                            70 + rnd.NextDouble() * 25, 22 + rnd.NextDouble() * 56, 3 + i * 3.6, ""));
                    Card(MoreCards.ShotMap(fin, shots));
                });
                await Scene("table", 2.2, () => Card(MoreCards.Table(laliga, table, () => { }, 1), 1.1));
                await Scene("derby", 1.8, () => DemoDerby());
                await Scene("fulltime", 2.8, () => Card(MoreCards.WithSummary(MoreCards.WithStats(MoreCards.MatchUpdate(new MatchChange(fin, "fulltime")),
                    new[] { new MatchStat("Possession", 56, 44, true), new MatchStat("Shots", 17, 9, false), new MatchStat("On target", 8, 3, false), new MatchStat("Corners", 7, 4, false) }),
                    new StarPlayer("Kylian Mbappe", true, "2 goals, 1 assist"), null)));
                await Scene("football-end", 0.4, Rest);
            }

            if (!test)
            {
                // ------------------------------------------------------------ the PC
                await Scene("battery", 1.5, () => Card(WidgetCards.Battery(new BatterySnapshot(true, 64, true, true, null), "plugged")));
                await Scene("battery-low", 1.1, () => Card(WidgetCards.Battery(new BatterySnapshot(true, 9, false, false, TimeSpan.FromMinutes(14)), "critical")));
                var trail = new[] { 0.4, 2.1, 6.8, 14.2, 22.7, 31.5, 38.2, 41.6, 40.9, 36.4, 29.8, 24.5, 24.9, 25.1, 18.3, 9.2, 15.0, 24.0, 31.0, 28.0, 24.5 }.Select(x => x * 1024 * 1024).ToArray();
                await Scene("network", 1.6, () => Card(WidgetCards.NetSpeed(new NetworkSpeed(24.5 * 1024 * 1024, 3.2 * 1024 * 1024, true, "Home Wi-Fi", "Wi-Fi"), trail)));
                await Scene("hog", 2.0, () =>
                {
                    var hog = new HogVerdict(HogKind.App, "steam", "Steam", 8.4 * 1024 * 1024, true, "", Array.Empty<int>(), Ping: 142, Usual: 38);
                    Card(HogCard(hog, true, false) with { OnAction1 = null });
                });
                await Scene("hog-paused", 1.4, () => Card(new IslandRequest(IslandKind.Summary, 3, "hogpaused:tour", 4, "Steam paused", "It carries on by itself when you quit the game", Glyph: "\uE769", Action1: "Resume", Motion: "check")));
                await Scene("system", 1.1, () => Card(WidgetCards.SystemStats(new SystemStatsChanged(37, 61, 9UL * 1024 * 1024 * 1024 + 800_000_000, 16UL * 1024 * 1024 * 1024))));
                await Scene("gpu", 1.1, () => Card(WidgetCards.Gpu(new GpuStatsChanged("Radeon RX 7800 XT", 58, 6UL * 1024 * 1024 * 1024, 16UL * 1024 * 1024 * 1024))));
                await Scene("thermal", 1.6, () => Card(MoreCards.Thermal(new ThermalReading(68, 74, 41, 63, 1))));
                await Scene("privacy", 1.3, () => Card(WidgetCards.Privacy(new PrivacyChanged(true, false, "Discord", ""))));
                await Scene("headset", 1.6, () => Card(DeviceCards.Connected("Wireless Headset", 82, true)));
                await Scene("brightness", 1.3, () => Card(WidgetCards.Brightness(70, "Monitor 1", false, () => { }, () => { })));
                await Scene("control", 2.2, () =>
                {
                    var cs = new ControlState(0.35, false, "Speakers", 70, true, "Home", true, false, "", false);
                    Card(new IslandRequest(IslandKind.Control, 3, "control:tour", 4, Control: cs));
                    for (int i = 1; i <= 10; i++) { int n = i; After(0.7 + n * 0.17, () => _island.RefreshControl(cs with { Volume = 0.35 + n * 0.05 })); }
                });
                await Scene("pc-end", 0.3, Rest);

                // ------------------------------------------------------------ your day
                await Scene("message", 1.6, () => Card(new IslandRequest(IslandKind.Notification, 2, "n:WhatsApp|Omar|tour", 4, "Omar", "\u062C\u0627\u064A \u0627\u0644\u0645\u0627\u062A\u0634 \u0627\u0644\u0646\u0647\u0627\u0631\u062F\u0647",
                    Glyph: "", Tint: Color.FromRgb(0x30, 0xD1, 0x58), Motion: "slide", Chip: "Telegram")));
                await Scene("clipboard", 1.6, () => Card(WidgetCards.Clipboard("https://github.com/bolda2/PCDynamicIsland", () => { })));
                await Scene("calendar", 2.2, () =>
                {
                    var n = DateTime.Now;
                    Card(MoreCards.Calendar(new[]
                    {
                        new CalOccurrence("Design review", "Room 4", n.AddMinutes(12), n.AddMinutes(57), "https://meet.example.com/abc"),
                        new CalOccurrence("Lunch with Sara", "Cafe", n.AddHours(3), n.AddHours(4), ""),
                        new CalOccurrence("Football with the guys", "Pitch 2", n.AddHours(7), n.AddHours(8.5), ""),
                    }, n, true, true, "", () => { }, () => { }), 1.4);
                });
                await Scene("focus", 1.6, () => Card(FocusCard(new FocusSnapshot(FocusPhase.Work, FocusRun.Running, TimeSpan.FromMinutes(17) + TimeSpan.FromSeconds(42), TimeSpan.FromMinutes(25), 2))));
                await Scene("garden", 2.2, () => DemoGarden());
                await Scene("timer", 1.4, () =>
                {
                    var tm = new QuickTimerState(); tm.Start(TimeSpan.FromMinutes(10), DateTime.UtcNow);
                    Card(MoreCards.Timer(tm, DateTime.UtcNow, () => { }, () => { }, () => { }, () => { }));
                });
                await Scene("shelf", 1.6, () => Card(MoreCards.Shelf(new[] { @"C:\Work\Proposal.pdf", @"C:\Work\Logo.png", @"C:\Work\Notes.txt" }, false, () => { }, () => { })));
                await Scene("history", 1.8, () =>
                {
                    var n = DateTime.Now;
                    Card(WidgetCards.History(new[]
                    {
                        new HistoryItem(n.AddMinutes(-3), "Omar", "\u062C\u0627\u064A \u0627\u0644\u0645\u0627\u062A\u0634 \u0627\u0644\u0646\u0647\u0627\u0631\u062F\u0647", "WhatsApp"),
                        new HistoryItem(n.AddMinutes(-18), "Meeting soon", "Design review in 12 min", "calendar"),
                        new HistoryItem(n.AddMinutes(-42), "Download finished", "Setup.exe", "downloads"),
                        new HistoryItem(n.AddHours(-2), "Battery low", "9% - plug in your charger", "battery"),
                    }, 12, () => { }), 1.2);
                });
                await Scene("weather", 2.0, () => Card(WidgetCards.Weather(new WeatherSnapshot(24, "Clear", "\u2600", "Cairo", DateTime.UtcNow, true, 0), "", false, true)));
                await Scene("weather-rain", 2.0, () => Card(WidgetCards.Weather(new WeatherSnapshot(17, "Light rain", "\uD83C\uDF27", "Cairo", DateTime.UtcNow.AddMinutes(1), true, 61), "", false, true)));
                await Scene("day-end", 0.3, Rest);

                // ------------------------------------------------------------ smart and safe
                await Scene("link", 2.4, () => DemoLink("link-demo"));
                await Scene("link-ok", 1.4, () => { if (LinkCheck.Check("https://github.com/bolda2/PCDynamicIsland") is { } fine) Card(LinkCard(fine, "Discord")); });
                await Scene("claude", 1.6, () => DemoClaude(false));
                await Scene("claude-wait", 1.4, () => DemoClaude(true));
                await Scene("summary", 2.2, () =>
                {
                    var d = new DaySummary(DateTime.Today, new[] { new AppUsage("code", "Visual Studio Code", 142, 0xFF4FA8FF), new AppUsage("chrome", "Chrome", 96, 0xFFF5C451), new AppUsage("discord", "Discord", 38, 0xFF7A83FF) },
                        312, 4, 100, "A long coding day, with four focus sessions");
                    Card(SummaryCard(d));
                });
                await Scene("cannon", 2.8, () =>
                {
                    var (fajr, maghrib) = PrayerTimes.For(DateTime.Today, 30.0444, 31.2357);          // Cairo's public coordinates
                    FireCannon(fajr.ToLocalTime(), maghrib.ToLocalTime(), "\u0627\u0644\u0642\u0627\u0647\u0631\u0629");
                });
                await Scene("smart-end", 0.4, Rest);

                // ------------------------------------------------------------ small things
                await Scene("compact", 2.0, () =>
                {
                    Rest();
                    _island.SetScoreBug(ScoreBugData.ForScore(live with { Clock = "67'" }, TimeSpan.Zero), null);
                    SetBubble(new LiveActivity("tour-match", "RMA 2-1 BAR", -1, 0xFFF5F5F5, FootballMatch.LogoUrl("86"), true, IslandKind.Football, "\u26BD"));
                    _island.SetPrivacy(true, true, "Discord", "Camera");
                });
                await Scene("compact-end", 0.1, () => { _island.SetScoreBug(null, null); SetBubble(null); _island.SetPrivacy(false, false, "", ""); Rest(); });
                await Scene("jelly", 1.2, () => _island.PlayJelly());
                await Scene("rainbow", 1.2, () => _island.PlayRainbow());
                await Scene("galaxy", 1.4, () => _island.PreviewGalaxy());
                await Scene("ball", 1.2, () => _island.PreviewMorph(MorphShape.Ball));
                await Scene("bell", 1.2, () => _island.PreviewMorph(MorphShape.Bell));
                await Scene("discord", 1.2, () => Card(DemoVoice(2)));
                await Scene("crash", 1.2, () => DemoCrash());
                await Scene("update", 1.0, () => Card(WidgetCards.Update("1.7.48", new UpdateStatusChanged(true, "v1.7.49", "Faster goals and the keeper in the replay", "", ""), "", () => { }, () => { }, () => { })));
                await Scene("details-end", 0.3, Rest);
            }
            if (shots && !onlyCards)
            {
                // new since the film was made: the weather as it feels (the tip line, the heat bar) for each kind of day, and the evening card
                foreach (var w in new[] { "weather-hot", "weather-cold", "weather-rain", "weather-mild" })
                    await Scene(w, 0.9, () => DemoWeather(w), 2.4);
                await Scene("iftar", 1.2, () => ShowIftar(true), 2.2);
                await Scene("shots-end", 0.2, Rest);

                // the ten looks: the expanded player in each (the visualizer, the backdrop and the way it opens change with the look)
                foreach (var look in Looks.All)
                    await Scene("look-" + look.Name.ToLowerInvariant().Replace(' ', '-'), 0.9, () => { Rest(); _island.ApplyLook(look); After(0.35, () => _mgr.Show(null, true)); }, 2.6);
                _island.ApplyLook(Looks.All[0]);
                Rest();

                // the windows that open beside the island, each drawn from its own visuals and closed again (moved off the screen at once)
                var known = new HashSet<System.Windows.Window>(Windows.Cast<System.Windows.Window>());
                List<System.Windows.Window> Fresh() => Windows.Cast<System.Windows.Window>().Where(x => !known.Contains(x)).ToList();
                async Task Shoot(string name, Action open, double wait = 2.0, double k = 1.5)
                {
                    try
                    {
                        open();
                        foreach (var x in Fresh()) { x.ShowInTaskbar = false; x.Left = -20000; x.Top = -20000; }
                        await Task.Delay(TimeSpan.FromSeconds(wait));
                        foreach (var x in Fresh()) Stills.SaveWindow(x, Path.Combine(shotDir, $"{++shotN:00}-win-{name}.png"), k);
                    }
                    catch (Exception ex) { Logger.Error("Window still " + name, ex); }
                    finally { foreach (var x in Fresh()) { try { x.Close(); } catch { } } }
                }
                await Shoot("ask", () => OpenAsk());
                await Shoot("link-box", () => OpenLinkBox("https://steamcomrnunity-gift.com/login"), 2.4);
                await Shoot("quick-note", () => { if (_s.QuickInput) OpenQuickInput(); });
                await Shoot("match-room", () => DemoRoom(), 3.0);
                try
                {
                    ShowSettings();
                    if (_settingsWin is { } settings)
                    {
                        settings.ShowInTaskbar = false; settings.Left = -20000; settings.Top = -20000;
                        await Task.Delay(1500);
                        await settings.SavePagesAsync(t => Path.Combine(shotDir, $"{++shotN:00}-settings-" + (t.Length == 0 ? "window" : new string(t.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-')) + ".png"), 1.25);
                        settings.Close();
                    }
                }
                catch (Exception ex) { Logger.Error("Settings stills", ex); }
                try
                {
                    DemoTicker();
                    if (_ticker is { } strip)
                    {
                        strip.Left = -20000; strip.Top = -20000;
                        await Task.Delay(1800); Stills.SaveWindow(strip, Path.Combine(shotDir, $"{++shotN:00}-win-ticker.png"), 2);
                        await Task.Delay(2600); Stills.SaveWindow(strip, Path.Combine(shotDir, $"{++shotN:00}-win-ticker-b.png"), 2);
                        await Task.Delay(2600); Stills.SaveWindow(strip, Path.Combine(shotDir, $"{++shotN:00}-win-ticker-goal.png"), 2);
                        strip.Close(); _ticker = null;
                    }
                }
                catch (Exception ex) { Logger.Error("Ticker stills", ex); }

                // the island away from its place: a tab on the right edge, a corner of light, tucked aside (these settings change only inside this copy)
                try
                {
                    async Task Whole(string name, double wait) { await Task.Delay(TimeSpan.FromSeconds(wait)); Still(name, true); }
                    _s.Position = IslandPosition.TopRight; _s.CornerL = false; _s.EdgeDock = true; _island.ApplySettings();
                    await Whole("edge-dock-away", 2.6);
                    Card(new IslandRequest(IslandKind.Track, 1, "track:dock" + K(), 12, "Neon Nights", "Studio Session"));
                    await Whole("edge-dock-out", 2.8);
                    Rest(); _s.EdgeDock = false; _s.CornerL = true; _island.ApplySettings();
                    await Whole("corner-light-away", 2.8);
                    Card(new IslandRequest(IslandKind.Track, 1, "track:corner" + K(), 12, "Neon Nights", "Studio Session"));
                    await Whole("corner-light-out", 2.8);
                    Rest(); _s.CornerL = false; _island.ApplySettings();
                    await Task.Delay(1500);
                    _island.PreviewTuck();
                    await Whole("tucked-aside", 1.8);
                }
                catch (Exception ex) { Logger.Error("Edge stills", ex); }
            }
            await Scene("end", 2, Rest);
            await At(T);
            int frames = await done;
            if (shots)
            {
                await File.WriteAllTextAsync(Path.Combine(shotDir, "done.txt"), shotN.ToString());
                Logger.Info($"Tour: done, {shotN} stills in {shotDir}");
            }
            else
            {
                await File.WriteAllLinesAsync(Path.Combine(dir, "scenes.csv"), marks.Select(m => FormattableString.Invariant($"{m.Name},{m.At:0.000}")));
                Logger.Info($"Tour: done, {frames} frames, {marks.Count} scenes, {T:0.0} s");
            }
        }
        catch (Exception ex) { Logger.Error("Tour failed", ex); }
        finally
        {
            _island.SetStealth(false);
            _island.BandsProvider = oldBands; _island.PeakProvider = oldPeak;
            _island.PreviewSkin(null);
            _s.Position = oldPos; _s.DockToTop = oldDock; _s.EdgeDock = oldEdge; _s.CornerL = oldCorner; _s.IslandScale = oldScale;
            _island.ApplySettings();
            Rest();
            _island.UpdateMedia(_lastMedia, force: true);
            _studio = false;
            _island.SetPrivacy(_privMic && _s.PrivacyIndicator, _privCam && _s.PrivacyIndicator, "", "");
            SetNetChip(_speed);
            UpdateBadge(); UpdateVisibility();
        }
    }
}
