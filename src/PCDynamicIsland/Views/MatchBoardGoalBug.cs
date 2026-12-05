using System;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The broadcast goal moment inside the score bug: the bug turns into the scoring team's colour and reads "G⚽AL", then that team's
/// crest and tag, for a few seconds; then it wipes away and the score underneath rolls over to the new number.
/// </summary>
public sealed partial class MatchBoard
{
    /// <summary>When the GOAL panel comes in on the scoring side and goes out again (seconds on the goal card's timeline). The score in
    /// the middle stays in view all along: it changes at once (see ScoreBug's slam).</summary>
    private const double TakeIn = 0.95, TakeOut = 3.6;

    private void GoalTakeover(DrawingContext dc, MatchView v, FootballMatch m, bool home, double cx, double y)
    {
        if (_t < TakeIn || _t > TakeOut + 0.45) return;
        const double W = BugW, H = BugH, rad = H / 2;
        double x = cx - W / 2;
        double kin = OutCubic(P(TakeIn, 0.38)), kout = InCubic(P(TakeOut, 0.4));
        if (kin <= 0 || kout >= 1) return;

        uint team = Visible(home ? m.HomeArgb : m.AwayArgb);
        bool darkText = MatchViewLayout.DarkText(team);
        // the word: a bright lime on dark colours (the broadcast look), the deep shade of the colour on light ones
        uint word = darkText ? Shade(team, 0.35) : 0xFFE4F25A;

        // the scoring side of the bug (crest and tag) turns into the GOAL panel: it slides in from the outer edge and back out
        double inner = 42, sideW = W / 2 - inner;
        double sx0 = home ? x : cx + inner;
        double shown = sideW * (kin - kout);
        double left = home ? sx0 : sx0 + sideW - shown, right = home ? sx0 + shown : sx0 + sideW;
        if (right - left <= 0.5) return;
        var bug = new Rect(x, y, W, H);
        dc.PushClip(new RectangleGeometry(bug, rad, rad));
        dc.PushClip(new RectangleGeometry(new Rect(left, y, right - left, H)));
        dc.DrawRectangle(Frozen(new LinearGradientBrush(Shade(team, home ? 0.6 : 1.0).ToColor(), Shade(team, home ? 1.0 : 0.6).ToColor(), 0)), null, new Rect(sx0, y, sideW, H));
        dc.DrawRectangle(BugSheen, null, new Rect(sx0, y, sideW, H * 0.5));
        dc.DrawRectangle(B(0x8CFFFFFF), null, new Rect(home ? right - 1.5 : left - 0.5, y, 2, H));     // the bright front edge

        // [crest] G⚽AL on the home side, G⚽AL [crest] on the away side: the crest stays where the team's crest always is
        double size = 20, crestR = 11.5, gap = 9;
        var g = Txt("G", size, 900, word); var al = Txt("AL", size, 900, word);
        double ballR = size * 0.36;
        double wordW = g.WidthIncludingTrailingWhitespace + ballR * 2 + 3 + al.WidthIncludingTrailingWhitespace;
        double total = crestR * 2 + gap + wordW;
        double lx = sx0 + (sideW - total) / 2, cy = y + H / 2, dir = home ? 1 : -1;
        double wx = home ? lx + crestR * 2 + gap : lx;
        var cp = new Point(home ? lx + crestR : lx + wordW + gap + crestR, cy);
        double l1 = OutBack(P(TakeIn + 0.12, 0.35)), l2 = OutCubic(P(TakeIn + 0.2, 0.5)), l3 = OutBack(P(TakeIn + 0.34, 0.35)), l4 = OutBack(P(TakeIn + 0.05, 0.45));

        var crest = home ? _homeLogo : _awayLogo;
        double cs = 0.4 + 0.6 * l4;
        dc.PushOpacity(C01(l4 * 2));
        dc.PushTransform(new ScaleTransform(cs, cs, cp.X, cp.Y));
        // on its team's own colour a crest can vanish (red on red): it sits on a small white disc here
        if (crest != null)
        {
            dc.DrawEllipse(B(0x59000000), null, new Point(cp.X, cp.Y + 1), crestR + 0.8, crestR + 0.8);
            dc.DrawEllipse(BadgeDisc, null, cp, crestR, crestR);
            Img(dc, crest, new Rect(cp.X - crestR * 0.74, cp.Y - crestR * 0.74, crestR * 1.48, crestR * 1.48));
        }
        else NoCrest(dc, cp, crestR, team, home ? m.HomeTag : m.AwayTag);
        dc.Pop(); dc.Pop();

        dc.PushOpacity(C01(l1 * 1.5));
        dc.DrawText(g, new Point(wx - (1 - l1) * 16 * dir, cy - g.Height / 2));
        dc.Pop();
        double bx = wx + g.WidthIncludingTrailingWhitespace + 1.5 + ballR;
        // the ball rolls in and spins to a stop
        Ball(dc, new Point(bx - 46 * dir * (1 - l2), cy + 1), ballR, (1 - l2) * -540 * dir + (_t - TakeIn) * 25 * dir, C01(l2 * 2));
        dc.PushOpacity(C01(l3 * 1.5));
        dc.DrawText(al, new Point(bx + ballR + 1.5 + (1 - l3) * 14 * dir, cy - al.Height / 2));
        dc.Pop();

        dc.Pop(); dc.Pop();
    }

    private static double InCubic(double x) { x = C01(x); return x * x * x; }

    /// <summary>A football: white with a dark centre patch and five seams, turned by <paramref name="angle"/> degrees.</summary>
    private static void Ball(DrawingContext dc, Point c, double r, double angle, double opacity)
    {
        if (opacity <= 0) return;
        dc.PushOpacity(opacity);
        dc.DrawEllipse(Frozen(new RadialGradientBrush(Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xC9, 0xCD, 0xD6)) { GradientOrigin = new Point(0.35, 0.3) }),
            new Pen(B(0xFF101014), 1), c, r, r);
        dc.PushClip(new EllipseGeometry(c, r - 0.5, r - 0.5));
        dc.PushTransform(new RotateTransform(angle, c.X, c.Y));
        var dark = B(0xFF15161B);
        dc.DrawGeometry(dark, null, Pentagon(c, r * 0.36, -90));
        var seam = new Pen(dark, Math.Max(0.8, r * 0.09));
        for (int i = 0; i < 5; i++)
        {
            double a = (-90 + i * 72) * Math.PI / 180;
            var p0 = new Point(c.X + Math.Cos(a) * r * 0.36, c.Y + Math.Sin(a) * r * 0.36);
            var p1 = new Point(c.X + Math.Cos(a) * r * 0.85, c.Y + Math.Sin(a) * r * 0.85);
            dc.DrawLine(seam, p0, p1);
            dc.DrawGeometry(dark, null, Pentagon(new Point(c.X + Math.Cos(a) * r * 1.02, c.Y + Math.Sin(a) * r * 1.02), r * 0.3, -90 + i * 72 + 180));
        }
        dc.Pop(); dc.Pop();
        dc.Pop();
    }

    private static Geometry Pentagon(Point c, double r, double startDeg)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            for (int i = 0; i < 5; i++)
            {
                double a = (startDeg + i * 72) * Math.PI / 180;
                var p = new Point(c.X + Math.Cos(a) * r, c.Y + Math.Sin(a) * r);
                if (i == 0) ctx.BeginFigure(p, true, true); else ctx.LineTo(p, true, false);
            }
        }
        g.Freeze();
        return g;
    }
}
