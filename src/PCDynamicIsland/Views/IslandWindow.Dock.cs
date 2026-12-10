using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The island away from its place, in three ways that share one stage. The island sits on <c>DockStage</c>; moving or shrinking the stage
/// puts the island away, and what stays is a quiet mark:
/// <list type="bullet">
/// <item><b>Right-edge dock</b> (setting): a slim tab on the right edge; the island slides out for a card, a goal, or when the mouse rests on the tab.</item>
/// <item><b>Corner L</b> (setting, corner positions): a thin L of light hugging the screen's corner; the island unfolds out of the corner.</item>
/// <item><b>Sidestep</b> (setting): a click that goes through the resting island onto the app under it tucks it onto the nearest edge for a while.</item>
/// </list>
/// The window stays flush with the screen's edge or corner (it cuts what slides past it), so nothing ever shows on the monitor next to it, and
/// while the island is away nothing in it is drawn.
/// </summary>
public partial class IslandWindow
{
    private const double DockRetractAfter = 1.3;

    private bool _dockOut = true;                  // the island is in view
    private bool _tucked;                          // the sidestep put it away
    private bool _dockWired;
    private DispatcherTimer? _dockTimer, _dockDwell;
    private (int X, int Y) _away = (1, 0);         // the way the stage leaves: right, left, down or up
    private DateTime _tuckedAt = DateTime.MinValue;
    private readonly SolidColorBrush _cornerBrush = new(Color.FromRgb(0xC9, 0xA4, 0x5C));

    private bool DockOn => _s.EdgeDock;
    private bool CornerOn => _s.CornerL && !_s.EdgeDock && IslandPlacement.IsCorner(_s.Position);
    /// <summary>The island rests away from view (a tab, a corner light) or has been put away.</summary>
    private bool AwayMode => DockOn || CornerOn || _tucked;
    private bool DockRetracted => AwayMode && !_dockOut;
    private double Hidden => (_away.X != 0 ? CanvasW : CanvasH) + 40;

    /// <summary>Puts the away modes on or off to match the settings, and the island where it belongs right now.</summary>
    private void ApplyDock()
    {
        ConfigureAway();
        if (!AwayMode)
        {
            _dockTimer?.Stop(); _dockDwell?.Stop();
            ResetStage();
            _dockOut = true;
            UpdateTimers();
            return;
        }
        SetDock(_mode != IslandMode.Compact || _hovering || _peek.Open, animate: false);
        UpdateDockHandle();
    }

    private void ResetStage()
    {
        DockSlide.BeginAnimation(TranslateTransform.XProperty, null); DockSlide.BeginAnimation(TranslateTransform.YProperty, null);
        DockScale.BeginAnimation(ScaleTransform.ScaleXProperty, null); DockScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        DockStage.BeginAnimation(OpacityProperty, null); DockHandle.BeginAnimation(OpacityProperty, null);
        DockSlide.X = DockSlide.Y = 0; DockScale.ScaleX = DockScale.ScaleY = 1; DockStage.Opacity = 1; DockHandle.Opacity = 0;
        DockStage.Visibility = Visibility.Visible;
    }

    /// <summary>Which way the island leaves, and where its tab, its corner light and the spots that wake it are.</summary>
    private void WireDock()
    {
        if (_dockWired) return;
        _dockWired = true;
        foreach (var z in new[] { DockZone, DockZone2 })
        {
            z.MouseEnter += (_, _) => DockDwell(true);
            z.MouseLeave += (_, _) => { DockDwell(false); if (_dockOut && _mode == IslandMode.Compact && !Pill.IsMouseOver) DockLater(0.9); };
        }
        Pill.MouseEnter += (_, _) => _dockTimer?.Stop();
        Pill.MouseLeave += (_, _) => { if (AwayMode && _mode == IslandMode.Compact) DockLater(0.9); };
    }

