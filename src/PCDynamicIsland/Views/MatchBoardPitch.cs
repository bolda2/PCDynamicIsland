using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The goal drawn on a pitch, pass by pass from where the move began: runs dashed, crosses curving, the shot in gold, then a view of the
/// net with the ball where it went in. And the match's shot map: every shot of both sides where it was taken. Positions are ESPN's own;
/// the pitch is seen from the stands (the far touchline a little narrower), the scoring side attacking to the right.
/// </summary>
public sealed partial class MatchBoard
{
    private static readonly Brush Turf = Frozen(new LinearGradientBrush(Color.FromRgb(0x0A, 0x2A, 0x1B), Color.FromRgb(0x11, 0x3E, 0x28), 90));

    // a view of the pitch from x0 to x1 (0..100 along it) inside a rectangle, the far touchline (y = 100) at the top and narrower
    private readonly struct PitchView
    {
        private readonly double _x0, _x1; private readonly Rect _r;
        public PitchView(Rect r, double x0, double x1) { _r = r; _x0 = x0; _x1 = x1; }
        public Point At(double x, double y)
        {
            double u = (x - _x0) / (_x1 - _x0), v = 1 - Math.Clamp(y, -2, 102) / 100.0;
            double top = _r.Top + 12, bottom = _r.Bottom - 12;
            double k = 0.86 + 0.14 * v;
            return new Point(_r.Left + _r.Width / 2 + (u - 0.5) * (_r.Width - 16) * k, top + v * (bottom - top));
        }
    }

