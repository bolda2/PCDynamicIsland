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
    /// <summary>When the score bug's GOAL takeover comes in and goes out (seconds on the goal card's timeline).</summary>
    private const double TakeIn = 0.5, TakeOut = 3.3;

    private void GoalTakeover(DrawingContext dc, MatchView v, FootballMatch m, bool home, double cx, double y)
    {
        if (_t < TakeIn || _t > TakeOut + 0.45) return;
        const double W = BugW, H = BugH, rad = H / 2;
        double x = cx - W / 2;
        double kin = OutCubic(P(TakeIn, 0.38)), kout = InCubic(P(TakeOut, 0.4));
        if (kin <= 0 || kout >= 1) return;

        uint team = Visible(home ? m.HomeArgb : m.AwayArgb);
        bool darkText = MatchViewLayout.DarkText(team);
        uint ink = darkText ? 0xFF0E0E12 : White;
        // the accent of the word: a bright lime on dark colours (the broadcast look), the deep shade on light ones
        uint word = darkText ? Shade(team, 0.35) : 0xFFE4F25A;

        // the panel sweeps in from the scoring side and leaves toward the other side
        double dir = home ? 1 : -1;
        double lead = W * kin, trail = W * kout;
        double left = home ? x + trail : x + W - lead, right = home ? x + lead : x + W - trail;
        if (right - left <= 0.5) return;
        var bug = new Rect(x, y, W, H);
        dc.PushClip(new RectangleGeometry(bug, rad, rad));
        dc.PushClip(new RectangleGeometry(new Rect(left, y, right - left, H)));
        dc.DrawRectangle(Frozen(new LinearGradientBrush(new GradientStopCollection
        {
            new(Shade(team, 0.55).ToColor(), 0), new(Shade(team, 0.95).ToColor(), 0.5), new(Shade(team, 0.55).ToColor(), 1)
        }, 0)), null, bug);
        dc.DrawRectangle(BugSheen, null, new Rect(x, y, W, H * 0.5));
        // a bright edge on the moving front
        if (kin < 1 || kout > 0)
        {
            double edgeX = kin < 1 ? (home ? right : left) : (home ? left : right);
            dc.DrawRectangle(B(0x8CFFFFFF), null, new Rect(edgeX - 1, y, 2, H));
        }

        // G ⚽ A L  ·  crest  TAG   (centred; the letters arrive one after another, the ball rolls in)
        double size = 22, gap = 14;
        var g = Txt("G", size, 900, word); var al = Txt("AL", size, 900, word); var tag = Txt(home ? m.HomeTag : m.AwayTag, 18, 800, ink);
        double ballR = size * 0.36, crestR = 13;
        double wordW = g.WidthIncludingTrailingWhitespace + ballR * 2 + 3 + al.WidthIncludingTrailingWhitespace;
        double total = wordW + gap + crestR * 2 + 7 + tag.WidthIncludingTrailingWhitespace;
        double lx = cx - total / 2, cy = y + H / 2;
        double l1 = OutBack(P(TakeIn + 0.18, 0.35)), l2 = OutCubic(P(TakeIn + 0.26, 0.5)), l3 = OutBack(P(TakeIn + 0.42, 0.35)), l4 = OutCubic(P(TakeIn + 0.62, 0.4));

        dc.PushOpacity(C01(l1 * 1.5));
        dc.DrawText(g, new Point(lx - (1 - l1) * 20 * dir, cy - g.Height / 2));
        dc.Pop();
        double bx = lx + g.WidthIncludingTrailingWhitespace + 1.5 + ballR;
        // the ball rolls in from the scoring side and spins to a stop
        double rollFrom = 60 * dir;
        double ballX = bx - rollFrom * (1 - l2);
        Ball(dc, new Point(ballX, cy + 1), ballR, (1 - l2) * -540 * dir + (_t - TakeIn) * 25 * dir, C01(l2 * 2));
        dc.PushOpacity(C01(l3 * 1.5));
        dc.DrawText(al, new Point(bx + ballR + 1.5 + (1 - l3) * 16 * dir, cy - al.Height / 2));
        dc.Pop();

        // the team: crest and tag
        double tx = lx + wordW + gap;
        dc.PushOpacity(l4);
        dc.DrawRectangle(B(Alpha(ink, 0.35)), null, new Rect(tx - gap / 2 - 0.5, cy - 11, 1, 22));
        var crest = home ? _homeLogo : _awayLogo;
        var cp = new Point(tx + crestR + (1 - l4) * 10, cy);
        double cs = 0.6 + 0.4 * l4;
        dc.PushTransform(new ScaleTransform(cs, cs, cp.X, cp.Y));
        // on its team's own colour a crest can vanish (red on red): it sits on a small white disc here
        if (crest != null)
        {
            dc.DrawEllipse(B(0x59000000), null, new Point(cp.X, cp.Y + 1), crestR + 0.8, crestR + 0.8);
            dc.DrawEllipse(BadgeDisc, null, cp, crestR, crestR);
            Img(dc, crest, new Rect(cp.X - crestR * 0.74, cp.Y - crestR * 0.74, crestR * 1.48, crestR * 1.48));
        }
        else NoCrest(dc, cp, crestR, team, home ? m.HomeTag : m.AwayTag);
        dc.Pop();
        dc.DrawText(tag, new Point(tx + crestR * 2 + 7 + (1 - l4) * 14, cy - tag.Height / 2));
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
