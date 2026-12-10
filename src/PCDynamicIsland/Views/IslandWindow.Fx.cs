using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>The island's livelier marble: veins that dance with the music's bass, a night sky after midnight, and the island taking a
/// shape (a ball, a bell) before a card opens.</summary>
public partial class IslandWindow
{
    /// <summary>A card opened (not a live refresh of the one on show).</summary>
    public event Action<IslandRequest>? CardShown;

    /// <summary>Where the island is on its screen, in that screen's pixels; null when it can't be said.</summary>
    public (System.Windows.Forms.Screen Screen, Rect Pill)? ScreenSpot()
    {
        try
        {
            if (!IsVisible || PresentationSource.FromVisual(Pill) == null) return null;
            var a = Pill.PointToScreen(new Point(0, 0));
            var b = Pill.PointToScreen(new Point(Pill.ActualWidth, Pill.ActualHeight));
            return (PickScreen(), new Rect(a, b));
        }
        catch { return null; }
    }

    // ------------------------------------------------------------------ veins that dance with the music
    private double _veinKick, _bassAvg;
    private uint _danceColor;

    private bool VeinsCanDance => _s.MarbleFinish && _s.VeinDance && !_effectsReduced && _mode is IslandMode.Compact or IslandMode.Media;

    /// <summary>Each frame while music plays: the veins flare with every kick of the bass, in the album's colour.</summary>
    private double _veinDt, _bassMax;

    private void DanceVeins(float[]? bands, float peak, double dt)
    {
        if (_morphing || !_info.IsPlaying || !VeinsCanDance) { _veinDt = 0; StopDance(_morphing ? 0 : dt); return; }
        // the veins flare at 25 frames a second, however fast the bars run: a glow doesn't need more, and every frame of this window is a copy of it
        // to the desktop. The loudest bass between two frames is what flares, so a kick is never missed.
        _bassMax = Math.Max(_bassMax, bands != null ? bands[0] : Math.Max(0, peak));
        _veinDt += dt;
        if (_veinDt < 0.040) return;
        dt = _veinDt; _veinDt = 0;
        double bass = _bassMax; _bassMax = 0;
        _bassAvg += (bass - _bassAvg) * Math.Min(1, dt * 1.5);
        double hit = Math.Clamp((bass - _bassAvg * 0.88) * 3.1 + bass * 0.22, 0, 1);          // a kick stands out from the song's level
        _veinKick += (hit - _veinKick) * (hit > _veinKick ? 0.68 : Math.Min(1, dt * 7));
        uint c = VeinGlowPlan.GoalArgb(0xFF000000u | ((uint)_accent.Color.R << 16) | ((uint)_accent.Color.G << 8) | _accent.Color.B);
        if (c != _danceColor || VeinBeat.Background == null) { _danceColor = c; VeinBeat.Background = MarbleFinish.VeinLight(c); }
        VeinBeat.Visibility = Visibility.Visible;
        double lit = Math.Clamp(0.05 + 0.92 * _veinKick, 0, 1) * (WarmOn && _mode == IslandMode.Compact ? 0.35 : 1);
        if (Math.Abs(VeinBeat.Opacity - lit) >= 0.03) VeinBeat.Opacity = lit;              // a change too small to see isn't drawn
    }

    private void StopDance(double dt)
    {
        if (VeinBeat.Visibility != Visibility.Visible) return;
        _veinKick = dt <= 0 ? 0 : Math.Max(0, _veinKick - dt * 3);
        VeinBeat.Opacity = _veinKick;
        if (_veinKick <= 0) VeinBeat.Visibility = Visibility.Collapsed;
    }

    // ------------------------------------------------------------------ after midnight: the night sky
    private bool _galaxy;
    private DateTime _galaxyForcedUntil = DateTime.MinValue;
    private DispatcherTimer? _galaxyClock;
    private bool _twinkling;

    /// <summary>The island's body when the marble finish is on: the stone, or the night sky from midnight to dawn.</summary>
    private Brush Stone => _galaxy ? GalaxyFinish.Body : MarbleFinish.Body;

    private bool GalaxyWanted => _s.MarbleFinish && _s.GalaxyNights && (DateTime.Now < _galaxyForcedUntil || Galaxy.IsNight(DateTime.Now));

