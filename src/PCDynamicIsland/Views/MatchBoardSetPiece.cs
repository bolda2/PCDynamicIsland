using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The lead-in of a goal from a dead ball in the goal replay: a penalty (the area lit, the spot ringed, the taker steps back and runs up
/// while the keeper waits on his line), a free kick (the wall forms 9.15 m from the ball, the taker runs up), a corner (the flag waves, the
/// taker runs at the ball), a throw-in (the ball over his head), and the tag that names how the goal came about. The timing is
/// <see cref="GoalStage"/>'s (<see cref="GoalStage.Prelude"/>). Only what the feed knows is placed: the ball, the taker (he is the player of
/// the move's first action) and the keeper's line; the wall is an illustration of the rule (9.15 m), not a record of who stood there.
/// </summary>
public sealed partial class MatchBoard
{
    private const uint Gold = 0xFFF2CE6B, FreeKickBlue = 0xFF6CC6FF, CornerOrange = 0xFFFF9F45, ThrowGreen = 0xFF8BE28B, CounterRed = 0xFFFF6B6B, SetPieceGrey = 0xFFB9C4D6;

    private static uint KindColour(GoalKind k) => k switch
    {
        GoalKind.Penalty => Gold, GoalKind.FreeKick => FreeKickBlue, GoalKind.Corner => CornerOrange, GoalKind.ThrowIn => ThrowGreen,
        GoalKind.Counter or GoalKind.OwnGoal => CounterRed, _ => SetPieceGrey,
    };

    /// <summary>A player as a disc on the pitch, the same look as the players of the move: a shadow, a ring and the initials.</summary>
    private (Point Up, double Rad) DrawDisc(DrawingContext dc, StageLens lens, double x, double z, uint fill, string name, bool gold, double size = 1)
    {
        var ground = lens.Project(x, 0, z);
        var up = lens.Project(x, 1.0, z);
        double rad = Math.Clamp(lens.Scale(up.Depth) * 1.25 * size, 4.6 * size, 12.5 * size);
        dc.DrawEllipse(B(0x66000000), null, Pt(ground), rad * 0.95, rad * 0.36);
        dc.DrawEllipse(B(fill), new Pen(B(gold ? 0xFFFFF3CF : 0xF2FFFFFF), gold ? 1.8 : 1.2), Pt(up), rad, rad);
        if (rad >= 6.4 && name.Length > 0)
        {
            var ft = Txt(MatchViewLayout.Initials(name), Math.Round(rad * 0.95), 800, gold || MatchViewLayout.DarkText(fill) ? 0xFF14110A : White);
            dc.DrawText(ft, new Point(up.X - ft.Width / 2, up.Y - ft.Height / 2));
        }
        return (Pt(up), rad);
    }

    private void NameChip(DrawingContext dc, Rect r, Point up, double rad, string name, uint colour)
    {
        if (name.Length == 0) return;
        var ft = Txt(Lineup.ShortName(name), 10.5, 800, colour);
        double tw = ft.Width + 9, th = ft.Height;
        double lx = Math.Clamp(up.X - tw / 2, r.Left + 3, r.Right - tw - 3);
        var spot = new Rect(lx, up.Y - rad - th - 3, tw, th);
        if (spot.Top < r.Top + 22) spot = new Rect(lx, up.Y + rad + 3, tw, th);
        dc.DrawRoundedRectangle(B(0xB3000000), null, spot, th / 2, th / 2);
        dc.DrawText(ft, new Point(spot.Left + 4.5, spot.Top));
    }

    /// <summary>The markings of the dead ball, on the grass under the players.</summary>
    private void DrawLeadInGround(DrawingContext dc, StageLens lens, GoalMove mv, double t)
    {
        double pre = GoalStage.Prelude(mv);
        if (pre <= 0) return;
        double u = t - GoalStage.Intro;
        double fade = C01(u / 0.3) * (1 - C01((u - pre) / 0.45));
        if (fade <= 0) return;
        var s0 = mv.Steps[0];
        double bx = GoalStage.WorldX(s0.X1), bz = GoalStage.WorldZ(s0.Y1);
        double pulse = 0.5 + 0.5 * Math.Sin(t * 7);
        StreamGeometry Ring(double cx, double cz, double rad) =>
            Path3(lens, true, Enumerable.Range(0, 28).Select(i => (cx + rad * Math.Cos(i * Math.PI / 14), 0.0, cz + rad * Math.Sin(i * Math.PI / 14))));
        // (the ring helper is also handed to the corner's markings)
        switch (GoalMoves.KindOf(mv))
        {
            case GoalKind.Penalty:
                // the penalty area lit, the spot ringed
                dc.DrawGeometry(B(Alpha(Gold, (0.08 + 0.06 * pulse) * fade)), null, Quad(lens, GoalStage.HalfLength - 16.5, -20.16, GoalStage.HalfLength, 20.16));
                dc.DrawGeometry(null, new Pen(B(Alpha(Gold, 0.8 * fade)), 1.7), Ring(bx, bz, 0.7 + 0.35 * pulse));
                break;
            case GoalKind.FreeKick:
                // the line to the middle of the goal, dotted, and the ball's place ringed
                dc.DrawGeometry(null, new Pen(B(Alpha(White, 0.5 * fade)), 1.3) { DashStyle = new DashStyle(new double[] { 2, 3 }, 0) },
                    Path3(lens, false, new[] { (bx, 0.0, bz), (GoalStage.HalfLength, 0.0, 0.0) }));
                dc.DrawGeometry(null, new Pen(B(Alpha(FreeKickBlue, 0.9 * fade)), 1.7), Ring(bx, bz, 0.55 + 0.3 * pulse));
                break;
            case GoalKind.Corner:
                DrawCornerGround(dc, lens, bx, bz, fade, pulse, Ring);
                break;
            case GoalKind.ThrowIn:
                double edge = Math.Sign(bz) * GoalStage.HalfWidth;
                dc.DrawGeometry(null, new Pen(B(Alpha(ThrowGreen, 0.85 * fade)), 2.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
                    Path3(lens, false, new[] { (bx - 3.5, 0.0, edge), (bx + 3.5, 0.0, edge) }));
                break;
        }
    }

    /// <summary>The quarter circle of the corner and a ring that breathes around the ball's place.</summary>
    private void DrawCornerGround(DrawingContext dc, StageLens lens, double bx, double bz, double fade, double pulse, Func<double, double, double, StreamGeometry> ring)
    {
        double cx = GoalStage.HalfLength, sz = bz >= 0 ? 1 : -1, cz = sz * GoalStage.HalfWidth;
        dc.DrawGeometry(null, new Pen(B(Alpha(White, 0.9 * fade)), 1.4),
            Path3(lens, false, Enumerable.Range(0, 11).Select(i => { double a = i * Math.PI / 20; return (cx - Math.Cos(a), 0.0, cz - sz * Math.Sin(a)); })));
        dc.DrawGeometry(null, new Pen(B(Alpha(CornerOrange, 0.9 * fade)), 1.8), ring(bx, bz, 0.8 + 0.5 * pulse));
    }

    /// <summary>The corner flag, drawn above the players so the taker doesn't hide it: a tall pole and a pennant that waves.</summary>
    private void DrawCornerPole(DrawingContext dc, StageLens lens, double bz, double t, double fade)
    {
        double cx = GoalStage.HalfLength, sz = bz >= 0 ? 1 : -1, cz = sz * GoalStage.HalfWidth;
        var foot = Pt(lens.Project(cx, 0, cz));
        var top = Pt(lens.Project(cx, 2.6, cz));
        dc.DrawLine(new Pen(B(Alpha(White, fade)), 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, foot, top);
        double wave = Math.Sin(t * 9);
        var tip = Pt(lens.Project(cx - 1.0, 2.35 + 0.1 * wave, cz - sz * 0.2 * wave));
        var low = Pt(lens.Project(cx, 1.95, cz));
        dc.DrawGeometry(B(Alpha(CornerOrange, fade)), new Pen(B(Alpha(White, 0.7 * fade)), 0.8), Shape(true, top, tip, low));
    }

    /// <summary>The players of the lead-in: the wall of a free kick and the taker stepping back and running up.</summary>
    private void DrawLeadInPlayers(DrawingContext dc, StageLens lens, Rect r, GoalMove mv, double t, uint team, uint other, int setUp)
    {
        double pre = GoalStage.Prelude(mv);
        double u = t - GoalStage.Intro;
        if (pre <= 0 || u < 0) return;
        var s0 = mv.Steps[0];
        if (GoalStage.Wall(mv) is { } w)
        {
            // five in a line across the ball's way to goal, closing up; they stay until the ball has gone over
            double form = OutCubic(u / 0.55), alpha = C01(u / 0.3) * (1 - C01((u - pre - 0.45) / 0.4));
            if (alpha > 0)
            {
                dc.PushOpacity(alpha);
                double sc = lens.Scale(lens.Project(w.X, 1.0, w.Z).Depth), rad = Math.Clamp(sc * 1.25 * 0.52, 4.6 * 0.52, 12.5 * 0.52), gap = 2 * rad * 1.12 / sc;
                for (int i = -2; i <= 2; i++)
                {
                    double along = i * gap + (1 - form) * 2.4 * (i == 0 ? 1 : Math.Sign(i));
                    DrawDisc(dc, lens, w.X + w.AlongX * along, w.Z + w.AlongZ * along, other, "", false, 0.52);
                }
                dc.Pop();
            }
        }
        var tk = GoalStage.TakerAt(mv, t);
        if (tk.Visible)
        {
            bool scorer = s0.Kind == MoveKind.Goal, assist = setUp == 0;
            uint fill = scorer ? Gold : assist ? AssistBlue : team;
            var (up, rad2) = DrawDisc(dc, lens, tk.X, tk.Z, fill, s0.Player, scorer);
            NameChip(dc, r, up, rad2, s0.Player, scorer ? Gold : assist ? AssistBlue : White);
        }
        if (GoalMoves.KindOf(mv) == GoalKind.Corner)
            DrawCornerPole(dc, lens, GoalStage.WorldZ(s0.Y1), t, C01(u / 0.3) * (1 - C01((u - pre) / 0.45)));
    }

    /// <summary>The tag that names how the goal came about, next to the REPLAY tag.</summary>
    private void KindTag(DrawingContext dc, Rect r, GoalMove mv)
    {
        var kind = GoalMoves.KindOf(mv);
        string label = GoalMoves.KindLabel(kind);
        if (label.Length == 0) return;
        var ft = Txt(label, 9.5, 800, White);
        var box = new Rect(r.Left + 8 + 62 + 5, r.Top + 8, ft.Width + 24, 17);
        dc.DrawRoundedRectangle(B(0xCC000000), new Pen(B(Alpha(KindColour(kind), 0.7)), 1), box, 8.5, 8.5);
        dc.DrawEllipse(B(KindColour(kind)), null, new Point(box.Left + 10, box.Top + 8.5), 3.2, 3.2);
        dc.DrawText(ft, new Point(box.Left + 17, box.Top + 2));
    }

    /// <summary>What the lower third says while the dead ball is set up; null once it is struck (or for a move without a lead-in).</summary>
    private static string? LeadInCaption(GoalMove mv, double t)
    {
        double pre = GoalStage.Prelude(mv), u = t - GoalStage.Intro;
        if (pre <= 0 || u < 0 || u >= pre) return null;
        string who = Lineup.ShortName(mv.Steps[0].Player);
        bool running = u >= pre - GoalStage.RunUp(mv);
        string name = who.Length > 0 ? who : "the taker";
        return GoalMoves.KindOf(mv) switch
        {
            GoalKind.Penalty => running ? $"{name} from the spot" : u < 0.8 ? "Penalty awarded" : $"{name} steps up",
            GoalKind.FreeKick => running ? $"{name} strikes it" : $"Free kick · {name} lines it up",
            GoalKind.Corner => running ? $"{name} swings it in" : $"Corner · {name} to take it",
            GoalKind.ThrowIn => $"Throw-in · {name}",
            _ => null,
        };
    }
}
