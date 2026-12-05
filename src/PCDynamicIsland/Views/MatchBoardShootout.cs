using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>The penalty shootout kick by kick, and how a goal came about (the moments before it, under the goal card).</summary>
public sealed partial class MatchBoard
{
    private int _kicksSeen;
    private double _kickAt = -1, _buildAt = -1;
    private bool _hadBuildUp;

    /// <summary>Called from Set: a new kick or the build-up arriving gets its own little entrance.</summary>
    private void NoteArrivals(MatchView? v, bool fresh)
    {
        if (fresh) { _kicksSeen = 0; _kickAt = -1; _buildAt = -1; _hadBuildUp = false; }
        int kicks = v?.Kicks?.Count ?? 0;
        if (kicks > _kicksSeen && !fresh) _kickAt = _t;
        _kicksSeen = kicks;
        bool build = v?.Kind == MatchViewKind.Goal && v.Plays is { Count: > 0 };
        if (build && !_hadBuildUp) _buildAt = fresh ? 1.0 : _t;
        _hadBuildUp = build;
    }

    private bool ArrivalMoving => (_kickAt >= 0 && _t - _kickAt < 0.9) || (_buildAt >= 0 && _t - _buildAt < 1.3);

    private void DrawShootout(DrawingContext dc, MatchView v, double w)
    {
        var m = v.Match!;
        ScoreBug(dc, v, m, w / 2, BugY, P(0, 0.45), 0, 1, 0);
        var kicks = v.Kicks ?? Array.Empty<Kick>();
        int slots = MatchViewLayout.KickSlots(kicks);
        double show = OutCubic(P(0.3, 0.5));
        if (show <= 0) return;
        dc.PushOpacity(show);
        TextAt(dc, m.Finished ? "PENALTIES · FINAL" : "PENALTIES", 9.5, w / 2, 57, 750, Faint, 0, 0, false);
        var last = kicks.Count > 0 ? kicks[^1] : null;
        foreach (bool home in new[] { true, false })
        {
            double y = home ? 84 : 110;
            uint team = Visible(home ? m.HomeArgb : m.AwayArgb);
            var crest = home ? _homeLogo : _awayLogo;
            var cp = new Point(26, y);
            if (crest != null) Badge(dc, crest, cp, 9.5, team); else NoCrest(dc, cp, 9.5, team, home ? m.HomeTag : m.AwayTag);
            TextV(dc, home ? m.HomeTag : m.AwayTag, 12.5, 42, y, 800, White, -1);
            var list = kicks.Where(k => k.Home == home).ToList();
            int skip = Math.Max(0, list.Count - 8);
            list = list.Skip(skip).ToList();
            double x0 = 104, step = 25;
            for (int i = 0; i < slots; i++)
            {
                var c = new Point(x0 + i * step, y);
                if (i >= list.Count) { dc.DrawEllipse(null, new Pen(B(0x40FFFFFF), 1.4), c, 7.5, 7.5); continue; }
                var kick = list[i];
                // the newest kick pops in
                double s = ReferenceEquals(kick, last) && _kickAt >= 0 ? OutBack(P(_kickAt, 0.45)) : 1;
                if (s <= 0) continue;
                dc.PushTransform(new ScaleTransform(s, s, c.X, c.Y));
                dc.DrawEllipse(B(kick.Scored ? 0xFF30D158 : 0xFFFF453A), null, c, 8, 8);
                var pen = new Pen(B(White), 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                if (kick.Scored)
                {
                    var g = new StreamGeometry();
                    using (var ctx = g.Open()) { ctx.BeginFigure(new Point(c.X - 3.6, c.Y + 0.2), false, false); ctx.LineTo(new Point(c.X - 1, c.Y + 2.8), true, true); ctx.LineTo(new Point(c.X + 3.8, c.Y - 2.8), true, true); }
                    g.Freeze();
                    dc.DrawGeometry(null, pen, g);
                }
                else
                {
                    dc.DrawLine(pen, new Point(c.X - 3, c.Y - 3), new Point(c.X + 3, c.Y + 3));
                    dc.DrawLine(pen, new Point(c.X + 3, c.Y - 3), new Point(c.X - 3, c.Y + 3));
                }
                dc.Pop();
            }
            // the shootout score of the side, big on the right
            int pens = home ? m.HomePens : m.AwayPens;
            if (pens < 0) pens = list.Count(k => k.Scored);
            bool ahead = home ? m.HomePens > m.AwayPens : m.AwayPens > m.HomePens;
            TextV(dc, pens.ToString(System.Globalization.CultureInfo.InvariantCulture), 20, w - 22, y, 800, ahead ? White : Dim, 1);
        }
        dc.Pop();
    }

    /// <summary>Under the goal card: the goal's line (with the assist) and the moments just before it.</summary>
    private void DrawBuildUp(DrawingContext dc, MatchView v, FootballMatch m, double w)
    {
        var rows = v.Plays;
        if (rows is not { Count: > 0 }) return;
        double start = _buildAt >= 0 ? _buildAt : 0;
        double top = 128;
        double kd = OutCubic(P(start, 0.3));
        dc.DrawRectangle(B(Alpha(0x1FFFFFFF, kd)), null, new Rect(16, top - 2, (w - 32) * kd, 1));
        for (int i = 0; i < rows.Count; i++)
        {
            var e = rows[i];
            double k = OutCubic(P(start + 0.1 + i * 0.14, 0.4));
            if (k <= 0) continue;
            double cy = top + 12 + i * 18;
            uint team = Visible(e.Home ? m.HomeArgb : m.AwayArgb);
            bool goal = e.Kind == PlayKind.Goal;
            dc.PushOpacity(k);
            dc.PushTransform(new TranslateTransform((1 - k) * 12, 0));
            TextV(dc, MatchCentre.MinuteText(e), 10.5, 46, cy, 650, Faint, 1, 0, false);
            Marker(dc, e.Kind, new Point(60, cy), team);
            TextV(dc, e.Line, 12, 74, cy, goal ? 700 : 550, goal ? White : 0xE0FFFFFF, -1, w - 74 - 52, false);
            TextV(dc, e.Home ? m.HomeTag : m.AwayTag, 10, w - 18, cy, 750, Alpha(team, 0.9), 1, 0, false);
            dc.Pop(); dc.Pop();
        }
    }
}