    private void ConfigureAway()
    {
        WireDock();
        var p = _s.EffectivePosition;
        int hz = IslandPlacement.Horizontal(p); bool bottom = IslandPlacement.IsBottom(p);
        bool tab = DockOn || _tucked, corner = CornerOn;
        if (DockOn) _away = (1, 0);
        else if (_tucked) _away = hz > 0 ? (1, 0) : hz < 0 ? (-1, 0) : (0, bottom ? 1 : -1);
        DockHandle.Visibility = tab ? Visibility.Visible : Visibility.Collapsed;
        DockZone.Visibility = tab || corner ? Visibility.Visible : Visibility.Collapsed;
        DockZone2.Visibility = corner ? Visibility.Visible : Visibility.Collapsed;
        CornerLight.Visibility = corner ? Visibility.Visible : Visibility.Collapsed;
        DockStage.RenderTransformOrigin = corner ? new Point(hz < 0 ? 0 : 1, bottom ? 1 : 0) : new Point(0.5, 0.5);
        if (tab) PlaceTab(hz, bottom);
        if (corner) PlaceCornerLight(hz, bottom);
    }

    /// <summary>The slim tab and its resting spot on the edge the island leaves by.</summary>
    private void PlaceTab(int hz, bool bottom)
    {
        bool strip = _away.X != 0;                       // a strip standing on the left or right edge (else lying on the top or bottom one)
        double len = DockOn ? 52 : 40;
        var brush = (LinearGradientBrush)DockHandle.Background;
        brush.StartPoint = new Point(0, 0); brush.EndPoint = strip ? new Point(0, 1) : new Point(1, 0);
        DockHandle.Width = strip ? 4 : len; DockHandle.Height = strip ? len : 4;
        DockZone.Width = strip ? 6 : len + 20; DockZone.Height = strip ? len + 20 : 6;
        var h = strip ? (_away.X > 0 ? HorizontalAlignment.Right : HorizontalAlignment.Left)
                      : (Pill.HorizontalAlignment == HorizontalAlignment.Stretch ? HorizontalAlignment.Center : Pill.HorizontalAlignment);
        var v = strip ? (DockOn ? VerticalAlignment.Center : Pill.VerticalAlignment == VerticalAlignment.Stretch ? VerticalAlignment.Center : Pill.VerticalAlignment)
                      : (_away.Y > 0 ? VerticalAlignment.Bottom : VerticalAlignment.Top);
        DockHandle.HorizontalAlignment = DockZone.HorizontalAlignment = h;
        DockHandle.VerticalAlignment = DockZone.VerticalAlignment = v;
        DockHandle.CornerRadius = strip ? (_away.X > 0 ? new CornerRadius(2, 0, 0, 2) : new CornerRadius(0, 2, 2, 0)) : (_away.Y > 0 ? new CornerRadius(2, 2, 0, 0) : new CornerRadius(0, 0, 2, 2));
        DockHandle.Margin = DockZone.Margin = new Thickness(0);
    }

    private void PlaceCornerLight(int hz, bool bottom)
    {
        var h = hz < 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right; var v = bottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        CornerLight.HorizontalAlignment = h; CornerLight.VerticalAlignment = v;
        CornerLight.RenderTransform = new ScaleTransform(hz < 0 ? -1 : 1, bottom ? 1 : -1);
        if (CornerPath.Stroke != _cornerBrush) { CornerPath.Stroke = _cornerBrush; CornerGlowPath.Stroke = _cornerBrush; }
        DockZone.Width = 150; DockZone.Height = 8; DockZone.HorizontalAlignment = h; DockZone.VerticalAlignment = v; DockZone.Margin = new Thickness(0);
        DockZone2.Width = 8; DockZone2.Height = 150; DockZone2.HorizontalAlignment = h; DockZone2.VerticalAlignment = v;
        UpdateCornerLight();
    }