    private void StartGalaxyClock()
    {
        _galaxy = GalaxyWanted;
        _galaxyClock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(40) };
        _galaxyClock.Tick += (_, _) => CheckGalaxy();
        _galaxyClock.Start();
    }

    private void CheckGalaxy()
    {
        bool night = GalaxyWanted;
        if (night != _galaxy)
        {
            _galaxy = night;
            ApplyPillChrome(_mode == IslandMode.Compact);
            Logger.Info(night ? "The island's night sky is out" : "Dawn: back to marble");
        }
        UpdateTwinkle();
    }

    /// <summary>The bright stars breathe slowly (about 12 frames a second), only while the sky is out and the island is.</summary>
    private void UpdateTwinkle()
    {
        bool want = _galaxy && IsVisible && !_effectsReduced && !(WarmOn && _mode == IslandMode.Compact);
        if (want == _twinkling) return;
        _twinkling = want;
        if (!want)
        {
            StarTwinkle.BeginAnimation(OpacityProperty, null);
            StarTwinkle.Visibility = Visibility.Collapsed;
            return;
        }
        StarTwinkle.Background = GalaxyFinish.Twinkle;
        StarTwinkle.Visibility = Visibility.Visible;
        var a = new DoubleAnimation(0.05, 0.95, TimeSpan.FromSeconds(2.6)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() };
        Timeline.SetDesiredFrameRate(a, 12);
        StarTwinkle.BeginAnimation(OpacityProperty, a);
    }

    /// <summary>Terminal preview (<c>--widget galaxy</c>): the night sky for half a minute.</summary>
    public void PreviewGalaxy()
    {
        _galaxyForcedUntil = DateTime.Now.AddSeconds(30);
        CheckGalaxy();
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(31) };
        t.Tick += (_, _) => { t.Stop(); CheckGalaxy(); };
        t.Start();
    }

    // ------------------------------------------------------------------ a shape for a moment: a ball for a goal, a bell for a reminder
    private bool _morphing;

    private MorphShape? ShapeFor(IslandRequest r)
    {
        if (!_s.ShapeShift || _mode != IslandMode.Compact || !IsVisible || Calm(r)) return null;
        if (r.Match is { Kind: MatchViewKind.Goal, Tag: not "replay" }) return MorphShape.Ball;
        return r.Kind == IslandKind.Notification && r.Key.StartsWith("n:reminder|", StringComparison.Ordinal) ? MorphShape.Bell : null;
    }

    private void MorphThenShow(MorphShape shape, IslandRequest r, int token)
    {
        _morphing = true;
        _twinkling = false;
        var tint = r.Match is { Goal: { } g, Match: { } m } ? Argb(VeinGlowPlan.GoalArgb(g.ForHome ? m.HomeArgb : m.AwayArgb)) : Color.FromRgb(0xF2, 0xCE, 0x6B);
        var size = shape == MorphShape.Ball ? new Size(80, 80) : new Size(84, 90);
        CompactPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(120)));
        Morph.Start(shape, tint);
        ApplyCorners();
        AnimatePill(size, () => { });
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(shape == MorphShape.Ball ? 1150 : 1350) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (token != _dropToken) return;                 // something newer arrived: it already ended the shape
            EndMorph();
            PresentNow(r);
        };
        t.Start();
    }

    private void EndMorph()
    {
        if (!_morphing) return;
        _morphing = false;
        Morph.Stop();
        Layers.Opacity = 1;
        CompactPanel.BeginAnimation(OpacityProperty, null);
        CompactPanel.Opacity = 1;
        ApplyPillChrome(_mode == IslandMode.Compact);          // the body and rim again
        ApplyCorners();
        UpdateTwinkle();
        AnimatePill(PillSize(_mode), () => { });
    }

    /// <summary>While the island is a ball it is perfectly round; while it is a bell its body steps aside for the bell itself.</summary>
    private bool MorphCorners()
    {
        if (!_morphing) return false;
        Pill.CornerRadius = new CornerRadius(Math.Min(Pill.ActualWidth, Pill.ActualHeight) / 2);
        // everything that was in the island steps aside (its rounded layers would show as squares around the shape)
        Layers.Opacity = 0;
        VeinGlow.Visibility = VeinBeat.Visibility = StarTwinkle.Visibility = Visibility.Collapsed;
        if (Morph.Shape == MorphShape.Bell)
        {
            Pill.Background = Brushes.Transparent;
            Pill.BorderThickness = new Thickness(0);
        }
        return true;
    }

    /// <summary>Terminal preview (<c>--widget morph-ball</c> / <c>morph-bell</c>).</summary>
    public void PreviewMorph(MorphShape shape)
    {
        if (_morphing) return;
        _morphing = true;
        _twinkling = false;
        Morph.Start(shape, Color.FromRgb(0xF2, 0xCE, 0x6B));
        CompactPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(120)));
        ApplyCorners();
        AnimatePill(shape == MorphShape.Ball ? new Size(80, 80) : new Size(84, 90), () => { });
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        t.Tick += (_, _) => { t.Stop(); EndMorph(); };
        t.Start();
    }
}
