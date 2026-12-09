using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The goalkeeper of the goal replay, and the two notes that say what the replay shows: which way he went and where in the net the ball
/// came to rest. The keeper is a small figure built from limbs (a pose of joints in his own frame, turned and moved by the dive), seen from
/// behind the shooter. ESPN's free feed doesn't record his movement, so his dive is an estimate from where the ball went (see
/// <see cref="GoalMoves.Keeper"/>); the net position is the feed's own.
/// </summary>
public sealed partial class MatchBoard
{
    private const uint KeeperShirt = 0xFFD5F04B, KeeperShirtDark = 0xFF9DB82A, KeeperShorts = 0xFF1B2030, KeeperSkin = 0xFFE9B994, KeeperGlove = 0xFFFFFFFF, KeeperTrim = 0xFFFF7A45;

    /// <summary>The joints of the keeper in his own frame: the pelvis is (0,0), y runs down, one unit is his whole height.</summary>
    private readonly record struct KeeperPose(Vector HipL, Vector HipR, Vector KneeL, Vector KneeR, Vector FootL, Vector FootR,
        Vector ShoulderL, Vector ShoulderR, Vector ElbowL, Vector ElbowR, Vector HandL, Vector HandR, Vector Head)
    {
        /// <summary>On his toes, hands up beside the shoulders.</summary>
        public static readonly KeeperPose Ready = new(new(-0.05, 0), new(0.05, 0), new(-0.085, 0.22), new(0.085, 0.22), new(-0.13, 0.46), new(0.13, 0.46),
            new(-0.115, -0.30), new(0.115, -0.30), new(-0.20, -0.20), new(0.20, -0.20), new(-0.19, -0.36), new(0.19, -0.36), new(0, -0.375));
        /// <summary>Stretched out along his own up axis: arms over the head, legs trailing.</summary>
        public static readonly KeeperPose Dive = new(new(-0.045, 0), new(0.045, 0), new(-0.06, 0.24), new(0.07, 0.22), new(-0.07, 0.47), new(0.12, 0.42),
            new(-0.10, -0.30), new(0.10, -0.30), new(-0.06, -0.47), new(0.06, -0.47), new(-0.045, -0.63), new(0.045, -0.63), new(0, -0.375));

        public static KeeperPose Mix(KeeperPose a, KeeperPose b, double k)
        {
            static Vector L(Vector p, Vector q, double k) => p + (q - p) * k;
            return new(L(a.HipL, b.HipL, k), L(a.HipR, b.HipR, k), L(a.KneeL, b.KneeL, k), L(a.KneeR, b.KneeR, k), L(a.FootL, b.FootL, k), L(a.FootR, b.FootR, k),
                L(a.ShoulderL, b.ShoulderL, k), L(a.ShoulderR, b.ShoulderR, k), L(a.ElbowL, b.ElbowL, k), L(a.ElbowR, b.ElbowR, k),
                L(a.HandL, b.HandL, k), L(a.HandR, b.HandR, k), L(a.Head, b.Head, k));
        }
    }

    /// <summary>Where the keeper is at a moment and how he is built then: the goal's frame (screen points), how long since the shot left, the
    /// dive he makes, and where the ball ends up. <paramref name="flight"/> is the moment it crosses the line.</summary>
    private readonly record struct KeeperFrame(Point Pelvis, double Lean, KeeperPose Pose, double Height);