    /// <summary>The corner light takes the colour of the moment: the song's while music plays, the PC's mood when it isn't comfortable, gold otherwise.
    /// It is bright while the island is away and dims while the island is out.</summary>
    private void UpdateCornerLight()
    {
        if (!CornerOn) return;
        uint argb = _info.IsPlaying ? 0xFF000000u | ((uint)_accent.Color.R << 16) | ((uint)_accent.Color.G << 8) | _accent.Color.B
            : _moodChip is { } m && m.Argb != DeviceMood.Colour(Mood.Comfortable) ? m.Argb : 0xFFC9A45C;
        var c = Color.FromRgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        if (_cornerBrush.Color != c) _cornerBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(c, TimeSpan.FromMilliseconds(_effectsReduced ? 1 : 500)));
        double o = _dockOut ? 0.22 : _info.IsPlaying ? 0.8 : 0.6;
        if (Math.Abs(CornerLight.Opacity - o) > 0.01 && !_cornerPulsing) CornerLight.BeginAnimation(OpacityProperty, new DoubleAnimation(o, TimeSpan.FromMilliseconds(_effectsReduced ? 1 : 300)));
    }

    private bool _cornerPulsing;
    private long _cornerPulseAt;

    /// <summary>With music playing and the island away, the corner light swells with the bass (15 times a second at most).</summary>
    private void PulseCorner()
    {
        if (!CornerOn || _dockOut || !_info.IsPlaying || _effectsReduced) { if (_cornerPulsing) { _cornerPulsing = false; UpdateCornerLight(); } return; }
        long now = Environment.TickCount64;
        if (now - _cornerPulseAt < 66) return;
        _cornerPulseAt = now;
        double o = 0.5 + 0.45 * Math.Min(1, _beat);
        if (!_cornerPulsing) { _cornerPulsing = true; CornerLight.BeginAnimation(OpacityProperty, null); }
        if (Math.Abs(CornerLight.Opacity - o) >= 0.04) CornerLight.Opacity = o;
    }

    /// <summary>The island comes out (open) or goes away. Reduced motion: it just appears and goes.</summary>
    private void SetDock(bool open, bool animate = true, bool force = false)
    {
        if (!AwayMode && !force) return;
        _dockTimer?.Stop();
        if (open) _dockDwell?.Stop();
        bool unfold = CornerOn && !_tucked;
        if (open == _dockOut && Settled(open, unfold)) return;
        _dockOut = open;
        DockStage.Visibility = Visibility.Visible;
        _cornerPulsing = false;
        UpdateTimers();
        UpdateCornerLight();
        if (unfold) Unfold(open, animate); else Slide(open, animate);
    }

    private bool Settled(bool open, bool unfold)
    {
        if (DockSlide.HasAnimatedProperties || DockScale.HasAnimatedProperties) return true;
        return unfold ? Math.Abs(DockScale.ScaleX - (open ? 1 : 0.06)) < 0.001 : (_away.X != 0 ? DockSlide.X : DockSlide.Y) == (open ? 0 : Hidden * (_away.X != 0 ? _away.X : _away.Y));
    }

    private void Slide(bool open, bool animate)
    {
        bool xAxis = _away.X != 0;
        double sign = xAxis ? _away.X : _away.Y, hidden = Hidden * sign;
        var prop = xAxis ? TranslateTransform.XProperty : TranslateTransform.YProperty;
        double to = open ? 0 : hidden, from = xAxis ? DockSlide.X : DockSlide.Y, tab = DockHandle.Opacity;
        // the new motion starts from where the old one is, not from the value under it
        DockSlide.BeginAnimation(TranslateTransform.XProperty, null); DockSlide.BeginAnimation(TranslateTransform.YProperty, null);
        DockSlide.X = xAxis ? from : 0; DockSlide.Y = xAxis ? 0 : from;
        DockScale.BeginAnimation(ScaleTransform.ScaleXProperty, null); DockScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        DockScale.ScaleX = DockScale.ScaleY = 1; DockStage.BeginAnimation(OpacityProperty, null); DockStage.Opacity = 1;
        DockHandle.BeginAnimation(OpacityProperty, null); DockHandle.Opacity = tab;
        if (!animate || _effectsReduced || !IsVisible)
        {
            if (xAxis) DockSlide.X = to; else DockSlide.Y = to;
            DockHandle.Opacity = open ? 0 : 1;
            if (!open) DockStage.Visibility = Visibility.Hidden;
            return;
        }
        double sp = Speed;
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        if (open)
        {
            // it arrives a few units past its place and settles back: a small overshoot, however far it travels
            a.KeyFrames.Add(new EasingDoubleKeyFrame(-9 * sign, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(360 / sp)), new CubicEase { EasingMode = EasingMode.EaseOut }));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(560 / sp)), new SineEase { EasingMode = EasingMode.EaseInOut }));
        }
        else
        {
            // a small step back first, then away
            a.KeyFrames.Add(new EasingDoubleKeyFrame(from - 6 * sign, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110 / sp)), new SineEase { EasingMode = EasingMode.EaseOut }));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(470 / sp)), new CubicEase { EasingMode = EasingMode.EaseIn }));
            a.Completed += (_, _) =>
            {
                if (_dockOut) return;
                DockSlide.BeginAnimation(prop, null);
                if (xAxis) DockSlide.X = hidden; else DockSlide.Y = hidden;
                DockStage.Visibility = Visibility.Hidden;          // out of the window: nothing of it is drawn
            };
        }
        DockSlide.BeginAnimation(prop, a);
        // the tab gives way while the island is in view and comes back as it leaves
        DockHandle.BeginAnimation(OpacityProperty, new DoubleAnimation(tab, open ? 0 : 1, TimeSpan.FromMilliseconds(open ? 160 : 320))
        { BeginTime = TimeSpan.FromMilliseconds(open ? 0 : 260 / sp), EasingFunction = new SineEase() });
    }

    /// <summary>Out of the corner: the island grows from the screen's corner, and folds back into it.</summary>
    private void Unfold(bool open, bool animate)
    {
        const double Small = 0.06;
        double fromS = DockScale.ScaleX, fromO = DockStage.Opacity;
        DockSlide.BeginAnimation(TranslateTransform.XProperty, null); DockSlide.BeginAnimation(TranslateTransform.YProperty, null); DockSlide.X = DockSlide.Y = 0;
        DockScale.BeginAnimation(ScaleTransform.ScaleXProperty, null); DockScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        DockStage.BeginAnimation(OpacityProperty, null);
        DockScale.ScaleX = DockScale.ScaleY = fromS; DockStage.Opacity = fromO;
        if (!animate || _effectsReduced || !IsVisible)
        {
            DockScale.ScaleX = DockScale.ScaleY = open ? 1 : Small; DockStage.Opacity = open ? 1 : 0;
            if (!open) DockStage.Visibility = Visibility.Hidden;
            return;
        }
        double sp = Speed;
        var grow = new DoubleAnimation(fromS, open ? 1 : Small, TimeSpan.FromMilliseconds((open ? 460 : 320) / sp))
        { EasingFunction = open ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.28 } : new CubicEase { EasingMode = EasingMode.EaseIn } };
        if (!open)
            grow.Completed += (_, _) =>
            {
                if (_dockOut) return;
                DockScale.BeginAnimation(ScaleTransform.ScaleXProperty, null); DockScale.BeginAnimation(ScaleTransform.ScaleYProperty, null); DockStage.BeginAnimation(OpacityProperty, null);
                DockScale.ScaleX = DockScale.ScaleY = Small; DockStage.Opacity = 0; DockStage.Visibility = Visibility.Hidden;
            };
        DockScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow); DockScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        DockStage.BeginAnimation(OpacityProperty, new DoubleAnimation(fromO, open ? 1 : 0, TimeSpan.FromMilliseconds(open ? 200 : 260 / sp)));
    }

    /// <summary>The island slides back after a pause, unless something is going on or the mouse is on it.</summary>
    private void DockLater(double seconds = DockRetractAfter)
    {
        if (!AwayMode || !_dockOut) return;
        _dockTimer ??= new DispatcherTimer();
        _dockTimer.Stop();
        _dockTimer.Interval = TimeSpan.FromSeconds(seconds);
        _dockTimer.Tick -= DockTick;
        _dockTimer.Tick += DockTick;
        _dockTimer.Start();
    }

    private void DockTick(object? s, EventArgs e)
    {
        _dockTimer?.Stop();
        if (!AwayMode || !_dockOut) return;
        if (_mode != IslandMode.Compact || _hovering || _peek.Open || Pill.IsMouseOver || DockZone.IsMouseOver || DockZone2.IsMouseOver) return;      // still busy: asked again when it ends
        SetDock(false);
    }

    /// <summary>The mouse on the tab for a moment (not just passing across the screen edge on its way to the next monitor) brings the island out.</summary>
    private void DockDwell(bool on)
    {
        _dockDwell ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        _dockDwell.Stop();
        _dockDwell.Tick -= DockDwellTick;
        if (!on) return;
        _dockDwell.Tick += DockDwellTick;
        _dockDwell.Start();
    }

    private void DockDwellTick(object? s, EventArgs e)
    {
        _dockDwell?.Stop();
        if (AwayMode && !_dockOut) SetDock(true);
    }

    /// <summary>A card, a glance or a goal: the island comes out for as long as it is there.</summary>
    private void DockFollow(IslandMode m)
    {
        if (!AwayMode) return;
        if (m != IslandMode.Compact) SetDock(true);
        else DockLater();
    }

    /// <summary>The tab is a quiet white line; it takes the colour of what is going on behind it (music playing, a match on).</summary>
    private void UpdateDockHandle()
    {
        UpdateCornerLight();
        if (!DockOn && !_tucked) return;
        bool live = _info.IsPlaying || _splitShown;
        var c = live ? _accent.Color : Colors.White;
        byte alpha = (byte)(live ? 0xB4 : 0x66);
        DockB.Color = DockC.Color = Color.FromArgb(alpha, c.R, c.G, c.B);
        DockA.Color = DockD.Color = Color.FromArgb(0, c.R, c.G, c.B);
    }

    // ------------------------------------------------------------------ the sidestep
    private readonly Sidestep _side = new();
    private (int X, int Y) _lastCursor;

    /// <summary>With click-through on, one look at the mouse and the keyboard: did a click go through the resting island onto what is under it?</summary>
    private void SidestepTick(int x, int y, bool over, bool button)
    {
        if (!_s.Sidestep || DockOn || CornerOn)
        {
            if (_side.Tucked) { _side.Reset(); if (_tucked) ReturnFromTuck(); }
            return;
        }
        bool moved = (x, y) != _lastCursor; _lastCursor = (x, y);
        bool typing = !moved && !button && NativeMethods.IdleSeconds() < 0.7;
        bool atRest = _mode == IslandMode.Compact && !_peek.Open && !_hovering && _dockOut && !_tucked;
        bool overIsland = !_tucked && _dockOut && Under(Pill, x, y);
        long window = NativeMethods.GetForegroundWindow().ToInt64();
        switch (_side.Tick(DateTime.UtcNow, atRest, overIsland, button, typing, window))
        {
            case Sidestep.Step.Tuck: TuckAway(); break;
            case Sidestep.Step.Return: ReturnFromTuck(); break;
        }
    }

    private void TuckAway()
    {
        _tucked = true; _tuckedAt = DateTime.UtcNow;
        ConfigureAway();
        SetDock(false);
        Logger.Info(_side.Latched ? "Island stepped aside (the same place again: it stays away)" : "Island stepped aside (a click went through it)");
    }

    private void ReturnFromTuck()
    {
        SetDock(true, true, force: true);
        _tucked = false;
        ConfigureAway();
    }

    /// <summary>Preview (<c>--widget tuck</c>): steps aside for a few seconds, then comes back.</summary>
    public void PreviewTuck()
    {
        TuckAway();
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        t.Tick += (_, _) => { t.Stop(); if (_tucked) ReturnFromTuck(); };
        t.Start();
    }
}
