using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland;

/// <summary>The goal drawn pass by pass on its card, and the match's shot map.</summary>
public sealed partial class App
{
    private readonly Dictionary<string, GoalMove> _moves = new();
    private readonly Dictionary<string, IslandRequest> _filled = new();      // goal cards whose scorer was filled in after they were shown

    /// <summary>The newest version of a goal card: later additions build on it, so a name that came in afterwards stays.</summary>
    private IslandRequest Latest(IslandRequest card) => _filled.TryGetValue(card.Key, out var f) ? f : card;

    /// <summary>A new goal at this score (one VAR took away can be scored again): nothing of the old one carries over.</summary>
    private void ForgetGoal(string key) { _filled.Remove(key); _buildUps.Remove(key); _moves.Remove(key); _assists.Remove(key); }

    private readonly Dictionary<string, string> _assists = new();

    /// <summary>Who set the goal up joins its card (on show, or still waiting its turn).</summary>
    private void AttachAssist(IslandRequest card, string assist)
    {
        _assists[card.Key] = assist;
        if (_assists.Count > 20) _assists.Remove(_assists.Keys.First());
        var upd = WithBuildUp(Latest(card));
        if (_island.ShowingKey == card.Key) _island.RefreshWidget(upd);
        else _mgr.UpdateWaiting(upd);
    }

    /// <summary>The goal's move is drawn as soon as the play-by-play has it: a goal read from there already has its plays in hand (the first
    /// look is at once), a goal the scoreboard announced first is looked for every few seconds for about a minute. The drawing joins the goal
    /// card (which then stays long enough to watch it), or brings the goal back as a short replay if the card has gone.</summary>
    private async Task AddGoalMoveAsync(IslandRequest card, FootballMatch m, GoalInfo g)
    {
        if (card.Match == null) return;
        try
        {
            double waited = 0;
            foreach (double at in new[] { 0.3, 2, 4, 7, 10, 14, 19, 26, 35 })
            {
                await Task.Delay(TimeSpan.FromSeconds(at - waited)); waited = at;
                var now = Fresh(m);
                if (g.ForHome ? now.HomeScore < m.HomeScore : now.AwayScore < m.AwayScore) return;     // VAR took the goal away
                var move = _football.CachedPlays(m.Id) is { } held ? GoalMoves.Parse(held, m, g) : null;
                if (move == null && at >= 2 && await _football.RecentPlaysAsync(m.LeagueId, m.Id) is { } plays) move = GoalMoves.Parse(plays, m, g);
                if (move == null) continue;
                if (_s.GoalDrawing) AttachDrawing(card, move);
                else if (move.Assist.Length > 0) AttachAssist(card, move.Assist);
                return;
            }
        }
        catch (Exception ex) { Logger.Info("Goal drawing: " + ex.GetType().Name); }
    }

    /// <summary>The drawing joins the card on show (which stays long enough to watch it), or the one still waiting its turn; if the card has
    /// already gone, the goal comes back as a replay.</summary>
    private void AttachDrawing(IslandRequest card, GoalMove move)
    {
        _moves[card.Key] = move;
        if (_moves.Count > 20) _moves.Remove(_moves.Keys.First());
        var upd = WithBuildUp(Latest(card));                        // now with the drawing (and its replay button)
        if (_island.ShowingKey == card.Key)
        {
            _island.RefreshWidget(upd);
            _mgr.KeepOpen(upd, GoalMoves.Seconds(move) + 5);
        }
        else if (!_mgr.UpdateWaiting(upd)) _mgr.Submit(MoreCards.GoalReplay(upd, move));
    }

    /// <summary>A card with a drawing gets a button to watch it again.</summary>
    private IslandRequest Replayable(IslandRequest card) =>
        card.Match?.Move is not { } move ? card : card with
        {
            Action1 = "Replay",
            OnAction1 = () =>
            {
                if (_island.ReplayDrawing() > 0 && _island.ShowingCard is { } showing) _mgr.KeepOpen(showing, GoalMoves.Seconds(move) + 5);
            },
        };

