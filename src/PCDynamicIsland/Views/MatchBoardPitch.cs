using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The match's shot map: every shot of both sides where it was taken (ESPN's own positions), on a flat pitch seen from the stands (the
/// far touchline a little narrower). The goal replay is in MatchBoardStage.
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
