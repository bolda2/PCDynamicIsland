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

    /// <summary>When the ball hits the net on the pitch.</summary>
    public static double HitAt(GoalMove m) => Intro + m.Steps.Sum(s => StepSeconds(s.Kind));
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
    public static double StartOf(GoalMove m, int step) => Intro + m.Steps.Take(step).Sum(s => StepSeconds(s.Kind));

    public static BallState BallAt(GoalMove m, double t)
    {
        double u = t - Intro;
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
        var f = Follow(m, Math.Min(t, HitAt(m)));
        return t < Intro + 0.25 ? Mix(all, f, Ease(t / (Intro + 0.25))) : f;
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
