using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The goal replay under the goal card: a pitch in 3D seen from the stands with a camera that follows the ball, the move drawn pass by
/// pass (players, runs, lofted crosses, a live caption), the finish in slow motion into a net that bulges, then the view from behind the
/// shooter, and at last the whole move with its numbers. The timing and the camera are <see cref="GoalStage"/>'s.
/// </summary>
public sealed partial class MatchBoard
{
    private static readonly Brush NightSky = Frozen(new LinearGradientBrush(Color.FromRgb(0x05, 0x08, 0x12), Color.FromRgb(0x0C, 0x16, 0x14), 90));
    private static readonly Brush Surround = Frozen(new SolidColorBrush(Color.FromRgb(0x0A, 0x23, 0x17)));
    private static readonly Brush Grass = Frozen(new LinearGradientBrush(Color.FromRgb(0x0F, 0x3A, 0x24), Color.FromRgb(0x17, 0x52, 0x31), 90));
    private static readonly Brush Flood = Frozen(new RadialGradientBrush(Color.FromArgb(0x55, 0xE8, 0xF0, 0xFF), Color.FromArgb(0, 0xE8, 0xF0, 0xFF)));
    // the crowd on the far side: the same seats every time (x along the stand, height up it, which colour)
    private static readonly (double X, double H, int C)[] Crowd = Seats();

    private static (double, double, int)[] Seats()
    {
        var rnd = new Random(5);
        return Enumerable.Range(0, 230).Select(_ => (rnd.NextDouble() * 140 - 70, 1.2 + rnd.NextDouble() * 8.5, rnd.Next(6))).ToArray();
    }

    private void DrawMove(DrawingContext dc, MatchView v, FootballMatch m, double w)
    {
        var mv = v.Move;
        if (mv == null || _moveAt < 0 || mv.Steps.Count == 0) return;
        double show = OutCubic(P(_panelAt, 0.45));
        if (show <= 0) return;
        var r = new Rect(14, 126, w - 28, MatchViewLayout.MovePanelH - 4);
        double t = _t - _moveAt, cutIn = GoalStage.CutInAt(mv), overview = GoalStage.OverviewAt(mv);
        dc.PushOpacity(show);
        dc.PushClip(new RectangleGeometry(r, 14, 14));
        if (t >= cutIn && t < overview) DrawGoalMouth(dc, v, m, mv, r, t - cutIn);
        else DrawBroadcast(dc, v, m, mv, r, t);
        // a quick flash of light between the two views
        double wipe = Math.Max(1 - Math.Abs(t - cutIn) / 0.12, 1 - Math.Abs(t - overview) / 0.12);
        if (wipe > 0 && t < overview + 0.12) dc.DrawRectangle(B(Alpha(White, 0.45 * wipe)), null, r);
        dc.Pop();
        dc.DrawRoundedRectangle(null, new Pen(B(0x66D8B25E), 1), r, 14, 14);
        dc.Pop();
    }

    private static Point Pt((double X, double Y, double Depth) p) => new(p.X, p.Y);

    private static StreamGeometry Path3(StageLens lens, bool closed, IEnumerable<(double X, double Y, double Z)> world)
    {
        var pts = world.Select(p => Pt(lens.Project(p.X, p.Y, p.Z))).ToArray();
        return Shape(closed, pts);
    }

    private static StreamGeometry Quad(StageLens lens, double x0, double z0, double x1, double z1) =>
        Path3(lens, true, new[] { (x0, 0.0, z0), (x1, 0.0, z0), (x1, 0.0, z1), (x0, 0.0, z1) });

