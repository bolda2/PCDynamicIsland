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

    private async void StudioTour(string which)
    {
        if (_studio) return;
        _studio = true;
        bool test = which == "tour-test";
        string dir = Path.Combine(Path.GetTempPath(), "PCDynamicIsland-tour");
        var oldPos = _s.Position; bool oldDock = _s.DockToTop; double oldScale = _s.IslandScale;
        var oldBands = _island.BandsProvider; var oldPeak = _island.PeakProvider;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double t0 = 0;
        double Now() => clock.Elapsed.TotalSeconds - t0;
        async Task At(double sec) { double w = sec - Now(); if (w > 0) await Task.Delay(TimeSpan.FromSeconds(w)); }
        void Card(IslandRequest r, bool expanded = false, double seconds = 30) => _mgr.Show(r with { Seconds = seconds }, expanded);
        void Rest() { _mgr.Show(null, false); _island.Collapse(); }
        var marks = new List<(string Name, double At)>();
        void Mark(string name) => marks.Add((name, Now()));
        try
        {
            Logger.Info("Tour: setting up");
            _island.SetStealth(true);
            _s.Position = IslandPosition.TopCenter; _s.DockToTop = false; _s.IslandScale = 1.0;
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
                Duration = TimeSpan.FromSeconds(214), BasePosition = TimeSpan.FromSeconds(71 + Now()), SnapshotUtc = DateTime.UtcNow, Art = art, CanPlayPause = true, Key = "tour" };
            _island.UpdateMedia(Song(), force: true);
            _island.PreviewSkin(6);

            // made-up football
            var (live, fin) = ReelMatch();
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

            // the crests download once: show a card with them before the camera rolls
            _mgr.Show(goalCard, false);
            await Task.Delay(2400);
            Rest();
            await Task.Delay(1600);

            t0 = clock.Elapsed.TotalSeconds;
            _island.UpdateMedia(Song(), force: true);
            var rec = new IslandRecorder((System.Windows.FrameworkElement)_island.Content, dir, test ? 40 : 260, 2.2, () => _island.PillBounds(), null,
                () => { _island.RefreshProgress(); }, 30);
            var done = rec.Start();
            Logger.Info("Tour: recording");

            double T = 0;
            async Task Scene(string name, double bars, Action show)
            {
                await At(T); Mark(name); show(); T += bars * TourBar;
            }

            await Scene("rest", 1.5, Rest);
            await Scene("track", 2, () => Card(new IslandRequest(IslandKind.Track, 1, "track:tour", 12, "Neon Nights", "Studio Session")));
            await Scene("player", 3, () => _mgr.Show(null, true));
            if (!test)
            {
                await Scene("skins", 0, () => { _mgr.Show(null, false); _island.Collapse(); });
            }
            await Scene("goal", 1.2, () => { goalCard = goalCard with { Key = "goal:tour:" + DateTime.Now.Ticks }; ForgetGoal(goalCard.Key); Card(goalCard, false, 30); });
            await Scene("replay", 5, () => { if (_island.ShowingKey == goalCard.Key) AttachDrawing(goalCard, move); });
            await Scene("full-time", 2, () => Card(MoreCards.WithSummary(MoreCards.WithStats(MoreCards.MatchUpdate(new MatchChange(fin, "fulltime")),
                new[] { new MatchStat("Possession", 56, 44, true), new MatchStat("Shots", 17, 9, false), new MatchStat("On target", 8, 3, false), new MatchStat("Corners", 7, 4, false) }),
                new StarPlayer("Kylian Mbappe", true, "2 goals, 1 assist"), null)));
            await Scene("end", 2, Rest);
            await At(T);
            int frames = await done;
            await File.WriteAllLinesAsync(Path.Combine(dir, "scenes.csv"), marks.Select(m => FormattableString.Invariant($"{m.Name},{m.At:0.000}")));
            Logger.Info($"Tour: done, {frames} frames, {marks.Count} scenes");
        }
        catch (Exception ex) { Logger.Error("Tour failed", ex); }
        finally
        {
            _island.SetStealth(false);
            _island.BandsProvider = oldBands; _island.PeakProvider = oldPeak;
            _island.PreviewSkin(null);
            _s.Position = oldPos; _s.DockToTop = oldDock; _s.IslandScale = oldScale;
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