    private static StreamGeometry Shape(bool closed, params Point[] pts)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(pts[0], closed, closed);
            c.PolyLineTo(pts.Skip(1).ToList(), true, true);
        }
        g.Freeze();
        return g;
    }

    private void DrawPitch(DrawingContext dc, Rect r, PitchView pv, double x0, double x1, bool bothGoals)
    {
        dc.DrawRoundedRectangle(Turf, new Pen(B(0x33D8B25E), 1), r, 14, 14);
        dc.PushClip(new RectangleGeometry(r, 14, 14));
        // mown stripes every ten units
        for (double s = Math.Floor(x0 / 10) * 10; s < x1; s += 10)
            if (((int)(s / 10) & 1) == 0)
            {
                double a = Math.Max(s, x0), b = Math.Min(s + 10, Math.Min(x1, 100));
                if (b > a) dc.DrawGeometry(B(0x0FFFFFFF), null, Shape(true, pv.At(a, 100), pv.At(b, 100), pv.At(b, 0), pv.At(a, 0)));
            }
        var line = new Pen(B(0x59E3F5E9), 1);
        double left = Math.Max(0, x0);
        dc.DrawGeometry(null, line, Shape(true, pv.At(left, 100), pv.At(100, 100), pv.At(100, 0), pv.At(left, 0)));
        if (x0 < 50)
        {
            dc.DrawLine(line, pv.At(50, 100), pv.At(50, 0));
            dc.DrawGeometry(null, line, Shape(false, Enumerable.Range(0, 25).Select(i => pv.At(50 + 8.7 * Math.Cos(i * Math.PI / 12), 50 + 13.4 * Math.Sin(i * Math.PI / 12))).ToArray()));
        }
        void End(double gx, double dir)        // one goal end: area, six-yard box, spot, arc and the goal itself
        {
            dc.DrawGeometry(null, line, Shape(false, pv.At(gx, 78.9), pv.At(gx - dir * 15.7, 78.9), pv.At(gx - dir * 15.7, 21.1), pv.At(gx, 21.1)));
            dc.DrawGeometry(null, line, Shape(false, pv.At(gx, 63.2), pv.At(gx - dir * 5.2, 63.2), pv.At(gx - dir * 5.2, 36.8), pv.At(gx, 36.8)));
            dc.DrawEllipse(B(0x80E3F5E9), null, pv.At(gx - dir * 10.5, 50), 1.4, 1.4);
            // the arc outside the area (52 degrees either side of the spot)
            dc.DrawGeometry(null, line, Shape(false, Enumerable.Range(-7, 15).Select(i => pv.At(gx - dir * (10.5 + 8.7 * Math.Cos(i * Math.PI / 24)), 50 + 13.4 * Math.Sin(i * Math.PI / 24))).ToArray()));
            dc.DrawGeometry(B(0x26FFFFFF), new Pen(B(0xE6FFFFFF), 1.4), Shape(true, pv.At(gx, 55.4), pv.At(gx + dir * 2.2, 55.4), pv.At(gx + dir * 2.2, 44.6), pv.At(gx, 44.6)));
        }
        End(100, 1);
        if (bothGoals) End(0, -1);
        dc.Pop();
    }

    // ------------------------------------------------------------------ the goal, pass by pass
    private void DrawMove(DrawingContext dc, MatchView v, FootballMatch m, double w)
    {
        var mv = v.Move;
        if (mv == null || _moveAt < 0) return;
        double show = OutCubic(P(_panelAt, 0.45));
        if (show <= 0) return;
        var r = new Rect(14, 126, w - 28, MatchViewLayout.MovePanelH - 4);
        double x0 = Math.Max(0, Math.Min(55, mv.Steps.Min(s => Math.Min(s.X1, s.X2)) - 6));
        var pv = new PitchView(r, x0, 103);
        dc.PushOpacity(show);
        DrawPitch(dc, r, pv, x0, 103, false);
        dc.Pop();

        bool home = v.Goal?.ForHome ?? true;
        uint team = Visible(home ? m.HomeArgb : m.AwayArgb);
        double t = _t - _moveAt, acc = 0;
        var labels = new List<(Point P, string Name, bool Scorer)>();
        var passers = mv.Steps.Where(s => s.Kind is MoveKind.Pass or MoveKind.Cross).Reverse().Take(3).ToList();
        Point? ball = null;
        dc.PushClip(new RectangleGeometry(r, 14, 14));
        foreach (var s in mv.Steps)
        {
            double dur = GoalMoves.StepSeconds(s.Kind), k = C01((t - acc) / dur);
            acc += dur;
            if (k <= 0) break;
            Point a = pv.At(s.X1, s.Y1), b = s.Kind == MoveKind.Goal ? pv.At(101.2, s.Y2) : pv.At(s.X2, s.Y2);
            double e = s.Kind == MoveKind.Carry ? k : OutCubic(k);
            Point head;
            if (s.Kind == MoveKind.Cross)
            {
                // the ball hangs in the air: a curve lifted toward the top of the card
                var c = new Point((a.X + b.X) / 2, Math.Min(a.Y, b.Y) - 22);
                Point Q(double q) => new((1 - q) * (1 - q) * a.X + 2 * (1 - q) * q * c.X + q * q * b.X, (1 - q) * (1 - q) * a.Y + 2 * (1 - q) * q * c.Y + q * q * b.Y);
                var pts = Enumerable.Range(0, 17).Select(i => Q(e * i / 16)).ToArray();
                dc.DrawGeometry(null, new Pen(B(0xF2FFFFFF), 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Shape(false, pts));
                head = Q(e);
            }
            else
            {
                head = new Point(a.X + (b.X - a.X) * e, a.Y + (b.Y - a.Y) * e);
                var pen = s.Kind switch
                {
                    MoveKind.Carry => new Pen(B(0xB3FFFFFF), 1.4) { DashStyle = new DashStyle(new double[] { 2.4, 2.2 }, 0) },
                    MoveKind.Shot => new Pen(B(0xFFFF9F45), 2.2),
                    MoveKind.Goal => new Pen(B(0xFFF2CE6B), 3),
                    _ => new Pen(B(0xE6FFFFFF), 1.7),
                };
                pen.StartLineCap = pen.EndLineCap = PenLineCap.Round;
                if (s.Kind == MoveKind.Goal) dc.DrawLine(new Pen(B(0x40F2CE6B), 9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, a, head);
                dc.DrawLine(pen, a, head);
            }
            if (s.Kind != MoveKind.Carry)
            {
                bool scorer = s.Kind == MoveKind.Goal;
                dc.DrawEllipse(B(scorer ? 0xFFF2CE6B : team), new Pen(B(0xE6FFFFFF), 1), a, scorer ? 5.6 : 4.2, scorer ? 5.6 : 4.2);
                if (scorer || passers.Contains(s)) labels.Add((a, Lineup.ShortName(s.Player), scorer));
            }
            ball = head;
        }
        if (ball is { } at)
        {
            dc.DrawEllipse(B(0x66000000), null, new Point(at.X + 1, at.Y + 1.6), 3.6, 3.6);
            dc.DrawEllipse(B(White), new Pen(B(0xFF101010), 0.8), at, 3.4, 3.4);
        }
        // names: the scorer first, then the passers newest first; one that would sit on another goes under its dot or is left out
        var taken = new List<Rect>();
        foreach (var (p, name, scorer) in labels.OrderByDescending(l => l.Scorer).ThenByDescending(l => labels.IndexOf(l)))
        {
            if (name.Length == 0) continue;
            var ft = Txt(name, scorer ? 10.5 : 9.5, scorer ? 800 : 650, scorer ? 0xFFF2CE6B : White, 0, false);
            double tw = ft.WidthIncludingTrailingWhitespace + 8, th = ft.Height;
            double lx = Math.Clamp(p.X - tw / 2, r.Left + 3, r.Right - tw - 3);
            var spot = new Rect(lx, p.Y - th - 6, tw, th);
            if (spot.Top < r.Top + 2 || taken.Any(q => q.IntersectsWith(spot))) spot = new Rect(lx, p.Y + 7, tw, th);
            if (spot.Bottom > r.Bottom - 2 || taken.Any(q => q.IntersectsWith(spot))) continue;
            taken.Add(spot);
            dc.DrawRoundedRectangle(B(0x99000000), null, spot, th / 2, th / 2);
            dc.DrawText(ft, new Point(spot.Left + 4, spot.Top));
        }
        dc.Pop();

        double landed = t - (acc - 0.05);
        if (landed > 0 && mv.Steps.Count > 0) DrawNet(dc, mv, new Rect(r.Left + 8, r.Top + 8, 108, 46), C01(landed / 0.5));
        string caption = GoalMoves.Caption(mv);
        if (caption.Length > 0 && t > 0.3)
        {
            var ft = Txt(caption, 10.5, 650, 0xE6FFFFFF, 0, false, stat: true);
            double cw = ft.WidthIncludingTrailingWhitespace + 14;
            var box = new Rect(r.Right - cw - 8, r.Bottom - ft.Height - 8, cw, ft.Height + 2);
            dc.PushOpacity(C01((t - 0.3) / 0.4));
            dc.DrawRoundedRectangle(B(0x99000000), null, box, box.Height / 2, box.Height / 2);
            dc.DrawText(ft, new Point(box.Left + 7, box.Top + 1));
            dc.Pop();
        }
    }

    // the net seen from the pitch, the ball where it went in (across from the posts, high or low from the commentary)
    private void DrawNet(DrawingContext dc, GoalMove mv, Rect box, double k)
    {
        dc.PushOpacity(C01(k * 2));
        dc.DrawRoundedRectangle(B(0xD90A0A0C), new Pen(B(0x66D8B25E), 1), box, 9, 9);
        var mouth = new Rect(box.Left + 9, box.Top + 8, box.Width - 18, box.Height - 14);
        var net = new Pen(B(0x33FFFFFF), 0.7);
        for (int i = 1; i < 10; i++) { double x = mouth.Left + mouth.Width * i / 10; dc.DrawLine(net, new Point(x, mouth.Top), new Point(x, mouth.Bottom)); }
        for (int i = 1; i < 4; i++) { double y = mouth.Top + mouth.Height * i / 4; dc.DrawLine(net, new Point(mouth.Left, y), new Point(mouth.Right, y)); }
        var post = new Pen(B(White), 2) { StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square };
        dc.DrawLine(post, mouth.BottomLeft, mouth.TopLeft); dc.DrawLine(post, mouth.TopLeft, mouth.TopRight); dc.DrawLine(post, mouth.TopRight, mouth.BottomRight);
        double across = Math.Clamp((GoalMoves.PostLeft - mv.GoalY) / (GoalMoves.PostLeft - GoalMoves.PostRight), 0.08, 0.92);
        double up = mv.Height switch { NetHeight.High => 0.8, NetHeight.Low => 0.16, _ => 0.45 };
        var c = new Point(mouth.Left + mouth.Width * across, mouth.Bottom - mouth.Height * up);
        double s = OutBack(k);
        if (k < 1) dc.DrawEllipse(null, new Pen(B(Alpha(0xFFF2CE6B, 1 - k)), 1.4), c, 4 + 12 * k, 4 + 12 * k);
        dc.DrawEllipse(B(0x55F2CE6B), null, c, 7.5 * s, 7.5 * s);
        dc.DrawEllipse(B(0xFFF2CE6B), new Pen(B(0xFF101010), 0.8), c, 3.8 * s, 3.8 * s);
        dc.Pop();
    }

    // ------------------------------------------------------------------ the match's shot map
    private void DrawShotMap(DrawingContext dc, MatchView v, double w)
    {
        var m = v.Match!;
        var shots = v.Shots ?? Array.Empty<ShotDot>();
        double head = OutCubic(P(0, 0.35));
        dc.PushOpacity(head);
        LeagueChip(dc, v.League, new Point(28, 28), 12);
        TextAt(dc, "Shot map", 14.5, 48, 11, 700, White, 200);
        TextAt(dc, v.League.Name, 11.5, 48, 30, 500, Faint, 200, display: false);
        TextAt(dc, $"{m.HomeTag} {m.HomeScore}-{m.AwayScore} {m.AwayTag}", 16, w - 18, 17, 800, White, 0, 1);
        dc.Pop();

        var r = new Rect(14, 52, w - 28, MatchViewLayout.ShotMapPitchH);
        var pv = new PitchView(r, -3, 103);
        dc.PushOpacity(OutCubic(P(0.1, 0.4)));
        DrawPitch(dc, r, pv, -3, 103, true);
        dc.Pop();

        uint home = Visible(m.HomeArgb), away = Visible(m.AwayArgb);
        int i = 0;
        foreach (var s in shots.OrderBy(s => s.Minute))
        {
            double k = OutBack(P(0.45 + i++ * 0.05, 0.35));
            if (P(0.45 + (i - 1) * 0.05, 0.35) <= 0) continue;
            // each side's shots are on its own side of the card, in the order of the score: the home side's on the left (its positions
            // turned round), the away side's on the right
            var p = pv.At(s.Home ? 100 - s.X : s.X, s.Home ? 100 - s.Y : s.Y);
            DrawShot(dc, p, s.Outcome, s.Home ? home : away, k);
        }

        double y = r.Bottom + 15;
        dc.PushOpacity(OutCubic(P(0.6, 0.4)));
        int Count(bool h) => shots.Count(s => s.Home == h);
        int OnTarget(bool h) => shots.Count(s => s.Home == h && s.Outcome is ShotOutcome.Goal or ShotOutcome.Saved);
        dc.DrawEllipse(B(home), null, new Point(20, y), 4, 4);
        TextV(dc, $"{Count(true)} shots · {OnTarget(true)} on target", 11, 29, y, 650, 0xE6FFFFFF, -1, 0, false, stat: true);
        dc.DrawEllipse(B(away), null, new Point(w - 20, y), 4, 4);
        TextV(dc, $"{Count(false)} shots · {OnTarget(false)} on target", 11, w - 29, y, 650, 0xE6FFFFFF, 1, 0, false, stat: true);
        // what the marks mean
        var keys = new (ShotOutcome Outcome, string Name)[] { (ShotOutcome.Goal, "goal"), (ShotOutcome.Saved, "saved"), (ShotOutcome.Missed, "off target"), (ShotOutcome.Blocked, "blocked") };
        var names = keys.Select(q => Txt(q.Name, 9.5, 600, Faint, 0, false)).ToList();
        double kx = (w - names.Sum(t => t.WidthIncludingTrailingWhitespace + 13) - 14 * (keys.Length - 1)) / 2;
        for (int j = 0; j < keys.Length; j++)
        {
            DrawShot(dc, new Point(kx + 4, y + 19), keys[j].Outcome, 0xFFB8B8C0, 0.85);
            dc.DrawText(names[j], new Point(kx + 13, y + 19 - names[j].Height / 2));
            kx += names[j].WidthIncludingTrailingWhitespace + 13 + 14;
        }
        dc.Pop();
    }

    // one shot's mark: a goal ringed in gold, a save filled, a miss hollow, a block square, the woodwork ringed in orange
    private void DrawShot(DrawingContext dc, Point p, ShotOutcome outcome, uint c, double k)
    {
        switch (outcome)
        {
            case ShotOutcome.Goal:
                dc.DrawEllipse(B(0x55F2CE6B), null, p, 9 * k, 9 * k);
                dc.DrawEllipse(B(c), new Pen(B(0xFFF2CE6B), 2.2), p, 5 * k, 5 * k);
                break;
            case ShotOutcome.Saved:
                dc.DrawEllipse(B(c), new Pen(B(0xE6FFFFFF), 1), p, 4.2 * k, 4.2 * k);
                break;
            case ShotOutcome.Woodwork:
                dc.DrawEllipse(B(c), new Pen(B(0xFFFF9F45), 1.8), p, 4.2 * k, 4.2 * k);
                break;
            case ShotOutcome.Blocked:
                dc.DrawRectangle(B(Alpha(c, 0.55)), new Pen(B(c), 1), new Rect(p.X - 3 * k, p.Y - 3 * k, 6 * k, 6 * k));
                break;
            default:
                dc.DrawEllipse(B(0x33000000), new Pen(B(c), 1.4), p, 3.8 * k, 3.8 * k);
                break;
        }
    }
}