    private static KeeperFrame KeeperAt(double t, double flight, KeeperDive d, double left, double right, double top, double ground, Point ball)
    {
        double w = right - left, h = (ground - top) * 0.78;                       // a keeper of 1.9 m in a goal of 2.44 m
        var stand = new Point((left + right) / 2, ground - h * 0.46 * 0.93);
        const double React = 0.32, Dur = 0.52, Fall = 0.42;
        double u = C01((t - React) / Dur), e = 1 - (1 - u) * (1 - u), lie = C01((t - flight) / Fall);
        double sway = t < React ? Math.Sin(t * 6.5) * 0.012 * w : 0, crouch = t < React ? Math.Sin(t * 9) * 0.02 * h : 0;

        if (d.Side == 0)
        {
            // he stays up: the hands go for the ball (up, or down to the grass) and fall back when it is in
            double reach = C01((t - 0.34) / 0.46), slump = C01((t - flight - 0.1) / 0.5);
            double lean = Math.Sign(ball.X - stand.X) * 0.12 * reach * (1 - slump);
            var pelvis = new Point(stand.X + sway + (ball.X - stand.X) * 0.12 * reach, stand.Y + crouch + h * 0.03 * slump);
            var pose = KeeperPose.Mix(KeeperPose.Ready, StraightArms(ball, pelvis, lean, h), reach * (1 - slump));
            return new KeeperFrame(pelvis, lean, pose, h);
        }

        double side = d.Side, dist = Math.Abs(ball.X - stand.X);
        const double Flat = 86 * Math.PI / 180;                                         // where he ends up: lying flat
        double angle = (72 + 12 * C01(dist / (0.4 * w))) * Math.PI / 180;               // the dive itself, a little less than flat
        double reachFlat = 0.63 * h * Math.Sin(Flat), reachY = 0.63 * h * Math.Cos(angle), gap = 0.09 * w;
        double handsX = stand.X + side * Math.Max(dist - gap, 0.02 * w);               // his hands end short of the ball: he was beaten
        double px1 = handsX - side * reachFlat;
        px1 = side > 0 ? Math.Max(px1, stand.X - 0.05 * w) : Math.Min(px1, stand.X + 0.05 * w);
        double py1 = Math.Min(ball.Y + 0.06 * h + reachY, ground - 0.07 * h);
        double px = stand.X + sway + (px1 - stand.X) * e;
        double lying = ground - 0.075 * h;
        double py = stand.Y + crouch + (py1 - stand.Y) * e - 0.09 * h * Math.Sin(Math.PI * u) * (1 - lie);
        py += (lying - py1) * lie * lie;
        double lean2 = side * (angle * e + (Flat - angle) * lie);
        return new KeeperFrame(new Point(px, py), lean2, KeeperPose.Mix(KeeperPose.Ready, KeeperPose.Dive, C01(u * 1.3)), h);
    }

    /// <summary>Both arms straight out toward the ball (in his own frame, undoing the lean).</summary>
    private static KeeperPose StraightArms(Point ball, Point pelvis, double lean, double h)
    {
        var r = KeeperPose.Ready;
        // the ball in his frame
        double dx = (ball.X - pelvis.X) / h, dy = (ball.Y - pelvis.Y) / h, c = Math.Cos(-lean), s = Math.Sin(-lean);
        var to = new Vector(dx * c - dy * s, dx * s + dy * c);
        var shL = r.ShoulderL; var shR = r.ShoulderR;
        Vector Aim(Vector from) { var v = to - from; v.Normalize(); return v; }
        Vector HandAt(Vector sh) => sh + Aim(sh) * 0.33;
        Vector ElbowAt(Vector sh) => sh + Aim(sh) * 0.17 + new Vector(sh.X < 0 ? -0.04 : 0.04, 0);
        return r with { ElbowL = ElbowAt(shL), ElbowR = ElbowAt(shR), HandL = HandAt(shL) , HandR = HandAt(shR) };
    }

