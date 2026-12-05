using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>The match centre: the score bug, who is pushing over the last ten minutes, and the latest moments of the match.</summary>
public sealed partial class MatchBoard
{
    private void DrawLive(DrawingContext dc, MatchView v, double w)
    {
        var m = v.Match!;
        ScoreBug(dc, v, m, w / 2, BugY, P(0, 0.45), 0, 1, 0);
        DrawPressure(dc, v, m, w, 64);

        double y0 = MatchViewLayout.LiveTop;
        if (v.Plays == null)
        {
            TextAt(dc, "Loading the commentary…", 11.5, w / 2, y0 + 2, 500, Faint, 0, 0, false);
            return;
        }
        var rows = MatchCentre.Latest(v.Plays, MatchViewLayout.LiveRows(v, _expanded));
        if (rows.Count == 0)
        {
            TextAt(dc, m.State == "pre" ? "Not started yet" : "Nothing in front of goal yet", 11.5, w / 2, y0 + 2, 500, Faint, 0, 0, false);
            return;
        }
        for (int i = 0; i < rows.Count; i++)
        {
            var e = rows[i];
            double k = OutCubic(P(0.35 + i * 0.06, 0.4));
            if (k <= 0) continue;
            double y = y0 + i * MatchViewLayout.LiveRowH, cy = y + 8;
            uint team = Visible(e.Home ? m.HomeArgb : m.AwayArgb);
            bool big = e.Kind is PlayKind.Goal or PlayKind.Red;
            dc.PushOpacity(k * (i == 0 ? 1 : Math.Max(0.55, 1 - i * 0.07)));
            dc.PushTransform(new TranslateTransform((1 - k) * 14, 0));
            // a goal gets its own soft band in the scorer's colour
            if (e.Kind == PlayKind.Goal) dc.DrawRoundedRectangle(Wash(team, true, 0.32), null, new Rect(12, y - 1.5, w - 24, MatchViewLayout.LiveRowH - 1), 6, 6);
            TextV(dc, MatchCentre.MinuteText(e), 10.5, 48, cy, 650, Faint, 1, 0, false);
            Marker(dc, e.Kind, new Point(62, cy), team);
            TextV(dc, e.Line, 12, 76, cy, big ? 700 : 550, big ? White : 0xE0FFFFFF, -1, w - 76 - 52, false);
            // whose moment, in their colour, on the right
            TextV(dc, e.Home ? m.HomeTag : m.AwayTag, 10, w - 18, cy, 750, Alpha(team, 0.9), 1, 0, false);
            dc.Pop(); dc.Pop();
        }
    }

    /// <summary>The pressure bar: the home colour from the left, the away colour from the right, the split where the last ten minutes
    /// put it, a small knob on the split and a short verdict under it.</summary>
    private void DrawPressure(DrawingContext dc, MatchView v, FootballMatch m, double w, double y)
    {
        double k = OutCubic(P(0.25, 0.6));
        if (k <= 0) return;
        double x0 = 52, x1 = w - 52, bh = 6, by = y + 4;
        uint hc = Visible(m.HomeArgb), ac = Visible(m.AwayArgb);
        dc.PushOpacity(Math.Min(1, k * 1.5));
        TextV(dc, m.HomeTag, 10.5, x0 - 8, by + bh / 2, 750, Dim, 1, 0, false);
        TextV(dc, m.AwayTag, 10.5, x1 + 8, by + bh / 2, 750, Dim, -1, 0, false);
        double share = 0.5 + ((v.Pressure ?? 0.5) - 0.5) * k;
        double split = x0 + (x1 - x0) * share;
        dc.DrawRoundedRectangle(B(0x1FFFFFFF), null, new Rect(x0, by, x1 - x0, bh), bh / 2, bh / 2);
        if (v.Pressure != null)
        {
            dc.DrawRoundedRectangle(Frozen(new LinearGradientBrush(Alpha(hc, 0.55).ToColor(), hc.ToColor(), 0)), null, new Rect(x0, by, Math.Max(bh, split - x0 - 1), bh), bh / 2, bh / 2);
            dc.DrawRoundedRectangle(Frozen(new LinearGradientBrush(ac.ToColor(), Alpha(ac, 0.55).ToColor(), 0)), null, new Rect(split + 1, by, Math.Max(bh, x1 - split - 1), bh), bh / 2, bh / 2);
            dc.DrawEllipse(B(White), new Pen(B(0xFF000000), 1.5), new Point(split, by + bh / 2), 5, 5);
        }
        string label = MatchCentre.PressureLabel(v.Pressure, m) + " · last 10 min";
        TextAt(dc, label, 9.5, w / 2, by + bh + 6, 650, Faint, 0, 0, false);
        dc.Pop();
    }

