using System;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The island's motion ecosystem (the setting "Motion"). A card's content arrives by a choreography drawn for what the card is and never the
/// same one twice running; an app's notifications always arrive their own way; the old content leaves in one of twelve ways; the island lifts
/// when the mouse is on it, gives a little when the wheel turns, stretches when dragged and, when nothing has happened for a while, now and
/// then breathes or glints. Everything is a one-shot made of render transforms and opacity (nothing runs while the island is at rest), it
/// follows the side the island opens from, and it stays off when effects are reduced (low battery, a game) or Windows is told to show no animations.
/// </summary>
public partial class IslandWindow
{
    private readonly MotionDirector _dir = new();
    private readonly Random _rnd = new();

    private MotionRichness Richness => (MotionRichness)Math.Clamp(_s.MotionLevel, 0, 2);

    /// <summary>The motion beyond the plain one is on: the setting, no reduced effects, and Windows' own "show animations" switch is on.</summary>
    private bool MotionOn => _s.MotionLevel > 0 && !_effectsReduced && SystemParameters.ClientAreaAnimation;

    /// <summary>The side the island opens from: horizontal (+1 hugs the right, -1 the left, 0 the middle) and vertical (+1 grows upward from a bottom edge, -1 downward).</summary>
    private (int Hx, int Vy) MotionFlow()
    {
        var p = _s.EffectivePosition;
        return (IslandPlacement.Horizontal(p), IslandPlacement.IsBottom(p) ? 1 : -1);
    }