    // ------------------------------------------------------------------ the broadcast view
    private void DrawBroadcast(DrawingContext dc, MatchView v, FootballMatch m, GoalMove mv, Rect r, double t)
    {
        bool home = v.Goal?.ForHome ?? true;
        uint team = Visible(home ? m.HomeArgb : m.AwayArgb), other = Visible(home ? m.AwayArgb : m.HomeArgb);
        double hit = GoalStage.HitAt(mv);
        double shake = t > hit && t < hit + 0.32 ? (1 - (t - hit) / 0.32) * 3.2 : 0;
        var lens = new StageLens(GoalStage.CameraAt(mv, t), r.Left + Math.Sin(t * 83) * shake, r.Top + Math.Cos(t * 71) * shake, r.Width, r.Height);

        // night sky, floodlights and the far stand
        dc.DrawRectangle(NightSky, null, r);
        dc.DrawEllipse(Flood, null, new Point(r.Left + 40, r.Top), 80, 60);
        dc.DrawEllipse(Flood, null, new Point(r.Right - 40, r.Top), 80, 60);
        dc.DrawGeometry(B(0xFF0B0E16), null, Path3(lens, true, new[] { (-75.0, 0.0, 40.0), (75.0, 0.0, 40.0), (75.0, 11.0, 44.0), (-75.0, 11.0, 44.0) }));
        uint[] seat = { Alpha(team, 0.55), Alpha(other, 0.4), 0x66FFFFFF, 0x40F2CE6B, Alpha(team, 0.35), 0x30FFFFFF };
        double cheer = t > hit ? Math.Max(0, 1 - (t - hit) / 2.5) : 0;
        foreach (var (x, h, c) in Crowd)
        {
            var p = lens.Project(x, h + (c < 1 || c == 4 ? cheer * Math.Abs(Math.Sin(t * 9 + x)) * 0.9 : 0), 40 + h * 0.36);
            if (p.X < r.Left - 4 || p.X > r.Right + 4) continue;
            dc.DrawEllipse(B(seat[c]), null, Pt(p), 1.15, 1.35);
        }

        // the pitch
        dc.DrawGeometry(Surround, null, Quad(lens, -58, -37, 58, 38));
        dc.DrawGeometry(Grass, null, Quad(lens, -52.5, -34, 52.5, 34));
        for (int i = 0; i < 16; i += 2)
            dc.DrawGeometry(B(0x12FFFFFF), null, Quad(lens, -52.5 + i * 6.5625, -34, -52.5 + (i + 1) * 6.5625, 34));
        PitchLines(dc, lens);
        DrawLeadInGround(dc, lens, mv, t);

        var ball = GoalStage.BallAt(mv, t);
        int now = t < GoalStage.Intro ? -1 : ball.Step;
        double strike = GoalStage.StrikeAt(mv);
        // a throw-in: the ball is over the thrower's head until it is let go
        if (GoalMoves.KindOf(mv) == GoalKind.ThrowIn && t < strike && GoalStage.Prelude(mv) > 0) ball = ball with { H = 2.15 + 0.12 * Math.Sin(t * 6) };
        GoalFrame(dc, lens, mv, t - hit, front: false);

        // the move on the grass, as far as it has got; the pass that set it up in blue
        int setUp = GoalMoves.AssistStep(mv);
        for (int i = 0; i <= now; i++) MoveLine(dc, lens, mv, i, i < now ? 1 : ball.K, i == setUp);

        // the players who touched it, far ones first (a dead ball's taker is drawn by the lead-in until he strikes it)
        var discs = new List<(int Step, double X, double Z, string Name, bool Scorer)>();
        for (int i = 0; i <= now; i++)
        {
            var s = mv.Steps[i];
            if (s.Kind == MoveKind.Carry) continue;
            if (i == 0 && t < strike) continue;
            discs.Add((i, GoalStage.WorldX(s.X1), GoalStage.WorldZ(s.Y1), s.Player, s.Kind == MoveKind.Goal));
        }
        if (now >= 0 && mv.Steps[now].Kind == MoveKind.Carry && t < hit)
            discs.Add((now, GoalStage.WorldX(ball.X) - 1.1, GoalStage.WorldZ(ball.Y) + 0.4, mv.Steps[now].Player, false));
        var spots = new List<(Point P, double R, string Name, bool Scorer, int Step)>();
        foreach (var d in discs.OrderByDescending(d => d.Z))
        {
            var ground = lens.Project(d.X, 0, d.Z);
            var up = lens.Project(d.X, 1.0, d.Z);
            double rad = Math.Clamp(lens.Scale(up.Depth) * 1.25, 4.6, 12.5);
            dc.DrawEllipse(B(0x66000000), null, Pt(ground), rad * 0.95, rad * 0.36);
            double age = t - GoalStage.StartOf(mv, d.Step);
            if (age is > 0 and < 0.4) dc.DrawEllipse(null, new Pen(B(Alpha(White, 0.8 * (1 - age / 0.4))), 1.3), Pt(up), rad * (1 + age * 3.4), rad * (1 + age * 3.4));
            bool assist = d.Step == setUp;
            uint fill = d.Scorer ? 0xFFF2CE6B : assist ? AssistBlue : team;
            if (assist) dc.DrawEllipse(null, new Pen(B(Alpha(AssistBlue, 0.55)), 2), Pt(up), rad + 3.5, rad + 3.5);
            dc.DrawEllipse(B(fill), new Pen(B(d.Scorer ? 0xFFFFF3CF : 0xF2FFFFFF), d.Scorer || assist ? 1.8 : 1.2), Pt(up), rad, rad);
            if (rad >= 6.4 && d.Name.Length > 0)
            {
                var ft = Txt(MatchViewLayout.Initials(d.Name), Math.Round(rad * 0.95), 800, d.Scorer || MatchViewLayout.DarkText(fill) ? 0xFF14110A : White);
                dc.DrawText(ft, new Point(up.X - ft.Width / 2, up.Y - ft.Height / 2));
            }
            spots.Add((Pt(up), rad, d.Name, d.Scorer, d.Step));
        }

        DrawLeadInPlayers(dc, lens, r, mv, t, team, other, setUp);
        DrawKeeperDisc(dc, lens, mv, t, hit);
        DrawBall(dc, lens, mv, t, ball, hit);
        GoalFrame(dc, lens, mv, t - hit, front: true);
        NameTags(dc, r, spots, mv, setUp);

        // the ball hits the net
        double since = t - hit;
        if (since is > 0 and < 0.55)
        {
            var at = lens.Project(53.6, GoalStage.NetMetres(mv), GoalStage.WorldZ(mv.Steps[^1].Y2));
            double k = since / 0.55;
            dc.DrawEllipse(Glow(0xFFFFF0C0, 0.9 * (1 - k)), null, Pt(at), 18 + 50 * k, 18 + 50 * k);
            dc.DrawEllipse(null, new Pen(B(Alpha(0xFFF2CE6B, 1 - k)), 2.4 * (1 - k) + 0.4), Pt(at), 6 + 46 * OutCubic(k), 6 + 46 * OutCubic(k));
        }

        if (t < GoalStage.OverviewAt(mv)) { ReplayTag(dc, r, t); KindTag(dc, r, mv); }
        if (t < hit + 0.1) LiveCaption(dc, r, mv, now, ball.K, team, LeadInCaption(mv, t));
        else StatsBand(dc, r, mv, C01((t - hit - 0.1) / 0.35));
    }