    /// <summary>Full time: the player of the match along the bottom of the card (it stays there when the card turns over to the stats).</summary>
    private void DrawStar(DrawingContext dc, MatchView v, FootballMatch m, double w)
    {
        var s = v.Star!;
        double k = OutCubic(P(1.2, 0.5));
        if (k <= 0) return;
        double y = ActualHeight - MatchViewLayout.StarRowH / 2 - 6, x = 22;
        uint team = Visible(s.Home ? m.HomeArgb : m.AwayArgb);
        dc.PushOpacity(k);
        dc.DrawRoundedRectangle(Wash(team, true, 0.28), null, new Rect(12, y - 10, w - 24, 20), 10, 10);
        dc.DrawGeometry(B(0xFFFFD60A), null, StarShape(x, y, 5.5 * OutBack(P(1.2, 0.45)), 5));
        var lbl = Txt("Player of the match", 9.5, 700, Faint, 0, false);
        dc.DrawText(lbl, new Point(x + 12, y - lbl.Height / 2));
        double nx = x + 12 + lbl.WidthIncludingTrailingWhitespace + 8;
        string tag = s.Home ? m.HomeTag : m.AwayTag;
        TextV(dc, $"{Lineup.ShortName(s.Name)}  ·  {s.Line}", 12, nx, y, 700, White, -1, w - nx - 52, false);
        TextV(dc, tag, 10, w - 22, y, 750, Alpha(team, 0.9), 1, 0, false);
        dc.Pop();
    }

    /// <summary>A small sign for each kind of moment, in the team's colour.</summary>
    private static void Marker(DrawingContext dc, PlayKind kind, Point c, uint team)
    {
        var pen = new Pen(B(team), 1.6);
        switch (kind)
        {
            case PlayKind.Goal:
                dc.DrawEllipse(B(White), new Pen(B(team), 2), c, 5.2, 5.2);
                dc.DrawEllipse(B(0xFF111111), null, c, 1.8, 1.8);
                break;
            case PlayKind.ShotOnTarget: dc.DrawEllipse(B(team), null, c, 4, 4); break;
            case PlayKind.ShotWide: case PlayKind.ShotBlocked: dc.DrawEllipse(null, pen, c, 3.6, 3.6); break;
            case PlayKind.Woodwork: dc.DrawRectangle(null, pen, new Rect(c.X - 3.5, c.Y - 3.5, 7, 7)); break;
            case PlayKind.Corner:
            {
                var g = new StreamGeometry();
                using (var ctx = g.Open()) { ctx.BeginFigure(new Point(c.X - 3, c.Y - 5), true, true); ctx.LineTo(new Point(c.X + 4, c.Y - 2.5), true, false); ctx.LineTo(new Point(c.X - 3, c.Y), true, false); }
                g.Freeze();
                dc.DrawGeometry(B(team), null, g);
                dc.DrawRectangle(B(0xB3FFFFFF), null, new Rect(c.X - 3.6, c.Y - 5, 1.2, 10));
                break;
            }
            case PlayKind.Yellow: dc.DrawRoundedRectangle(B(0xFFFFD60A), null, new Rect(c.X - 3, c.Y - 4.5, 6, 9), 1.2, 1.2); break;
            case PlayKind.Red: dc.DrawRoundedRectangle(B(0xFFFF3B30), null, new Rect(c.X - 3, c.Y - 4.5, 6, 9), 1.2, 1.2); break;
            case PlayKind.Sub:
            {
                var p = new Pen(B(0xFF30D158), 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawLine(p, new Point(c.X - 4, c.Y - 2), new Point(c.X + 4, c.Y - 2)); dc.DrawLine(p, new Point(c.X + 2, c.Y - 4), new Point(c.X + 4, c.Y - 2));
                var q = new Pen(B(0xFFFF6B81), 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawLine(q, new Point(c.X + 4, c.Y + 2), new Point(c.X - 4, c.Y + 2)); dc.DrawLine(q, new Point(c.X - 2, c.Y + 4), new Point(c.X - 4, c.Y + 2));
                break;
            }
            case PlayKind.Offside: dc.DrawLine(new Pen(B(0xB3FFFFFF), 1.2), new Point(c.X, c.Y - 5), new Point(c.X, c.Y + 5)); dc.DrawRectangle(B(0xFFFF9F0A), null, new Rect(c.X, c.Y - 5, 5, 3.5)); break;
            case PlayKind.PenaltyMissed:
                dc.DrawLine(new Pen(B(0xFFFF9F0A), 1.6), new Point(c.X - 3.5, c.Y - 3.5), new Point(c.X + 3.5, c.Y + 3.5));
                dc.DrawLine(new Pen(B(0xFFFF9F0A), 1.6), new Point(c.X + 3.5, c.Y - 3.5), new Point(c.X - 3.5, c.Y + 3.5));
                break;
            case PlayKind.Var: dc.DrawRectangle(null, new Pen(B(VarPurple), 1.4), new Rect(c.X - 4, c.Y - 3, 8, 6)); break;
            default: dc.DrawEllipse(B(0x66FFFFFF), null, c, 2, 2); break;
        }
    }
}

internal static class ArgbExt
{
    public static Color ToColor(this uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
}