    private void DrawKeeper(DrawingContext dc, KeeperFrame f, double alpha = 1)
    {
        if (alpha < 1) dc.PushOpacity(alpha);
        double h = f.Height, c = Math.Cos(f.Lean), s = Math.Sin(f.Lean);
        Point W(Vector v) { double x = v.X * h, y = v.Y * h; return new Point(f.Pelvis.X + x * c - y * s, f.Pelvis.Y + x * s + y * c); }
        Pen Limb(uint col, double thick) => new(B(col), Math.Max(1.2, thick * h)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var p = f.Pose;
        // legs: thigh in shorts, the rest in socks, a boot at the end
        foreach (var (hip, knee, foot) in new[] { (p.HipL, p.KneeL, p.FootL), (p.HipR, p.KneeR, p.FootR) })
        {
            dc.DrawLine(Limb(KeeperShorts, 0.092), W(hip), W(knee));
            dc.DrawLine(Limb(0xFF2A3042, 0.068), W(knee), W(foot));
            dc.DrawEllipse(B(0xFF0E1018), null, W(foot), 0.05 * h, 0.036 * h);
        }
        // the far arm, the body, the near arm
        var neck = new Vector(0, -0.30);
        dc.DrawLine(Limb(KeeperShirtDark, 0.065), W(p.ShoulderL), W(p.ElbowL)); dc.DrawLine(Limb(KeeperShirtDark, 0.058), W(p.ElbowL), W(p.HandL));
        dc.DrawLine(Limb(KeeperShorts, 0.20), W(new Vector(0, 0.02)), W(new Vector(0, -0.06)));
        dc.DrawLine(Limb(KeeperShirt, 0.21), W(new Vector(0, -0.05)), W(neck));
        dc.DrawLine(Limb(Alpha(0xFFFFFFFF, 0.4), 0.03), W(new Vector(-0.05, -0.07)), W(new Vector(-0.05, -0.27)));
        dc.DrawLine(Limb(KeeperShirt, 0.07), W(p.ShoulderR), W(p.ElbowR)); dc.DrawLine(Limb(KeeperShirt, 0.062), W(p.ElbowR), W(p.HandR));
        // head, with the hair a shade darker on top
        var head = W(p.Head);
        dc.DrawEllipse(B(KeeperSkin), null, head, 0.066 * h, 0.07 * h);
        dc.DrawGeometry(B(0xFF2B2118), null, new EllipseGeometry(W(p.Head + new Vector(0, -0.03)), 0.062 * h, 0.04 * h));
        // gloves
        foreach (var hand in new[] { p.HandL, p.HandR })
        {
            var g = W(hand);
            dc.DrawEllipse(B(KeeperGlove), new Pen(B(KeeperTrim), Math.Max(1, 0.012 * h)), g, 0.052 * h, 0.052 * h);
        }
        if (alpha < 1) dc.Pop();
    }

    /// <summary>The keeper and his notes for the goal-mouth view. Returns the keeper's end of the dive so the caller can place its labels.</summary>
    private void DrawKeeperAndNotes(DrawingContext dc, GoalMove mv, Rect r, double left, double right, double top, double ground, Point ball, double t, double flight)
    {
        var dive = GoalMoves.Keeper(mv);
        var now = KeeperAt(t, flight, dive, left, right, top, ground, ball);
        // a short trail while he is in the air
        if (dive.Side != 0 && t > 0.34 && t < flight + 0.2)
            for (int i = 3; i >= 1; i--) DrawKeeper(dc, KeeperAt(t - 0.045 * i, flight, dive, left, right, top, ground, ball), 0.16 / i);
        DrawKeeper(dc, now);

        // the way he went, once the ball is in
        double since = t - flight;
        double note = C01((since - 0.1) / 0.35);
        if (dive.Side != 0 && note > 0)
        {
            var start = KeeperAt(0, flight, dive, left, right, top, ground, ball).Pelvis;
            var end = new Point(now.Pelvis.X + dive.Side * 0.45 * now.Height, now.Pelvis.Y - 0.12 * now.Height);
            var mid = new Point((start.X + end.X) / 2, Math.Min(start.Y, end.Y) - 0.22 * now.Height);
            var pen = new Pen(B(Alpha(KeeperShirt, 0.8 * note)), 1.6) { DashStyle = new DashStyle(new double[] { 2.4, 2.6 }, 0), StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var arc = new StreamGeometry();
            using (var sg = arc.Open()) { sg.BeginFigure(start, false, false); sg.QuadraticBezierTo(mid, end, true, true); }
            arc.Freeze();
            dc.DrawGeometry(null, pen, arc);
            // the arrow head along the last stretch
            var dir = new Vector(end.X - mid.X, end.Y - mid.Y); dir.Normalize();
            var nrm = new Vector(-dir.Y, dir.X);
            dc.DrawGeometry(B(Alpha(KeeperShirt, 0.9 * note)), null, Shape(true, end + dir * 3, end - dir * 6 + nrm * 4.5, end - dir * 6 - nrm * 4.5));
        }

        // where the ball came to rest: a ring and tick marks that stay on the net
        if (since > 0.05)
        {
            double a = C01((since - 0.05) / 0.25), pulse = 0.5 + 0.5 * Math.Sin(since * 5.5);
            var gold = new Pen(B(Alpha(0xFFF2CE6B, 0.95 * a)), 1.7);
            dc.DrawEllipse(null, gold, ball, 10.5 + 1.6 * pulse, 10.5 + 1.6 * pulse);
            for (int i = 0; i < 4; i++)
            {
                double ang = i * Math.PI / 2 + Math.PI / 4, c = Math.Cos(ang), s = Math.Sin(ang);
                dc.DrawLine(gold, new Point(ball.X + c * 14, ball.Y + s * 14), new Point(ball.X + c * 19, ball.Y + s * 19));
            }
        }
    }

    /// <summary>The two notes under the goal: which way the keeper went (an estimate) and where in the net the ball came to rest.</summary>
    private void DrawGoalNotes(DrawingContext dc, GoalMove mv, Rect r, double ground, double since)
    {
        var dive = GoalMoves.Keeper(mv);
        double chips = C01((since - 0.3) / 0.35);
        if (chips > 0)
        {
            string keeper = dive.Side switch { -1 => "Keeper dived left", 1 => "Keeper dived right", _ => "Keeper stayed up" };
            string net = GoalMoves.ZoneLabel(mv);
            var k1 = Txt(keeper, 10.5, 750, White); var est = Txt("est.", 8.5, 650, 0x8CFFFFFF); var n1 = Txt(net, 10.5, 750, White);
            double w1 = 22 + k1.WidthIncludingTrailingWhitespace + 4 + est.WidthIncludingTrailingWhitespace + 8, w2 = 22 + n1.WidthIncludingTrailingWhitespace + 8, gapW = 8;
            double x = (r.Left + r.Right) / 2 - (w1 + gapW + w2) / 2, y = ground + 8 + (1 - OutCubic(chips)) * 8, hgt = 20;
            dc.PushOpacity(chips);
            dc.DrawRoundedRectangle(B(0xCC08080C), new Pen(B(Alpha(KeeperShirt, 0.55)), 1), new Rect(x, y, w1, hgt), hgt / 2, hgt / 2);
            dc.DrawEllipse(B(KeeperShirt), null, new Point(x + 11, y + hgt / 2), 4.2, 4.2);
            dc.DrawText(k1, new Point(x + 20, y + (hgt - k1.Height) / 2));
            dc.DrawText(est, new Point(x + 20 + k1.WidthIncludingTrailingWhitespace + 4, y + (hgt - est.Height) / 2 + 0.5));
            double x2 = x + w1 + gapW;
            dc.DrawRoundedRectangle(B(0xCC08080C), new Pen(B(Alpha(0xFFF2CE6B, 0.6)), 1), new Rect(x2, y, w2, hgt), hgt / 2, hgt / 2);
            DrawFootball(dc, new Point(x2 + 11, y + hgt / 2), 4.6, 0.6);
            dc.DrawText(n1, new Point(x2 + 20, y + (hgt - n1.Height) / 2));
            dc.Pop();
        }
    }

    /// <summary>The keeper on the 3D pitch: a disc in his shirt colour on the goal line that shifts to the side he dives to as the shot arrives.</summary>
    private void DrawKeeperDisc(DrawingContext dc, StageLens lens, GoalMove mv, double t, double hit)
    {
        var dive = GoalMoves.Keeper(mv);
        double k = C01((t - (hit - 0.7)) / 0.8), e = k * k * (3 - 2 * k);
        // before a dead ball is struck he shifts a little on his line, waiting
        double wait = GoalStage.Prelude(mv) > 0 && t < hit - 0.7 ? 0.45 * Math.Sin(t * 3.4) * (1 - e) : 0;
        double z = dive.Side * 2.7 * e + wait, x = 51.6;
        var ground = lens.Project(x, 0, z);
        var up = lens.Project(x, 0.95, z);
        double rad = Math.Clamp(lens.Scale(up.Depth) * 1.2, 4.2, 11.5);
        if (up.X < -50 || up.X > 4000) return;
        dc.DrawEllipse(B(0x66000000), null, Pt(ground), rad * 0.95, rad * 0.34);
        if (dive.Side != 0 && e > 0.05)
        {
            var from = lens.Project(x, 0.95, 0);
            dc.DrawLine(new Pen(B(Alpha(KeeperShirt, 0.7 * e)), 1.4) { DashStyle = new DashStyle(new double[] { 2, 2 }, 0) }, Pt(from), Pt(up));
        }
        dc.DrawEllipse(B(KeeperShirt), new Pen(B(0xF2FFFFFF), 1.1), Pt(up), rad, rad);
        if (rad >= 6.4) TextMid(dc, "GK", Math.Round(rad * 0.78), up.X, up.Y, 850, 0xFF18200A);
    }
}
