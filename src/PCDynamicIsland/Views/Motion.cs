using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// Plays the motion library (<see cref="MotionCatalog"/>) on WPF elements. Everything is moved with render transforms and opacity only, so it
/// costs the GPU a moment and nothing in layout, and nothing runs when nothing is moving. One transform rig per element (scale, skew, turn,
/// move) is kept and reused, so two motions never fight over an element: a new one starts from rest.
/// </summary>
internal static class Motion
{
    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    private static readonly IEasingFunction Silk = Freeze(new QuinticEase { EasingMode = EasingMode.EaseOut });
    private static readonly IEasingFunction Soft = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });
    private static readonly IEasingFunction SoftIn = Freeze(new CubicEase { EasingMode = EasingMode.EaseIn });
    private static readonly IEasingFunction Glide = Freeze(new SineEase { EasingMode = EasingMode.EaseInOut });
    private static readonly IEasingFunction Whip = Freeze(new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 });
    private static readonly IEasingFunction Spring = Freeze(new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 1, Springiness = 5 });

    public static IEasingFunction EaseFor(MotionEase e, double over) => e switch
    {
        MotionEase.Silk => Silk,
        MotionEase.Soft => Soft,
        MotionEase.Glide => Glide,
        MotionEase.Whip => Whip,
        MotionEase.Back => Freeze(new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = over }),
        MotionEase.Settle => Freeze(new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = Math.Min(over, 0.3) }),
        MotionEase.Elastic => Spring,
        _ => Freeze(new BackEase { EasingMode = EasingMode.EaseInOut, Amplitude = over }),
    };

    private sealed class Rigged
    {
        public readonly ScaleTransform Scale = new(1, 1);
        public readonly SkewTransform Skew = new();
        public readonly RotateTransform Turn = new();
        public readonly TranslateTransform Move = new();
        public readonly TransformGroup Group;
        public Rigged() => Group = new TransformGroup { Children = { Scale, Skew, Turn, Move } };
    }

    private static readonly ConditionalWeakTable<UIElement, Rigged> Rigs = new();

    /// <summary>The element's transform rig, at rest and with nothing animating on it.</summary>
    private static Rigged Rig(UIElement e)
    {
        var r = Rigs.GetValue(e, _ => new Rigged());
        if (!ReferenceEquals(e.RenderTransform, r.Group)) e.RenderTransform = r.Group;
        r.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null); r.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        r.Skew.BeginAnimation(SkewTransform.AngleXProperty, null);
        r.Turn.BeginAnimation(RotateTransform.AngleProperty, null);
        r.Move.BeginAnimation(TranslateTransform.XProperty, null); r.Move.BeginAnimation(TranslateTransform.YProperty, null);
        r.Scale.ScaleX = r.Scale.ScaleY = 1; r.Skew.AngleX = 0; r.Turn.Angle = 0; r.Move.X = r.Move.Y = 0;
        return r;
    }

    private static DoubleAnimation Tween(double from, double to, TimeSpan dur, TimeSpan begin, IEasingFunction ease) =>
        new(from, to, dur) { BeginTime = begin, EasingFunction = ease };

    /// <summary>The element arrives: it starts where the step says and comes to rest, its opacity rising on the way.</summary>
    public static void In(UIElement e, MotionStep step, double delayMs, double speed, MotionRichness level, bool opacity = true)
    {
        var s = step.Tame(level);
        var rig = Rig(e);
        double sp = Math.Max(0.3, speed);
        TimeSpan begin = TimeSpan.FromMilliseconds(delayMs), dur = TimeSpan.FromMilliseconds(s.Ms / sp);
        var ease = EaseFor(s.Ease, s.Over);
        e.RenderTransformOrigin = new Point(s.OriginX, s.OriginY);
        rig.Scale.ScaleX = s.Sx; rig.Scale.ScaleY = s.Sy; rig.Skew.AngleX = s.Skew; rig.Turn.Angle = s.Rot; rig.Move.X = s.Dx; rig.Move.Y = s.Dy;
        if (s.Sx != 1) rig.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, Tween(s.Sx, 1, dur, begin, ease));
        if (s.Sy != 1) rig.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, Tween(s.Sy, 1, dur, begin, ease));
        if (s.Skew != 0) rig.Skew.BeginAnimation(SkewTransform.AngleXProperty, Tween(s.Skew, 0, dur, begin, ease));
        if (s.Rot != 0) rig.Turn.BeginAnimation(RotateTransform.AngleProperty, Tween(s.Rot, 0, dur, begin, ease));
        if (s.Dx != 0) rig.Move.BeginAnimation(TranslateTransform.XProperty, Tween(s.Dx, 0, dur, begin, ease));
        if (s.Dy != 0) rig.Move.BeginAnimation(TranslateTransform.YProperty, Tween(s.Dy, 0, dur, begin, ease));
        if (opacity)
        {
            e.Opacity = s.Op;
            e.BeginAnimation(UIElement.OpacityProperty, Tween(s.Op, 1, TimeSpan.FromMilliseconds(Math.Min(s.Ms, 340) / sp), begin, Soft));
        }
    }

    /// <summary>The element leaves: it eases to where the step says (and, with <paramref name="opacity"/>, fades out).</summary>
    public static void Out(UIElement e, MotionStep step, double speed, MotionRichness level, bool opacity = false)
    {
        var s = step.Tame(level);
        var rig = Rig(e);
        double sp = Math.Max(0.3, speed);
        var dur = TimeSpan.FromMilliseconds(s.Ms / sp);
        e.RenderTransformOrigin = new Point(s.OriginX, s.OriginY);
        if (s.Sx != 1) rig.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, Tween(1, s.Sx, dur, TimeSpan.Zero, SoftIn));
        if (s.Sy != 1) rig.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, Tween(1, s.Sy, dur, TimeSpan.Zero, SoftIn));
        if (s.Skew != 0) rig.Skew.BeginAnimation(SkewTransform.AngleXProperty, Tween(0, s.Skew, dur, TimeSpan.Zero, SoftIn));
        if (s.Rot != 0) rig.Turn.BeginAnimation(RotateTransform.AngleProperty, Tween(0, s.Rot, dur, TimeSpan.Zero, SoftIn));
        if (s.Dx != 0) rig.Move.BeginAnimation(TranslateTransform.XProperty, Tween(0, s.Dx, dur, TimeSpan.Zero, SoftIn));
        if (s.Dy != 0) rig.Move.BeginAnimation(TranslateTransform.YProperty, Tween(0, s.Dy, dur, TimeSpan.Zero, SoftIn));
        if (opacity) e.BeginAnimation(UIElement.OpacityProperty, Tween(1, s.Op, dur, TimeSpan.Zero, SoftIn));
    }

    /// <summary>What an icon does once it has arrived: a few keyframes of scale, turn and rise that end where they began.</summary>
    public static void Flourish(UIElement glyph, string name, double delayMs, double speed, MotionRichness level)
    {
        foreach (var f in MotionCatalog.Flourishes)
        {
            if (f.Name != name) continue;
            var rig = Rig(glyph);
            glyph.RenderTransformOrigin = new Point(0.5, 0.5);
            double amt = level == MotionRichness.Expressive ? 1 : 0.7;               // comfortable: the same moves, smaller
            int n = f.Scale.Length;
            double total = f.Ms / Math.Max(0.3, speed);
            var sx = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(delayMs) };
            var tr = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(delayMs) };
            var ty = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(delayMs) };
            for (int i = 0; i < n; i++)
            {
                var t = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(total * i / Math.Max(1, n - 1)));
                sx.KeyFrames.Add(new EasingDoubleKeyFrame(1 + (f.Scale[i] - 1) * amt, t, Glide));
                tr.KeyFrames.Add(new EasingDoubleKeyFrame(f.Turn[i] * (f.Name == "spin" ? 1 : amt), t, Glide));
                ty.KeyFrames.Add(new EasingDoubleKeyFrame(f.Rise[i] * amt, t, Glide));
            }
            rig.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, sx); rig.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, sx);
            rig.Turn.BeginAnimation(RotateTransform.AngleProperty, tr);
            rig.Move.BeginAnimation(TranslateTransform.YProperty, ty);
            return;
        }
    }
}