    private void PitchLines(DrawingContext dc, StageLens lens)
    {
        var line = new Pen(B(0x80DCEFE2), 1.15) { LineJoin = PenLineJoin.Round };
        dc.DrawGeometry(null, line, Quad(lens, -52.5, -34, 52.5, 34));
        void Line(IEnumerable<(double, double, double)> pts) => dc.DrawGeometry(null, line, Path3(lens, false, pts));
        Line(new[] { (0.0, 0.0, -34.0), (0.0, 0.0, 34.0) });
        Line(Enumerable.Range(0, 37).Select(i => (9.15 * Math.Cos(i * Math.PI / 18), 0.0, 9.15 * Math.Sin(i * Math.PI / 18))));
        foreach (int end in new[] { 1, -1 })
        {
            double g = 52.5 * end;
            Line(new[] { (g, 0.0, 20.16), (g - 16.5 * end, 0.0, 20.16), (g - 16.5 * end, 0.0, -20.16), (g, 0.0, -20.16) });
            Line(new[] { (g, 0.0, 9.16), (g - 5.5 * end, 0.0, 9.16), (g - 5.5 * end, 0.0, -9.16), (g, 0.0, -9.16) });
            var spot = lens.Project(g - 11 * end, 0, 0);
            dc.DrawEllipse(B(0xA0DCEFE2), null, Pt(spot), 1.5, 1.2);
            Line(Enumerable.Range(-8, 17).Select(i => (g - end * (11 + 9.15 * Math.Cos(i * 53.0 / 8 * Math.PI / 180)), 0.0, 9.15 * Math.Sin(i * 53.0 / 8 * Math.PI / 180))));
        }
    }

