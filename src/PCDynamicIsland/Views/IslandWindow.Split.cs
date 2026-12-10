using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;

namespace PCDynamicIsland.Views;

/// <summary>
/// Two islands: while music plays, a match gets an island of its own beside the resting one, drawn as a TV score bug, and the pair is
/// centred together. With no music the bug sits inside the island itself. Opening anything melts the two back into one.
/// </summary>
public partial class IslandWindow
{
    private const double SplitGap = 8;

    private ScoreBugData? _bug;
    private Action? _bugClick;
    private bool _splitShown;
    private double _splitShift;
    private string _crestKey = "";
    private readonly TranslateTransform _pillSplit = new();     // everything that belongs to the pill moves with it

    private bool TvOn => _bug != null && _s.TvScore;
    private bool SplitWanted => TvOn && _info.HasSession;

    private void InitSplit()
    {
        Pill.RenderTransform = new TransformGroup { Children = { _pillScale, _pillShift, _pillSplit } };
        Shadow.RenderTransform = new TransformGroup { Children = { ShadowMove, _pillSplit } };
        Halo.RenderTransform = new TransformGroup { Children = { HaloMove, _pillSplit } };
        Ripple.RenderTransform = new TransformGroup { Children = { RippleScale, _pillSplit } };
        DropIcon.RenderTransform = new TransformGroup { Children = { DropScale, DropMove, _pillSplit } };
        Bubble.RenderTransform = new TransformGroup { Children = { BubbleScale, BubbleMove, _pillSplit } };
        MatchIsland.RenderTransform = new TransformGroup { Children = { MatchScale, MatchMove, _pillSplit } };
        MatchIsland.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            try { _bugClick?.Invoke(); } catch (Exception ex) { Logger.Error("Match island click failed", ex); }
        };
        MatchIsland.SizeChanged += (_, _) => { PlaceSplit(); PlaceBubble(); };
        ClockTab.RenderTransform = new TransformGroup { Children = { ClockMove, _pillShift, _pillSplit } };
        LayoutUpdated += (_, _) => PlaceClock();
    }

    /// <summary>The match clock rides on its island: on top when the island sits low on the screen, underneath when it sits high.</summary>
    private void PlaceClock()
    {
        FrameworkElement? bug = _mode != IslandMode.Compact || _morphing || !IsVisible || !TvOn || !ClockTab.HasClock ? null
            : _splitShown ? MatchBug : PillBug.Visibility == Visibility.Visible ? PillBug : null;
        if (bug == null || bug.ActualWidth <= 0)
        {
            if (ClockTab.Visibility != Visibility.Collapsed) ClockTab.Visibility = Visibility.Collapsed;
            return;
        }
        if (ClockTab.Visibility != Visibility.Visible) ClockTab.Visibility = Visibility.Visible;
        FrameworkElement island = _splitShown ? MatchIsland : Pill;
        var at = VisualTreeHelper.GetOffset(island);          // where it is laid out; the slides come along through the shared transforms
        double centre = at.X + (_splitShown ? MatchMove.X : 0) + bug.TranslatePoint(new Point(bug.ActualWidth / 2, 0), island).X;
        double w = ClockTab.ActualWidth > 0 ? ClockTab.ActualWidth : ClockTab.DesiredSize.Width;
        double x = Math.Round(centre - w / 2), y = IslandPlacement.IsBottom(_s.EffectivePosition) ? at.Y - MatchClockTab.TabHeight + 4 : at.Y + island.ActualHeight - 4;
        if (Math.Abs(ClockMove.X - x) > 0.1) ClockMove.X = x;
        if (Math.Abs(ClockMove.Y - y) > 0.1) ClockMove.Y = y;
    }

    /// <summary>The match the resting island shows as a score bug; null when there is none.</summary>
    public void SetScoreBug(ScoreBugData? bug, Action? click)
    {
        _bugClick = click;
        if (Equals(bug, _bug)) return;
        _bug = bug;
        bool animate = !_effectsReduced && IsVisible;
        PillBug.Show(bug, animate);
        MatchBug.Show(bug, animate);
        ClockTab.Show(bug);
        LoadCrests(bug);
        RefreshChips();
        UpdateIdleVisibility();
    }

    private async void LoadCrests(ScoreBugData? d)
    {
        if (d == null) return;
        string key = d.HomeId + "|" + d.AwayId;
        _crestKey = key;
        try
        {
            var home = await FootballImages.LogoAsync(d.HomeId);
            var away = await FootballImages.LogoAsync(d.AwayId);
            if (_crestKey != key) return;
            PillBug.SetCrests(home, away);
            MatchBug.SetCrests(home, away);
        }
        catch (Exception ex) { Logger.Info("Score bug crests failed: " + ex.GetType().Name); }
    }

    /// <summary>The second island wears what the resting pill wears (marble shows another part of the slab, so they don't look copied).</summary>
    private void DressMatchIsland()
    {
        MatchIsland.Background = ReferenceEquals(Pill.Background, MarbleFinish.Body) ? MarbleFinish.BodyBeside
            : ReferenceEquals(Pill.Background, MarbleFinish.WarmBody) ? MarbleFinish.WarmBodyBeside : Pill.Background;
        MatchIsland.BorderBrush = Pill.BorderBrush;
        MatchIsland.BorderThickness = Pill.BorderThickness;
    }

    private void UpdateSplit()
    {
        // after a card closes, the second island waits until the pill is small again, so the pair never spills off the window
        bool show = SplitWanted && _mode == IslandMode.Compact && IsVisible && Pill.ActualWidth <= CompactSize().Width + 60;
        if (show) MatchIsland.Height = CompactSize().Height;
        if (show == _splitShown) { if (show) PlaceSplit(); return; }
        _splitShown = show;
        if (show)
        {
            MatchIsland.Visibility = Visibility.Visible;
            DressMatchIsland();
            MatchIsland.UpdateLayout();
            MatchIsland.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220 / Speed)));
            var d = TimeSpan.FromMilliseconds((_effectsReduced ? 1 : 520) / Speed);
            var back = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 };
            MatchScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.45, 1, d) { EasingFunction = back });
            MatchScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.65, 1, d) { EasingFunction = back });
        }
        else
        {
            var d = TimeSpan.FromMilliseconds(200 / Speed);
            var fade = new DoubleAnimation(0, d);
            fade.Completed += (_, _) => { if (!_splitShown) MatchIsland.Visibility = Visibility.Collapsed; };
            MatchScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.55, d));
            MatchIsland.BeginAnimation(OpacityProperty, fade);
        }
        _idleOpacityKey = double.NaN;
        UpdateIdleVisibility();
        PlaceSplit();
        UpdateBubbleVisibility();
        PlaceBubble();
        PlaceClock();
    }

    /// <summary>Puts the second island beside the pill and slides the pill over, so the two (and a bubble) sit centred together.</summary>
    private void PlaceSplit()
    {
        int hz = IslandPlacement.Horizontal(_s.EffectivePosition);
        double pw = Pill.ActualWidth > 0 ? Pill.ActualWidth : Pill.Width, w = MatchIsland.ActualWidth;
        double bubble = _bubbleShown && Bubble.ActualWidth > 0 ? Bubble.ActualWidth + SplitGap : 0;
        double shift = _splitShown && hz == 0 ? -(SplitGap + w + bubble) / 2 : 0;
        if (Math.Abs(shift - _splitShift) > 0.5)
        {
            _splitShift = shift;
            _pillSplit.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(shift, TimeSpan.FromMilliseconds((_effectsReduced ? 1 : 360) / Speed)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        if (!_splitShown) return;
        MatchIsland.HorizontalAlignment = Pill.HorizontalAlignment; MatchIsland.VerticalAlignment = Pill.VerticalAlignment; MatchIsland.Margin = Pill.Margin;
        MatchIsland.RenderTransformOrigin = new Point(hz > 0 ? 1 : 0, 0.5);
        MatchMove.X = hz > 0 ? -(pw + SplitGap) : hz < 0 ? pw + SplitGap : pw / 2 + SplitGap + w / 2;
        double r = MatchIsland.Height / 2;
        MatchIsland.CornerRadius = Docked ? new CornerRadius(0, 0, r, r) : new CornerRadius(r);
        MatchShade.RadiusX = MatchShade.RadiusY = r;
    }
}