    // ------------------------------------------------------------------ a card arrives
    /// <summary>The content of a widget card arrives by a choreography. False: nothing played (the old arrival runs).</summary>
    private bool PlayChoreo()
    {
        if (!MotionOn || _mode != IslandMode.Widget || WidgetContent.Visibility != Visibility.Visible) return false;
        var (hx, vy) = MotionFlow();
        bool goal = _widgetReq?.Match is { Kind: MatchViewKind.Goal };
        var c = _dir.Choreo(MotionCatalog.FeelFor(_widgetKind, false, false, goal));
        int i = 0;
        double Delay() => 110 + i++ * c.Stagger;
        void Role(UIElement e, string step)
        {
            if (e.Visibility != Visibility.Visible) { i++; return; }
            Motion.In(e, MotionCatalog.Entrance(step).Flow(hx, vy), Delay() / Speed, Speed, Richness);
        }
        Role(WidgetTile, c.Tile);
        Role(WidgetTitle.Visibility == Visibility.Visible ? WidgetTitle : WidgetDual, c.Text);
        Role(WidgetSub, c.Text);
        Role(WidgetBody, c.Body);
        Role(WidgetBarHost, c.Body);
        Role(WidgetBtn1, c.Buttons); Role(WidgetBtn2, c.Buttons);
        // a bar fills from empty to its value instead of appearing full
        if (WidgetBarHost.Visibility == Visibility.Visible && _widgetReq is { Progress: >= 0 } req && double.IsFinite(_widgetW))
        {
            double to = Math.Clamp(req.Progress, 0, 1) * Math.Max(0, _widgetW - 32);
            WidgetBarFill.BeginAnimation(WidthProperty, new DoubleAnimation(0, to, TimeSpan.FromMilliseconds(760 / Speed))
            { BeginTime = TimeSpan.FromMilliseconds(260 / Speed), EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } });
        }
        if (c.Flourish is { } fl)
        {
            UIElement? glyph = WidgetGlyph.Visibility == Visibility.Visible ? WidgetGlyph : WidgetIcon.Visibility == Visibility.Visible ? WidgetIcon : null;
            if (glyph != null) Motion.Flourish(glyph, fl, (110 + 420) / Speed, Speed, Richness);
        }
        return true;
    }

    private string _noticeKey = "";

    private static bool HasArabic(string s) { foreach (char c in s) if (c is >= '\u0600' and <= '\u06FF') return true; return false; }

    /// <summary>A notification that has no hand-made arrival: the app's own choreography (the same app always arrives the same way), or one drawn
    /// for the moment when it has no app.</summary>
    private bool NoticeChoreo()
    {
        if (!MotionOn || _noticeMotion is not ("" or "drop" or "fade")) return false;
        var (hx, vy) = MotionFlow();
        var c = string.IsNullOrEmpty(_noticeKey) ? _dir.Choreo(Feel.Lively, "notice") : MotionDirector.Signature(_noticeKey);
        int i = 0;
        void Role(UIElement e, string step) => Motion.In(e, MotionCatalog.Entrance(step).Flow(hx, vy), (110 + i++ * c.Stagger) / Speed, Speed, Richness);
        Role(NoticeTile, c.Tile);
        Role(NoticeTitle, c.Text);
        if (NoticeMsg.Visibility == Visibility.Visible) Role(NoticeMsg, c.Text);
        if (c.Flourish is { } fl)
            Motion.Flourish(NoticeAppIcon.Visibility == Visibility.Visible ? NoticeAppIcon : NoticeGlyph, fl, (110 + 420) / Speed, Speed, Richness);
        return true;
    }

    /// <summary>The panel that is leaving goes in one of twelve ways (the look's own entrance still brings the new one in).</summary>
    private bool LeaveWithMotion(UIElement panel)
    {
        if (!MotionOn) return false;
        var (hx, vy) = MotionFlow();
        Motion.Out(panel, _dir.Exit().Flow(hx, vy), Speed, Richness);
        return true;
    }

    // ------------------------------------------------------------------ the mouse on the island
    private static readonly IEasingFunction Soft = new CubicEase { EasingMode = EasingMode.EaseOut };
    private static readonly IEasingFunction Settle = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };

    /// <summary>The scale the island rests at: a hair bigger while the mouse is on it.</summary>
    private double RestScale => _hovering && MotionOn && _mode is IslandMode.Compact or IslandMode.Media ? 1.018 : 1;

    /// <summary>The mouse arrives (or leaves): the island lifts a little toward it, or settles back.</summary>
    private void HoverLift(bool on)
    {
        if (!MotionOn || _pulling || _dragging || _mode is not (IslandMode.Compact or IslandMode.Media)) return;
        double to = on ? 1.018 : 1;
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(on ? 190 : 380)) { EasingFunction = on ? Soft : Settle };
        _pillScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, a);
        _pillScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, a);
    }

    private DateTime _lastNudge;

    /// <summary>A turn of the wheel: the island gives a couple of units the way it was turned and comes back.</summary>
    private void Nudge(int dir)
    {
        if (!MotionOn || (DateTime.UtcNow - _lastNudge).TotalMilliseconds < 260) return;
        _lastNudge = DateTime.UtcNow;
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(2.6 * dir, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(80)), Soft));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380)), Settle));
        _pillShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, a);
    }

    /// <summary>Picked up to be moved: it stretches a little in the hand, and settles like jelly when let go.</summary>
    private void DragFeel(bool start)
    {
        if (!MotionOn) return;
        var x = new DoubleAnimation(start ? 1.035 : 1, TimeSpan.FromMilliseconds(start ? 150 : 520)) { EasingFunction = start ? Soft : new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 1, Springiness = 5 } };
        var y = new DoubleAnimation(start ? 0.965 : 1, TimeSpan.FromMilliseconds(start ? 150 : 520)) { EasingFunction = x.EasingFunction };
        _pillScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, x);
        _pillScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, y);
    }

    // ------------------------------------------------------------------ music and numbers
    /// <summary>+1 when the song after this one was asked for (or the music went on by itself), -1 for the one before: the title, the artist and the
    /// cover come in from the side the song came from.</summary>
    private int _trackDir = 1;

    private bool? _lastPlaying;
    private static readonly MotionStep GlyphTurn = new("glyph-turn", Sx: 0.7, Sy: 0.7, Rot: -40, Op: 1, Ms: 300, Ease: MotionEase.Back, Over: 0.5);

    /// <summary>Play turns into pause and back: the symbol turns and settles instead of swapping.</summary>
    private void MorphPlayGlyph(bool playing)
    {
        bool first = _lastPlaying == null;
        if (_lastPlaying == playing) return;
        _lastPlaying = playing;
        if (first || !MotionOn) return;
        if (PlayBtn.IsVisible) Motion.In(PlayBtn, GlyphTurn, 0, Speed, Richness, opacity: false);
        if (CoverPlay.IsVisible) Motion.In(CoverPlay, GlyphTurn, 0, Speed, Richness, opacity: false);
    }

    private DateTime _lastGlanceTick;

    /// <summary>The volume ring (or the brightness one) gives a small pulse for every step of a change that is still going on.</summary>
    private void GlanceTick()
    {
        if (!MotionOn || (DateTime.UtcNow - _lastGlanceTick).TotalMilliseconds < 110) return;
        _lastGlanceTick = DateTime.UtcNow;
        Motion.Flourish(GlanceDot, "pulse", 0, Speed * 1.4, Richness);
    }

    // ------------------------------------------------------------------ alive while nothing happens
    private DispatcherTimer? _ambientTimer;
    private string _lastAmbient = "";

    private void StartAmbient()
    {
        _ambientTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = NextAmbient() };
        _ambientTimer.Tick += (_, _) => { _ambientTimer!.Interval = NextAmbient(); PlayAmbient(); };
        _ambientTimer.Start();
    }

    private TimeSpan NextAmbient() => TimeSpan.FromSeconds(55 + _rnd.Next(0, 70));

    /// <summary>Once in a minute or so, when the island has been left alone: a slow breath, a tiny shake of the head, or a glint across the glass.
    /// Never twice the same, never while something is on, never while it is away or the mouse is on it.</summary>
    private void PlayAmbient()
    {
        if (!MotionOn || !IsVisible || _mode != IslandMode.Compact || _hovering || _morphing || _pulling || _dragging || DockRetracted) return;
        var options = WarmOn ? new[] { "breath", "nod" } : new[] { "breath", "nod", "glint" };
        string pick = _dir.Pick("ambient", options, o => o, 1);
        _lastAmbient = pick;
        switch (pick)
        {
            case "breath":
            {
                var a = new DoubleAnimationUsingKeyFrames();
                a.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                a.KeyFrames.Add(new EasingDoubleKeyFrame(1.035, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(760)), new SineEase { EasingMode = EasingMode.EaseInOut }));
                a.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1650)), new SineEase { EasingMode = EasingMode.EaseInOut }));
                _pillScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, a);
                _pillScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, a);
                break;
            }
            case "nod":
            {
                var a = new DoubleAnimationUsingKeyFrames();
                double[] xs = { 0, -2.2, 1.8, -1, 0 };
                for (int k = 0; k < xs.Length; k++) a.KeyFrames.Add(new EasingDoubleKeyFrame(xs[k], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(k * 130)), new SineEase()));
                _pillShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, a);
                break;
            }
            default:
                SheenMove.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, new DoubleAnimation(-60, 60, TimeSpan.FromMilliseconds(1100)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
                break;
        }
    }
}