    /// <summary>The goal in 3D: the net behind (bulging where the ball hit it), then, drawn after the ball, the posts and the bar.</summary>
    private void GoalFrame(DrawingContext dc, StageLens lens, GoalMove mv, double sinceHit, bool front)
    {
        const double gx = 52.5, depth = 2.2, half = 3.66, top = 2.44, back = 1.75;
        if (front)
        {
            var post = new Pen(B(White), 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            dc.DrawGeometry(null, post, Path3(lens, false, new[] { (gx, 0.0, -half), (gx, top, -half), (gx, top, half), (gx, 0.0, half) }));
            return;
        }
        double hz = GoalStage.WorldZ(mv.Steps[^1].Y2), hy = GoalStage.NetMetres(mv);
        double bulge = sinceHit <= 0 ? 0 : 1.5 * Math.Exp(-sinceHit * 2.6) * Math.Cos(sinceHit * 13) + 0.55 * Math.Min(1, sinceHit * 5);
        double Push(double y, double z) => bulge * Math.Exp(-((y - hy) * (y - hy) + (z - hz) * (z - hz)) / 1.4);
        var net = new Pen(B(0x59FFFFFF), 0.7);
        for (int i = 0; i <= 10; i++)
        {
            double z = -half + i * half / 5;
            dc.DrawGeometry(null, net, Path3(lens, false, Enumerable.Range(0, 7).Select(j => { double y = back * j / 6; return (gx + depth + Push(y, z), y, z); })));
            dc.DrawLine(net, Pt(lens.Project(gx, top, z)), Pt(lens.Project(gx + depth + Push(back, z), back, z)));
        }
        for (int j = 1; j <= 4; j++)
        {
            double y = back * j / 4;
            dc.DrawGeometry(null, net, Path3(lens, false, Enumerable.Range(0, 13).Select(i => { double z = -half + i * half / 6; return (gx + depth + Push(y, z), y, z); })));
        }
        foreach (double z in new[] { -half, half })
        {
            for (int j = 1; j < 4; j++) dc.DrawLine(net, Pt(lens.Project(gx, top * j / 4, z)), Pt(lens.Project(gx + depth, back * j / 4, z)));
            dc.DrawGeometry(null, new Pen(B(0x99FFFFFF), 1.1), Path3(lens, false, new[] { (gx, 0.0, z), (gx + depth, 0.0, z), (gx + depth, back, z), (gx, top, z) }));
        }
        // the far end's goal, just its frame
        dc.DrawGeometry(null, new Pen(B(0x80FFFFFF), 1.4), Path3(lens, false, new[] { (-gx, 0.0, -half), (-gx, top, -half), (-gx, top, half), (-gx, 0.0, half) }));
    }

    private void MoveLine(DrawingContext dc, StageLens lens, GoalMove mv, int i, double k, bool setUp = false)
    {
        var s = mv.Steps[i];
        if (k <= 0) return;
        var pts = Enumerable.Range(0, 17).Select(j =>
        {
            var q = GoalStage.PointOn(mv, i, k * j / 16);
            return (GoalStage.WorldX(q.X), s.Kind is MoveKind.Cross or MoveKind.Goal or MoveKind.Shot ? q.H : 0.06, GoalStage.WorldZ(q.Y));
        }).ToArray();
        var geo = Path3(lens, false, pts);
        Pen pen = s.Kind switch
        {
            MoveKind.Carry => new Pen(B(0xCCFFFFFF), 1.6) { DashStyle = new DashStyle(new double[] { 2.2, 2.4 }, 0) },
            MoveKind.Shot => new Pen(B(0xFFFF9F45), 2.4),
            MoveKind.Goal => new Pen(B(0xFFF2CE6B), 2.8),
            MoveKind.Cross => new Pen(B(0xF2FFFFFF), 2),
            _ => new Pen(B(0xE6FFFFFF), 1.9),
        };
        if (setUp) pen = new Pen(B(AssistBlue), 2.6);
        pen.StartLineCap = pen.EndLineCap = PenLineCap.Round; pen.LineJoin = PenLineJoin.Round;
        if (setUp) dc.DrawGeometry(null, new Pen(B(Alpha(AssistBlue, 0.3)), 8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geo);
        else if (s.Kind == MoveKind.Goal) dc.DrawGeometry(null, new Pen(B(0x45F2CE6B), 8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geo);
        else if (s.Kind is MoveKind.Pass or MoveKind.Cross) dc.DrawGeometry(null, new Pen(B(0x26FFFFFF), 5), geo);
        // a lofted ball's shadow runs along the grass under it
        if (s.Kind == MoveKind.Cross) dc.DrawGeometry(null, new Pen(B(0x55000000), 2), Path3(lens, false, pts.Select(p => (p.Item1, 0.0, p.Item3))));
        dc.DrawGeometry(null, pen, geo);
    }

    private void DrawBall(DrawingContext dc, StageLens lens, GoalMove mv, double t, BallState ball, double hit)
    {
        double x = GoalStage.WorldX(ball.X), z = GoalStage.WorldZ(ball.Y), h = ball.H;
        if (t > hit)
        {
            // it drops inside the net
            double fall = Math.Min(1, (t - hit) / 0.45);
            h = h + (0.15 - h) * fall * fall;
            x += 1.2 * Math.Exp(-(t - hit) * 2.6) * Math.Cos((t - hit) * 13) * 0.6;
        }
        var p = lens.Project(x, h + 0.2, z);
        double rad = Math.Clamp(lens.Scale(p.Depth) * 0.52, 3.4, 9);
        var shadow = lens.Project(x, 0, z);
        dc.DrawEllipse(B(Alpha(0xFF000000, Math.Max(0.18, 0.55 - h * 0.08))), null, Pt(shadow), rad * Math.Max(0.55, 1 - h * 0.06), rad * 0.42);
        bool final = mv.Steps[ball.Step].Kind == MoveKind.Goal;
        double strike = GoalStage.StrikeAt(mv);                     // the ball is still until a dead ball is struck: no trail or glow before
        if (t > strike && t < hit + 0.05)
            for (int j = 9; j >= 1; j--)
            {
                var past = GoalStage.BallAt(mv, t - j * (final ? 0.034 : 0.022));
                var q = lens.Project(GoalStage.WorldX(past.X), past.H + 0.2, GoalStage.WorldZ(past.Y));
                double k = 1 - j / 10.0;
                dc.DrawEllipse(B(Alpha(final ? 0xFFFFC86B : White, 0.55 * k)), null, Pt(q), rad * (0.35 + 0.6 * k), rad * (0.35 + 0.6 * k));
            }
        if (final && t < hit && t >= strike) dc.DrawEllipse(Glow(0xFFFFD27A, 0.75), null, Pt(p), rad * 3, rad * 3);
        DrawFootball(dc, Pt(p), rad, t * (t < hit ? 13 : 2));
    }

    /// <summary>A match ball: white with its dark patches turning.</summary>
    internal static void DrawFootball(DrawingContext dc, Point c, double r, double spin)
    {
        dc.DrawEllipse(B(0xFFF7F7F7), new Pen(B(0xFF14141A), Math.Max(0.7, r * 0.09)), c, r, r);
        var patch = B(0xFF17171C);
        Point At(double a, double d) => new(c.X + Math.Cos(a) * d, c.Y + Math.Sin(a) * d);
        dc.DrawGeometry(patch, null, Shape(true, Enumerable.Range(0, 5).Select(i => At(spin + i * Math.PI * 2 / 5, r * 0.38)).ToArray()));
        for (int i = 0; i < 5; i++)
        {
            double a = spin + (i + 0.5) * Math.PI * 2 / 5;
            dc.DrawGeometry(patch, null, Shape(true, At(a - 0.3, r * 0.98), At(a, r * 0.7), At(a + 0.3, r * 0.98)));
            dc.DrawLine(new Pen(B(0x9914141A), Math.Max(0.5, r * 0.06)), At(spin + i * Math.PI * 2 / 5, r * 0.38), At(spin + i * Math.PI * 2 / 5, r * 0.96));
        }
    }

    private void NameTags(DrawingContext dc, Rect r, List<(Point P, double R, string Name, bool Scorer, int Step)> spots, GoalMove mv, int setUp)
    {
        // the scorer, the one who set it up, the one before, and where it all started
        var passes = Enumerable.Range(0, mv.Steps.Count).Where(i => mv.Steps[i].Kind is MoveKind.Pass or MoveKind.Cross).ToList();
        var keep = new HashSet<int>(passes.AsEnumerable().Reverse().Take(2)) { mv.Steps.Count - 1 };
        if (passes.Count > 3) keep.Add(passes[0]);
        if (setUp >= 0) keep.Add(setUp);
        var taken = new List<Rect>();
        foreach (var s in spots.Where(s => keep.Contains(s.Step) && s.Name.Length > 0).OrderByDescending(s => s.Scorer).ThenByDescending(s => s.Step == setUp).ThenByDescending(s => s.Step))
        {
            bool assist = s.Step == setUp;
            var ft = Txt(Lineup.ShortName(s.Name), s.Scorer || assist ? 10.5 : 9.5, s.Scorer || assist ? 800 : 650, s.Scorer ? 0xFFF2CE6B : assist ? AssistBlue : White);
            var mark = assist ? Txt("A", 8, 900, 0xFF06141C) : null;      // a small blue "A" before the assister's name
            double extra = mark == null ? 0 : 13;
            double tw = ft.Width + 9 + extra, th = ft.Height;
            double lx = Math.Clamp(s.P.X - tw / 2, r.Left + 3, r.Right - tw - 3);
            var spot = new Rect(lx, s.P.Y - s.R - th - 3, tw, th);
            if (spot.Top < r.Top + 20 || taken.Any(q => q.IntersectsWith(spot))) spot = new Rect(lx, s.P.Y + s.R + 3, tw, th);
            if (spot.Bottom > r.Bottom - 28 || spot.Top < r.Top + 3 || taken.Any(q => q.IntersectsWith(spot))) continue;
            taken.Add(spot);
            dc.DrawRoundedRectangle(B(0xB3000000), assist ? new Pen(B(Alpha(AssistBlue, 0.8)), 1) : null, spot, th / 2, th / 2);
            if (mark != null)
            {
                var dot = new Point(spot.Left + 8.5, spot.Top + th / 2);
                dc.DrawEllipse(B(AssistBlue), null, dot, 5.2, 5.2);
                dc.DrawText(mark, new Point(dot.X - mark.Width / 2, dot.Y - mark.Height / 2));
            }
            dc.DrawText(ft, new Point(spot.Left + 4.5 + extra, spot.Top));
        }
    }

    private void ReplayTag(DrawingContext dc, Rect r, double t)
    {
        var box = new Rect(r.Left + 8, r.Top + 8, 62, 17);
        dc.DrawRoundedRectangle(B(0xB3000000), null, box, 8.5, 8.5);
        dc.DrawEllipse(B(Alpha(LiveRed, 0.55 + 0.45 * Math.Abs(Math.Sin(t * 3.2)))), null, new Point(box.Left + 10, box.Top + 8.5), 3.2, 3.2);
        TextAt(dc, "REPLAY", 9.5, box.Left + 17, box.Top + 2, 800, White);
    }

    /// <summary>The lower third while it happens: who has it and who it goes to.</summary>
    private void LiveCaption(DrawingContext dc, Rect r, GoalMove mv, int step, double k, uint team, string? lead = null)
    {
        if (step < 0 && lead == null) return;
        var s = mv.Steps[Math.Max(0, step)];
        string from = Lineup.ShortName(s.Player);
        string to = s.Kind is MoveKind.Pass or MoveKind.Cross ? mv.Steps.Skip(step + 1).FirstOrDefault(x => x.Kind != MoveKind.Carry && x.Player != s.Player)?.Player ?? "" : "";
        string text = lead ?? s.Kind switch
        {
            MoveKind.Goal => mv.Header ? $"{from} heads it" : GoalMoves.KindOf(mv) == GoalKind.Penalty ? $"{from} from the spot" : GoalMoves.KindOf(mv) == GoalKind.FreeKick ? $"{from} strikes it" : $"{from} shoots",
            MoveKind.Carry => $"{from} runs with it",
            MoveKind.Shot => $"{from} tries",
            MoveKind.Cross => to.Length > 0 ? $"{from} crosses to {Lineup.ShortName(to)}" : $"{from} crosses",
            _ => to.Length > 0 ? $"{from}  ›  {Lineup.ShortName(to)}" : from,
        };
        var ft = Txt(text, 11.5, 750, White);
        var box = new Rect(r.Left + 8, r.Bottom - 27, ft.Width + 24, 20);
        dc.DrawRoundedRectangle(B(0xCC08080C), null, box, 6, 6);
        dc.DrawRoundedRectangle(B(s.Kind == MoveKind.Goal ? 0xFFF2CE6B : team), null, new Rect(box.Left + 6, box.Top + 4, 3, box.Height - 8), 1.5, 1.5);
        dc.DrawText(ft, new Point(box.Left + 15, box.Top + (box.Height - ft.Height) / 2));
    }

    /// <summary>Afterwards: how it came about, how long it took and how far the ball went, and how big a chance it was.</summary>
    private void StatsBand(DrawingContext dc, Rect r, GoalMove mv, double k)
    {
        dc.PushOpacity(k);
        var band = new Rect(r.Left, r.Bottom - 30, r.Width, 30);
        dc.DrawRectangle(Frozen(new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xE6, 0, 0, 0), 90)), null, new Rect(band.Left, band.Top - 12, band.Width, band.Height + 12));
        var parts = new List<string>();
        if (GoalMoves.Caption(mv) is { Length: > 0 } c) parts.Add(c);
        if (mv.Duration >= 2 && GoalMoves.KindOf(mv) != GoalKind.Penalty) parts.Add($"{mv.Duration:0} s");
        if (mv.Passes > 1) parts.Add($"{GoalMoves.Meters(mv):0} m");
        var left = Txt(string.Join(" · ", parts), 10.5, 650, 0xF2FFFFFF, r.Width - 110, false, stat: true);
        dc.DrawText(left, new Point(band.Left + 10, band.Top + (band.Height - left.Height) / 2 + 2));
        if (GoalMoves.Chance(mv) is { } chance)
        {
            var pct = Txt($"{chance * 100:0}% chance", 10.5, 750, White, 0, true, stat: true);
            double right = band.Right - 10;
            dc.DrawText(pct, new Point(right - pct.WidthIncludingTrailingWhitespace, band.Top + 2));
            var bar = new Rect(right - 78, band.Bottom - 8, 78, 3);
            dc.DrawRoundedRectangle(B(0x40FFFFFF), null, bar, 1.5, 1.5);
            dc.DrawRoundedRectangle(B(0xFFF2CE6B), null, new Rect(bar.Left, bar.Top, Math.Max(3, bar.Width * chance * OutCubic(k)), bar.Height), 1.5, 1.5);
        }
        dc.Pop();
    }

    // ------------------------------------------------------------------ from behind the shooter
    private static readonly (double X, double Y, double R, int C)[] Bokeh = Lights();

    private static (double, double, double, int)[] Lights()
    {
        var rnd = new Random(9);
        return Enumerable.Range(0, 80).Select(_ => (rnd.NextDouble(), rnd.NextDouble(), 1.2 + rnd.NextDouble() * 2.6, rnd.Next(4))).ToArray();
    }

    private void DrawGoalMouth(DrawingContext dc, MatchView v, FootballMatch m, GoalMove mv, Rect r, double t)
    {
        bool home = v.Goal?.ForHome ?? true;
        uint team = Visible(home ? m.HomeArgb : m.AwayArgb);
        const double Flight = 0.95;
        double zoom = 1 + 0.06 * C01(t / GoalStage.CutIn);
        dc.PushTransform(new ScaleTransform(zoom, zoom, r.Left + r.Width / 2, r.Top + r.Height * 0.45));
        dc.DrawRectangle(NightSky, null, new Rect(r.Left - 20, r.Top - 20, r.Width + 40, r.Height + 40));
        uint[] colours = { team, White, 0xFFF2CE6B, team };
        foreach (var (x, y, rad, c) in Bokeh)
        {
            double tw = 0.5 + 0.5 * Math.Sin(t * 5 + x * 40);
            double jump = c is 0 or 3 && t > Flight ? Math.Abs(Math.Sin((t - Flight) * 8 + x * 30)) * 4 : 0;
            dc.DrawEllipse(B(Alpha(colours[c], 0.12 + 0.2 * tw)), null, new Point(r.Left + x * r.Width, r.Top + y * r.Height * 0.5 - jump), rad, rad);
        }
        dc.DrawEllipse(Flood, null, new Point(r.Left + r.Width * 0.12, r.Top), 70, 55);
        dc.DrawEllipse(Flood, null, new Point(r.Right - r.Width * 0.12, r.Top), 70, 55);

        double left = r.Left + r.Width * 0.15, right = r.Right - r.Width * 0.15, top = r.Top + 32, ground = r.Top + r.Height * 0.70;
        // the grass in front, with stripes running to the goal
        dc.DrawRectangle(Grass, null, new Rect(r.Left - 20, ground, r.Width + 40, r.Bottom - ground + 20));
        for (int i = -5; i < 5; i += 2)
        {
            double cx = r.Left + r.Width / 2;
            dc.DrawGeometry(B(0x14FFFFFF), null, Shape(true, new Point(cx + i * 28, ground), new Point(cx + (i + 1) * 28, ground),
                new Point(cx + (i + 1) * 72, r.Bottom + 20), new Point(cx + i * 72, r.Bottom + 20)));
        }
        dc.DrawLine(new Pen(B(0xCCFFFFFF), 1.6), new Point(r.Left - 20, ground), new Point(r.Right + 20, ground));

        // where the ball crosses the line
        double across = Math.Clamp((GoalMoves.PostLeft - mv.GoalY) / (GoalMoves.PostLeft - GoalMoves.PostRight), 0.07, 0.93);
        double up = 0.06 + 0.88 * GoalMoves.NetFractionOf(mv);
        var target = new Point(left + (right - left) * across, ground - (ground - top) * up);

        // the net, deeper at the back; the ball pushes a pocket into it
        double since = t - Flight;
        double pocket = since <= 0 ? 0 : C01(0.55 * Math.Min(1, since * 8) + 0.45 * Math.Exp(-since * 4) * Math.Cos(since * 16));
        Point Net(double x, double y)
        {
            double d2 = (x - target.X) * (x - target.X) + (y - target.Y) * (y - target.Y);
            double pull = 0.5 * pocket * Math.Exp(-d2 / (2 * 30.0 * 30.0));
            return new Point(x + (target.X - x) * pull, y + (target.Y - y) * pull);
        }
        var back = new Rect(left + 18, top + 13, right - left - 36, ground - top - 19);
        var net = new Pen(B(0x55FFFFFF), 0.7);
        for (int i = 0; i <= 22; i++)
        {
            double x = back.Left + back.Width * i / 22;
            dc.DrawGeometry(null, net, Shape(false, Enumerable.Range(0, 11).Select(j => Net(x, back.Top + back.Height * j / 10)).ToArray()));
        }
        for (int j = 0; j <= 9; j++)
        {
            double y = back.Top + back.Height * j / 9;
            dc.DrawGeometry(null, net, Shape(false, Enumerable.Range(0, 23).Select(i => Net(back.Left + back.Width * i / 22, y)).ToArray()));
        }
        var side = new Pen(B(0x45FFFFFF), 0.8);
        for (int i = 0; i <= 8; i++)
        {
            double x = left + (right - left) * i / 8;
            dc.DrawLine(side, new Point(x, top), new Point(back.Left + back.Width * i / 8, back.Top));
        }
        for (int j = 1; j <= 4; j++)
        {
            double f = j / 4.0;
            dc.DrawLine(side, new Point(left, top + (ground - top) * f), new Point(back.Left, back.Top + back.Height * f));
            dc.DrawLine(side, new Point(right, top + (ground - top) * f), new Point(back.Right, back.Top + back.Height * f));
        }
        var post = new Pen(B(White), 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.DrawGeometry(null, post, Shape(false, new Point(left, ground), new Point(left, top), new Point(right, top), new Point(right, ground)));
        DrawKeeperAndNotes(dc, mv, r, left, right, top, ground, target, t, Flight);

        // the ball from the shooter's side, curling in
        var shot = mv.Steps[^1];
        double side2 = Math.Clamp((50 - shot.Y1) / 18, -1, 1);                  // the attackers' right is the screen's right
        var from = new Point(r.Left + r.Width / 2 + side2 * r.Width * 0.3, r.Bottom + 12);
        var bend = new Point((from.X + target.X) / 2 + side2 * 38, Math.Min(from.Y, target.Y) - (GoalMoves.NetFractionOf(mv) > 0.66 ? 42 : 12));
        Point Fly(double u) { u = C01(u); u = 1 - Math.Pow(1 - u, 1.7); double a = 1 - u; return new Point(a * a * from.X + 2 * a * u * bend.X + u * u * target.X, a * a * from.Y + 2 * a * u * bend.Y + u * u * target.Y); }
        double Size(double u) => 15 - 8 * C01(u);
        double k = t / Flight;
        if (k < 1)
        {
            for (int j = 12; j >= 1; j--)
            {
                double u = k - j * 0.028;
                if (u <= 0) continue;
                double f = 1 - j / 13.0;
                dc.DrawEllipse(B(Alpha(0xFFFFD27A, 0.5 * f)), null, Fly(u), Size(u) * (0.3 + 0.55 * f), Size(u) * (0.3 + 0.55 * f));
            }
            var p = Fly(k);
            dc.DrawEllipse(Glow(0xFFFFD27A, 0.6), null, p, Size(k) * 2.6, Size(k) * 2.6);
            DrawFootball(dc, p, Size(k), t * 14);
        }
        else
        {
            double drop = Math.Min(1, since / 0.6);
            var p = new Point(target.X, target.Y + (ground - 8 - target.Y) * drop * drop * (GoalMoves.NetFractionOf(mv) < 0.2 ? 0 : 1));
            if (since < 0.6)
            {
                double e = since / 0.6;
                dc.DrawEllipse(Glow(0xFFFFF0C0, 0.95 * (1 - e)), null, target, 20 + 70 * e, 20 + 70 * e);
                dc.DrawEllipse(null, new Pen(B(Alpha(0xFFF2CE6B, 1 - e)), 3 * (1 - e) + 0.5), target, 8 + 60 * OutCubic(e), 8 + 60 * OutCubic(e));
                dc.DrawRectangle(B(Alpha(White, 0.35 * Math.Max(0, 1 - since / 0.18))), null, new Rect(r.Left - 20, r.Top - 20, r.Width + 40, r.Height + 40));
            }
            DrawFootball(dc, p, 7, since * 3);
        }
        dc.Pop();
        DrawGoalNotes(dc, mv, r, ground, t - Flight);

        // who and what a chance it was
        double ink = C01((t - Flight - 0.1) / 0.35);
        if (ink > 0)
        {
            dc.PushOpacity(ink);
            dc.DrawRectangle(Frozen(new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xD9, 0, 0, 0), 90)), null, new Rect(r.Left, r.Bottom - 42, r.Width, 42));
            string who = (v.Goal?.Scorer ?? mv.Scorer);
            TextAt(dc, who, 15, r.Left + 12 + (1 - OutCubic(ink)) * 20, r.Bottom - 31, 850, White, r.Width - 130);
            if (GoalMoves.Chance(mv) is { } chance) TextAt(dc, $"{chance * 100:0}% chance", 13.5, r.Right - 12, r.Bottom - 29, 800, 0xFFF2CE6B, 0, 1, stat: true);
            dc.Pop();
        }
        string kindLabel = GoalMoves.KindLabel(GoalMoves.KindOf(mv));
        TextAt(dc, (kindLabel.Length > 0 ? kindLabel + " · " : "") + "FROM THE SHOOTER'S SIDE", 9, r.Left + 10, r.Top + 9, 800, 0x99FFFFFF);
    }
}
