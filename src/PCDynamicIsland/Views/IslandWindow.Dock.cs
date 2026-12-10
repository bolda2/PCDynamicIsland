using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// Right-edge dock (a setting): the island is stuck to the right edge of the screen as a slim tab. A goal, a notification, a volume change
/// or the mouse resting on the tab slides the island out; a moment after it is done, it slides back. The window stays flush with the edge of
/// the screen (it is cut there), so nothing ever shows on the monitor next to it, and while the island is away nothing in it is drawn.
/// </summary>
public partial class IslandWindow
{
    /// <summary>How far the stage moves to be fully out of the window (layout units: the window is CanvasW wide, plus room for the shadow).</summary>
    private const double DockHidden = CanvasW + 40;
    private const double DockRetractAfter = 1.3;

    private bool _dockOut = true;                  // the island is in view
    private DispatcherTimer? _dockTimer, _dockDwell;

    private bool DockOn => _s.EdgeDock;
    private bool DockRetracted => DockOn && !_dockOut;

    /// <summary>Puts the dock on or off, and the island where it belongs right now.</summary>
    private void ApplyDock()
    {
        bool on = DockOn;
        DockHandle.Visibility = DockZone.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on)
        {
            _dockTimer?.Stop(); _dockDwell?.Stop();
            DockSlide.BeginAnimation(TranslateTransform.XProperty, null); DockSlide.X = 0;
            DockHandle.BeginAnimation(OpacityProperty, null); DockHandle.Opacity = 0;
            DockStage.Visibility = Visibility.Visible;
            _dockOut = true;
            UpdateTimers();
            return;
        }
        if (DockZone.Tag == null)
        {
            DockZone.Tag = "wired";
            DockZone.MouseEnter += (_, _) => DockDwell(true);
            DockZone.MouseLeave += (_, _) => { DockDwell(false); if (_dockOut && _mode == IslandMode.Compact && !Pill.IsMouseOver) DockLater(0.9); };
            Pill.MouseEnter += (_, _) => _dockTimer?.Stop();
            Pill.MouseLeave += (_, _) => { if (DockOn && _mode == IslandMode.Compact) DockLater(0.9); };
        }
        SetDock(_mode != IslandMode.Compact || _hovering || _peek.Open, animate: false);
        UpdateDockHandle();
    }

    /// <summary>Slides the island out (open) or back to the edge. Reduced motion: it just appears and goes.</summary>
    private void SetDock(bool open, bool animate = true)
    {
        if (!DockOn) return;
        _dockTimer?.Stop();
        if (open) _dockDwell?.Stop();
        if (open == _dockOut && (DockSlide.HasAnimatedProperties || DockSlide.X == (open ? 0 : DockHidden))) return;
        _dockOut = open;
        double to = open ? 0 : DockHidden, from = DockSlide.X, tab = DockHandle.Opacity;
        DockStage.Visibility = Visibility.Visible;
        // the new motion starts from where the old one is, not from the value under it
        DockSlide.BeginAnimation(TranslateTransform.XProperty, null); DockSlide.X = from;
        DockHandle.BeginAnimation(OpacityProperty, null); DockHandle.Opacity = tab;
        UpdateTimers();
        if (!animate || _effectsReduced || !IsVisible)
        {
            DockSlide.X = to; DockHandle.Opacity = open ? 0 : 1;
            if (!open) DockStage.Visibility = Visibility.Hidden;
            return;
        }
        double sp = Speed;
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        if (open)
        {
            // it arrives a few units past its place and settles back: a small overshoot, however far it travels
            a.KeyFrames.Add(new EasingDoubleKeyFrame(-9, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(360 / sp)), new CubicEase { EasingMode = EasingMode.EaseOut }));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(560 / sp)), new SineEase { EasingMode = EasingMode.EaseInOut }));
        }
        else
        {
            // a small step back first, then away
            a.KeyFrames.Add(new EasingDoubleKeyFrame(from - 6, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110 / sp)), new SineEase { EasingMode = EasingMode.EaseOut }));
            var go = new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(470 / sp)), new CubicEase { EasingMode = EasingMode.EaseIn });
            a.KeyFrames.Add(go);
            a.Completed += (_, _) =>
            {
                if (_dockOut) return;
                DockSlide.BeginAnimation(TranslateTransform.XProperty, null); DockSlide.X = DockHidden;
                DockStage.Visibility = Visibility.Hidden;          // out of the window: nothing of it is drawn
            };
        }
        DockSlide.BeginAnimation(TranslateTransform.XProperty, a);
        // the tab gives way while the island is in view and comes back as it leaves
        DockHandle.BeginAnimation(OpacityProperty, new DoubleAnimation(tab, open ? 0 : 1, TimeSpan.FromMilliseconds(open ? 160 : 320))
        { BeginTime = TimeSpan.FromMilliseconds(open ? 0 : 260 / sp), EasingFunction = new SineEase() });
    }

    /// <summary>The island slides back after a pause, unless something is going on or the mouse is on it.</summary>
    private void DockLater(double seconds = DockRetractAfter)
    {
        if (!DockOn || !_dockOut) return;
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
        if (!DockOn || !_dockOut) return;
        if (_mode != IslandMode.Compact || _hovering || _peek.Open || Pill.IsMouseOver || DockZone.IsMouseOver) return;      // still busy: asked again when it ends
        SetDock(false);
    }

    /// <summary>The mouse on the tab for a moment (not just passing across the screen edge on its way to the next monitor) slides the island out.</summary>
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
        if (DockOn && !_dockOut) SetDock(true);
    }

    /// <summary>A card, a glance or a goal: the island comes out for as long as it is there.</summary>
    private void DockFollow(IslandMode m)
    {
        if (!DockOn) return;
        if (m != IslandMode.Compact) SetDock(true);
        else DockLater();
    }

    /// <summary>The tab is a quiet white line; it takes the colour of what is going on behind it (music playing, a match on).</summary>
    private void UpdateDockHandle()
    {
        if (!DockOn) return;
        bool live = _info.IsPlaying || _splitShown;
        var c = live ? _accent.Color : Colors.White;
        byte alpha = (byte)(live ? 0xB4 : 0x66);
        DockB.Color = DockC.Color = Color.FromArgb(alpha, c.R, c.G, c.B);
        DockA.Color = DockD.Color = Color.FromArgb(0, c.R, c.G, c.B);
    }
}