    /// <summary>The replay's own sound track (a knock per pass, the shot, the net), timed to the drawing; as loud as the goal cue is
    /// allowed to be right now.</summary>
    private void PlayMoveSound(GoalMove move, double startsIn)
    {
        if (!_s.GoalSounds) return;
        var (play, gain) = SoundCues.Decide(Cue.Goal, _s.SoundCues, _onCall, _focusSnap is { Run: FocusRun.Running }, _away, DateTime.Now.Hour, _s.QuietHoursStart, _s.QuietHoursEnd);
        if (!play) return;
        double vol = Math.Clamp(_s.SoundVolume, 0, 100) / 100.0 * gain * 0.6;
        _ = Task.Run(async () =>
        {
            try
            {
                var wav = SoundCues.MoveTrack(move, vol);
                await Task.Delay(TimeSpan.FromSeconds(startsIn));
                using var ms = new System.IO.MemoryStream(wav);
                using var p = new System.Media.SoundPlayer(ms);
                p.PlaySync();
            }
            catch (Exception ex) { Logger.Info("Replay sound failed: " + ex.GetType().Name); }
        });
    }

    /// <summary>Every shot of the match so far, where it was taken.</summary>
    private async Task ShowShotMapAsync(FootballMatch m)
    {
        try
        {
            var json = await _football.SummaryJsonAsync(m.LeagueId, m.Id);
            var shots = json != null ? GoalMoves.ParseShots(json, m) : new List<ShotDot>();
            _mgr.Show(shots.Count > 0 ? MoreCards.ShotMap(Fresh(m), shots)
                : new IslandRequest(IslandKind.Football, 2, "shots:none:" + m.Id, 6, "Shot map", "No shot positions for this match yet", Glyph: "⚽"), true);
        }
        catch (Exception ex) { Logger.Info("Shot map: " + ex.GetType().Name); }
    }

