using System;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>Where the ball is: on the pitch (0..100 both ways, the scoring side's frame), how high (metres), in which action and how
/// far through it.</summary>
public readonly record struct BallState(double X, double Y, double H, int Step, double K);

/// <summary>What the broadcast camera looks at (world metres: x along the pitch toward the goal, z across it) and how close.</summary>
public readonly record struct StageCamera(double X, double Z, double Zoom);

/// <summary>
/// The cinematic replay of a goal: when each part happens, where the ball is at any moment, and a camera that follows it over a pitch
/// seen in 3D from the stands. The parts: a short settle, the move action by action, the finish in slow motion, the view from behind the
/// shooter as the ball hits the net, then the whole move from above. Pure, so every frame is the same for the same moment.
/// </summary>
public static class GoalStage
{
    // the view from behind the shooter lasts long enough to see the keeper go and where in the net the ball came to rest
    public const double Intro = 0.45, FinalShot = 1.15, Impact = 0.35, CutIn = 3.0, Outro = 0.8;
    public const double HalfLength = 52.5, HalfWidth = 34;

    public static double StepSeconds(MoveKind k) => k switch { MoveKind.Pass => 0.38, MoveKind.Cross => 0.62, MoveKind.Carry => 0.34, MoveKind.Shot => 0.46, _ => FinalShot };

    // ------------------------------------------------------------------ the lead-in of a dead ball
    /// <summary>Whether the first action starts at a corner flag / on a touchline / in range of goal: a lead-in only makes sense there.</summary>
    public static bool AtCorner(MoveStep s) => s.X1 >= 92 && (s.Y1 <= 14 || s.Y1 >= 86);
    public static bool AtTouchline(MoveStep s) => s.Y1 <= 6 || s.Y1 >= 94;
    /// <summary>A free kick the keeper has a wall for: a direct shot from where one is given (the feed's place of the shot, in range).</summary>
    public static bool WallShot(GoalMove m) => m.Steps.Count > 0 && m.Steps[0].Kind == MoveKind.Goal && m.Steps[0].X1 >= 62 && Math.Abs(m.Steps[0].Y1 - 50) <= 32;

    /// <summary>Seconds before the ball moves while the picture shows the dead ball being set up: a penalty (the taker steps back, the keeper
    /// waits on his line, the run-up), a free kick (the wall forms, the run-up), a corner (the flag, the taker), a throw-in (the ball
    /// over his head). 0 for everything else, and where the first action doesn't start where such a thing happens.</summary>
    public static double Prelude(GoalMove m)
    {
        if (m.Steps.Count == 0) return 0;
        var s = m.Steps[0];
        return GoalMoves.KindOf(m) switch
        {
            GoalKind.Penalty => 2.0,
            GoalKind.FreeKick => WallShot(m) ? 1.9 : 1.2,
            GoalKind.Corner => AtCorner(s) ? 1.4 : 0,
            GoalKind.ThrowIn => AtTouchline(s) ? 0.9 : 0,
            _ => 0,
        };
    }

    /// <summary>How long of the lead-in is the run-up, the last seconds before the strike.</summary>
    public static double RunUp(GoalMove m) => Prelude(m) <= 0 ? 0 : GoalMoves.KindOf(m) switch
    {
        GoalKind.Penalty or GoalKind.FreeKick => 0.6, GoalKind.Corner => 0.5, GoalKind.ThrowIn => 0.35, _ => 0,
    };

    /// <summary>The moment the dead ball is struck: the ball starts to move.</summary>
    public static double StrikeAt(GoalMove m) => Intro + Prelude(m);

    /// <summary>The taker during the lead-in, in world metres: <paramref name="Visible"/> false before it and from the strike on (the ordinary
    /// player disc takes over), <paramref name="Running"/> while he runs at the ball.</summary>
    public readonly record struct Taker(double X, double Z, bool Running, bool Visible);

    /// <summary>Where the taker is at a moment: he steps back from the ball to a stance off to one side, waits, and runs up to it so that he
    /// arrives as the ball is struck. The side he swings in is the same every time for the same player.</summary>
    public static Taker TakerAt(GoalMove m, double t)
    {
        double pre = Prelude(m);
        var s = m.Steps[0];
        double bx = WorldX(s.X1), bz = WorldZ(s.Y1);
        double u = t - Intro;
        if (pre <= 0 || u < 0 || u >= pre) return new Taker(bx, bz, false, false);
        var kind = GoalMoves.KindOf(m);
        // the way he faces (ball to target) and how far back and round he stands
        double tx = kind == GoalKind.Corner ? HalfLength - 11 : kind == GoalKind.ThrowIn ? bx : HalfLength, tz = 0;       // the spot / the goal / across the pitch
        double dx = tx - bx, dz = tz - bz, dl = Math.Max(0.001, Math.Sqrt(dx * dx + dz * dz));
        dx /= dl; dz /= dl;
        (double back, double swing, double walk) = kind switch
        {
            GoalKind.Penalty => (4.6, 34.0, 0.7),
            GoalKind.FreeKick => WallShot(m) ? (4.2, 30.0, 0.4) : (3.2, 25.0, 0.3),
            GoalKind.Corner => (3.0, 28.0, 0.5),
            _ => (1.7, 0.0, 0.0),
        };
        double sign = (s.Player.Sum(c => (int)c) & 1) == 0 ? 1 : -1, ang = sign * swing * Math.PI / 180;
        double run = RunUp(m);
        (double X, double Z) Behind(double frac)             // frac 1 = the stance, 0 = on the ball
        {
            double a = ang * frac, c = Math.Cos(a), sn = Math.Sin(a);
            return (bx - back * frac * (dx * c - dz * sn), bz - back * frac * (dx * sn + dz * c));
        }
        double goRun = pre - run;
        if (u < walk) { var p = Behind(Ease(u / walk)); return new Taker(p.X, p.Z, false, true); }
        if (u < goRun) { var p = Behind(1); return new Taker(p.X, p.Z, false, true); }
        var q = Behind(1 - Ease((u - goRun) / run));
        return new Taker(q.X, q.Z, true, true);
    }

    /// <summary>The wall of a free kick: its middle (9.15 m from the ball on the line to the goal's middle) and the way it runs across the
    /// pitch; null when there is none.</summary>
    public static (double X, double Z, double AlongX, double AlongZ)? Wall(GoalMove m)
    {
        if (GoalMoves.KindOf(m) != GoalKind.FreeKick || !WallShot(m)) return null;
        var s = m.Steps[0];
        double bx = WorldX(s.X1), bz = WorldZ(s.Y1), dx = HalfLength - bx, dz = -bz, dl = Math.Max(0.001, Math.Sqrt(dx * dx + dz * dz));
        dx /= dl; dz /= dl;
        return (bx + 9.15 * dx, bz + 9.15 * dz, -dz, dx);
    }

    /// <summary>When the ball hits the net on the pitch.</summary>
    public static double HitAt(GoalMove m) => Intro + Prelude(m) + m.Steps.Sum(s => StepSeconds(s.Kind));
    /// <summary>When the view from behind the shooter starts, and when it gives way to the whole picture.</summary>
    public static double CutInAt(GoalMove m) => HitAt(m) + Impact;
    public static double OverviewAt(GoalMove m) => CutInAt(m) + CutIn;
    public static double Seconds(GoalMove m) => OverviewAt(m) + Outro;

    /// <summary>Metres from the pitch's centre.</summary>
    public static double WorldX(double x) => (x - 50) * HalfLength / 50;
    public static double WorldZ(double y) => (y - 50) * HalfWidth / 50;

    /// <summary>The height the finish crosses the line at.</summary>
    public static double NetMetres(NetHeight h) => h switch { NetHeight.High => 2.05, NetHeight.Low => 0.3, _ => 1.15 };

    /// <summary>The same, from the move's own height share when the feed gave one (a finish 3 % off the ground is not 30 cm).</summary>
    public static double NetMetres(GoalMove m) => m.NetFrac >= 0 ? 0.15 + Math.Clamp(m.NetFrac, 0, 1) * 2.15 : NetMetres(m.Height);

    /// <summary>How long each action takes, and when it starts.</summary>
    public static double StartOf(GoalMove m, int step) => Intro + Prelude(m) + m.Steps.Take(step).Sum(s => StepSeconds(s.Kind));

    public static BallState BallAt(GoalMove m, double t)
    {
        double u = t - Intro - Prelude(m);
        if (u <= 0) return Along(m, 0, 0);
        for (int i = 0; i < m.Steps.Count; i++)
        {
            double d = StepSeconds(m.Steps[i].Kind);
            if (u < d || i == m.Steps.Count - 1) return Along(m, i, Math.Clamp(u / d, 0, 1));
            u -= d;
        }
        return Along(m, m.Steps.Count - 1, 1);
    }

    /// <summary>The ball a share <paramref name="k"/> of the action's time in: passes slow down as they arrive, crosses fly, the finish
    /// races then hangs in slow motion as it reaches the line.</summary>
    public static BallState Along(GoalMove m, int i, double k)
    {
        double e = m.Steps[i].Kind switch
        {
            MoveKind.Carry or MoveKind.Cross => k,
            MoveKind.Goal => k < 0.55 ? k * 1.3 : 0.715 + (k - 0.55) * (0.285 / 0.45),
            _ => 1 - (1 - k) * (1 - k),
        };
        return PointOn(m, i, e);
    }

    /// <summary>The point a share <paramref name="f"/> of the way along an action's path (by distance, not time).</summary>
    public static BallState PointOn(GoalMove m, int i, double f)
    {
        var s = m.Steps[i];
        double x2 = s.Kind == MoveKind.Goal ? 101.7 : s.X2;                 // into the net, not just to the line
        double x = s.X1 + (x2 - s.X1) * f, y = s.Y1 + (s.Y2 - s.Y1) * f;
        double h = 0.18;
        if (s.Kind == MoveKind.Cross)
        {
            double metres = Math.Sqrt(Math.Pow((s.X2 - s.X1) * 1.05, 2) + Math.Pow((s.Y2 - s.Y1) * 0.68, 2));
            h += 4 * Math.Min(5.2, 1.4 + metres * 0.08) * f * (1 - f);
        }
        else if (s.Kind == MoveKind.Goal)
        {
            double from = m.Header ? 1.85 : 0.18, to = NetMetres(m);
            double far = Math.Clamp((100 - s.X1) / 25, 0, 1);
            h = from + (to - from) * f + 4 * (0.15 + 0.9 * far) * f * (1 - f);
        }
        else if (s.Kind == MoveKind.Shot) h += 1.6 * f * (1 - f);
        return new BallState(x, y, h, i, f);
    }

    /// <summary>The whole move in frame: its middle and how far to stand back.</summary>
    public static StageCamera Overview(GoalMove m)
    {
        double minX = m.Steps.Min(s => Math.Min(s.X1, s.X2)), maxX = 100;
        double minY = m.Steps.Min(s => Math.Min(s.Y1, s.Y2)), maxY = m.Steps.Max(s => Math.Max(s.Y1, s.Y2));
        double spanX = (maxX - minX) * HalfLength / 50, spanZ = (maxY - minY) * HalfWidth / 50;
        double zoom = Math.Clamp(46 / Math.Max(spanX + 6, (spanZ + 4) * 1.25), 0.56, 1.3);
        return new StageCamera(Math.Clamp(WorldX((minX + maxX) / 2), -30, 40), Math.Clamp(WorldZ((minY + maxY) / 2), -14, 14) * 0.5, zoom);
    }

    private static double Ease(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }
    private static StageCamera Mix(StageCamera a, StageCamera b, double k) => new(a.X + (b.X - a.X) * k, a.Z + (b.Z - a.Z) * k, a.Zoom + (b.Zoom - a.Zoom) * k);

    /// <summary>The camera at a moment: behind the ball with a little lag and a little lead, closer near the goal and closest for the
    /// finish, then back out to the whole move.</summary>
    public static StageCamera CameraAt(GoalMove m, double t)
    {
        var all = Overview(m);
        if (t >= OverviewAt(m)) return Mix(Follow(m, HitAt(m)), all, Ease((t - OverviewAt(m)) / Outro));
        if (Prelude(m) > 0)
        {
            // a dead ball: a fixed view of the spot, the wall and the goal while it is set up, then into the following camera at the strike
            var set = SetPieceView(m);
            double strike = StrikeAt(m);
            if (t < strike) return t < Intro + 0.25 ? Mix(all, set, Ease(t / (Intro + 0.25))) : set;
            return Mix(set, Follow(m, Math.Min(t, HitAt(m))), Ease((t - strike) / 0.55));
        }
        var f = Follow(m, Math.Min(t, HitAt(m)));
        return t < Intro + 0.25 ? Mix(all, f, Ease(t / (Intro + 0.25))) : f;
    }

    /// <summary>The camera while a dead ball is set up: the penalty area with the spot and the goal in one frame; the free kick between the
    /// ball and the goal; the corner from the flag in toward the box; the throw-in along the touchline.</summary>
    public static StageCamera SetPieceView(GoalMove m)
    {
        var s = m.Steps[0];
        double bx = WorldX(s.X1), bz = WorldZ(s.Y1);
        switch (GoalMoves.KindOf(m))
        {
            case GoalKind.Penalty: return new StageCamera(HalfLength - 7, 0, 1.7);
            case GoalKind.FreeKick:
            {
                double gap = Math.Sqrt((HalfLength - bx) * (HalfLength - bx) + bz * bz);
                return new StageCamera(Math.Clamp((bx + HalfLength) / 2 - 1, -30, 45), Math.Clamp(bz * 0.4, -14, 14), Math.Clamp(34 / (gap + 8), 1.05, 1.7));
            }
            case GoalKind.Corner: return new StageCamera(Math.Clamp(bx - 6, -30, 45), Math.Clamp(bz * 0.6, -20, 20), 1.35);
            default: return new StageCamera(Math.Clamp(bx - 3, -30, 45), Math.Clamp(bz * 0.4, -14, 14), 1.5);
        }
    }

    private static StageCamera Follow(GoalMove m, double t)
    {
        double ax = 0, az = 0; int n = 0;
        for (double dt = -0.42; dt <= 0.12; dt += 0.06)
        {
            var b = BallAt(m, t + dt);
            ax += WorldX(Math.Min(100, b.X)); az += WorldZ(b.Y); n++;
        }
        ax /= n; az /= n;
        var now = BallAt(m, t);
        double near = Ease((now.X - 66) / 22), finish = m.Steps[now.Step].Kind == MoveKind.Goal ? Ease(now.K * 1.5) : 0;
        double zoom = 1.3 + 0.28 * near + 0.3 * finish;
        return new StageCamera(Math.Clamp(ax, -34, 45), Math.Clamp(az * 0.7, -18, 18), zoom);
    }
}

/// <summary>A pinhole camera over the pitch: world metres (x toward the goal, y up, z away from the viewer) to screen points.</summary>
public sealed class StageLens
{
    private readonly double _ex, _ey, _ez, _fx, _fy, _fz, _rx, _rz, _ux, _uy, _uz, _cx, _cy, _f;

    public StageLens(StageCamera c, double left, double top, double width, double height)
    {
        _ex = c.X; _ey = 29 / c.Zoom + 2; _ez = Math.Min(c.Z - 50 / c.Zoom, -39);
        double dx = c.X - _ex, dy = -_ey, dz = c.Z - _ez, l = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        _fx = dx / l; _fy = dy / l; _fz = dz / l;
        // right = up × forward, then the true up = forward × right
        double rx = _fz, rz = -_fx, rl = Math.Sqrt(rx * rx + rz * rz);
        _rx = rx / rl; _rz = rz / rl;
        _ux = _fy * _rz; _uy = _fz * _rx - _fx * _rz; _uz = -_fy * _rx;
        _cx = left + width / 2; _cy = top + height * 0.52; _f = width * 1.12;
    }

    /// <summary>Screen point and depth (metres in front of the camera; ≤ 0 is behind it).</summary>
    public (double X, double Y, double Depth) Project(double x, double y, double z)
    {
        double dx = x - _ex, dy = y - _ey, dz = z - _ez;
        double depth = dx * _fx + dy * _fy + dz * _fz;
        double sx = dx * _rx + dz * _rz, sy = dx * _ux + dy * _uy + dz * _uz;
        double d = Math.Max(0.5, depth);
        return (_cx + _f * sx / d, _cy - _f * sy / d, depth);
    }

    /// <summary>Pixels per metre at a depth.</summary>
    public double Scale(double depth) => _f / Math.Max(0.5, depth);
}