    private static FootballMatch DemoMatch(int home, int away, string state, string clock) =>
        new("demo-goal", "eng.1", "Everton", "EVE", 0xFF1F4DB8, home, "Fulham", "FUL", 0xFFF5F5F5, away, state, state == "in" ? "STATUS_IN_PROGRESS" : "STATUS_FULL_TIME",
            clock, "", DateTime.UtcNow, Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), "368", "370");

    /// <summary>Terminal preview (<c>--widget goal-draw</c>): a goal card, then a few seconds later the nine-pass move behind it is drawn,
    /// the same way it happens in a live match.</summary>
    private async void DemoGoalDraw(string spot = "low")
    {
        static MoveStep Pass(double x1, double y1, double x2, double y2, string who) => new(MoveKind.Pass, x1, y1, x2, y2, who);
        static MoveStep Run(double x1, double y1, double x2, double y2, string who) => new(MoveKind.Carry, x1, y1, x2, y2, who);
        var steps = new[]
        {
            Pass(52.1, 9.5, 53.1, 25.9, "Kevin"), Pass(52.5, 25.9, 36.7, 14.4, "Hugo Larsson"), Pass(37.1, 14.2, 38.1, 33.6, "David Affengruber"),
            Pass(38, 33.9, 45.1, 64.4, "Sander Berge"), Pass(45.4, 65.6, 53.3, 82, "Shea Charles"), Run(53.3, 82, 65.3, 86.5, "Calvin Bassey"),
            Pass(65.3, 86.5, 76.2, 95.5, "Calvin Bassey"), Pass(76.5, 95.5, 80.3, 74.4, "Antonee Robinson"), Run(80.3, 74.4, 81.5, 68.3, "César Palacios"),
            Pass(81.5, 68.3, 86.8, 43.9, "César Palacios"), Pass(86.9, 43.3, 89.1, 49.4, "Rodrigo Muniz"), Run(89.1, 49.4, 93.6, 51, "Hugo Larsson"),
            new MoveStep(MoveKind.Goal, 93.6, 51, 100, 48.4, "Hugo Larsson"),
        };
        // where in the net it goes: low to the right (the keeper dives right), the top left corner (left), or down the middle (he stays)
        var (goalY, height, frac, zone) = spot switch
        {
            "top" => (53.9, NetHeight.High, 0.84, "top left corner"),
            "mid" => (50.4, NetHeight.Mid, 0.40, "centre of the goal"),
            _ => (47.2, NetHeight.Low, 0.17, "bottom right corner"),
        };
        steps[^1] = steps[^1] with { Y2 = goalY };
        var move = new GoalMove(steps, goalY, height, 9, "Hugo Larsson", "Rodrigo Muniz", false, false, 31, false, frac, zone);
        if (DemoDeadBall(spot) is { } dead) move = dead;
        var card = MoreCards.Goal(DemoMatch(1, 1, "in", "22'"), new GoalInfo("Hugo Larsson", "22'", false, false, spot == "pen"));
        ForgetGoal(card.Key);
        _mgr.Show(card, false);
        await Task.Delay(4000);
        if (_island.ShowingKey == card.Key) AttachDrawing(card, move);
    }

    /// <summary>Made-up goals of each kind for the previews (<c>--widget goal-draw-pen / -fk / -corner / -throw / -counter</c>); null for the others.</summary>
    internal static GoalMove? DemoDeadBall(string kind)
    {
        static MoveStep Pass(double x1, double y1, double x2, double y2, string who) => new(MoveKind.Pass, x1, y1, x2, y2, who);
        switch (kind)
        {
            case "pen":
                return new GoalMove(new[] { new MoveStep(MoveKind.Goal, GoalMoves.PenaltySpotX, 50, 100, 46.2, "Hugo Larsson") }, 46.2, NetHeight.Low, 0, "Hugo Larsson", "",
                    true, false, 0, false, 0.14, "bottom right corner", GoalKind.Penalty);
            case "fk":
                return new GoalMove(new[] { new MoveStep(MoveKind.Goal, 79.5, 30.4, 100, 47.8, "Hugo Larsson") }, 47.8, NetHeight.High, 0, "Hugo Larsson", "",
                    false, false, 0, false, 0.84, "top right corner", GoalKind.FreeKick);
            case "corner":
                return new GoalMove(new[] { new MoveStep(MoveKind.Cross, 99.5, 99.5, 95.4, 50.7, "Antonee Robinson"), new MoveStep(MoveKind.Goal, 95.4, 50.7, 100, 48.8, "Hugo Larsson") },
                    48.8, NetHeight.Mid, 1, "Hugo Larsson", "Antonee Robinson", false, false, 4, true, 0.38, "centre of the goal", GoalKind.Corner);
            case "throw":
                return new GoalMove(new[] { Pass(86, 97.5, 91, 62, "Calvin Bassey"), new MoveStep(MoveKind.Goal, 91, 62, 100, 47.5, "Hugo Larsson") },
                    47.5, NetHeight.Low, 1, "Hugo Larsson", "Calvin Bassey", false, false, 5, false, 0.14, "bottom right corner", GoalKind.ThrowIn);
            case "counter":
                return new GoalMove(new[]
                {
                    Pass(38, 52, 58, 40, "Sander Berge"), Pass(58, 40, 74, 28, "Antonee Robinson"), Pass(74, 28, 88, 44, "Rodrigo Muniz"), new MoveStep(MoveKind.Goal, 88, 44, 100, 53.9, "Hugo Larsson"),
                }, 53.9, NetHeight.High, 3, "Hugo Larsson", "Rodrigo Muniz", false, false, 8, false, 0.84, "top left corner", GoalKind.Counter);
            default: return null;
        }
    }

    /// <summary>Terminal preview (<c>--widget shot-map</c>).</summary>
    private void DemoShotMap()
    {
        var rnd = new Random(7);
        var shots = new List<ShotDot>
        {
            new(true, ShotOutcome.Goal, 97.3, 49, 19, "Barry"), new(false, ShotOutcome.Goal, 93.6, 51, 22, "Larsson"),
            new(true, ShotOutcome.Goal, 95.9, 50.7, 68, "Dewsbury-Hall"), new(false, ShotOutcome.Goal, 95.8, 52.4, 82, "Tete"),
        };
        for (int i = 0; i < 22; i++)
        {
            var outcome = (i % 5) switch { 0 => ShotOutcome.Saved, 1 => ShotOutcome.Missed, 2 => ShotOutcome.Blocked, 3 => ShotOutcome.Missed, _ => ShotOutcome.Saved };
            shots.Add(new ShotDot(i % 7 < 4, i == 11 ? ShotOutcome.Woodwork : outcome, 70 + rnd.NextDouble() * 25, 22 + rnd.NextDouble() * 56, 3 + i * 4, ""));
        }
        _mgr.Show(MoreCards.ShotMap(DemoMatch(2, 2, "post", "FT"), shots), false);
    }
}
