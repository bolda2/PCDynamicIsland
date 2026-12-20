using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// One card turns into the next, so it reads as the same island reshaping itself: the icon travels from where it was to where it is
/// going (the old picture in it fading into the new one), the old words leave upward and the new ones come up from below. Without it
/// the old card faded out and the new one faded in.
/// </summary>
public sealed partial class IslandWindow
{
    /// <summary>What was on the card that is leaving: where its icon stood (from the island's top centre), and pictures of the icon and of the rest.</summary>
    private sealed record OldCard(Rect Tile, ImageSource? Icon, ImageSource Words, Size Size);

    private bool _cardMorphing;      // the new card is being set up for a morph: no cross-fade and no arrival of its own
    private string _shownKey = "";
    private int _morphRun;

    private static readonly IEasingFunction Travel = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.22 };
    private static readonly IEasingFunction Away = new CubicEase { EasingMode = EasingMode.EaseIn };
    private static readonly IEasingFunction Arrive = new QuinticEase { EasingMode = EasingMode.EaseOut };

    /// <summary>The icon of the card on show; null when it has none (a card drawn whole: a match, the check-up, the garden).</summary>
    private FrameworkElement? CurrentTile() => _mode switch
    {
        IslandMode.Notice => NoticeTile,
        IslandMode.Widget when WidgetContent.Visibility == Visibility.Visible && WidgetTile.Visibility == Visibility.Visible => WidgetTile,
        _ => null,
    };

    /// <summary>Will this request be an ordinary card (not the little glance shape, not a match or a live board that has its own arrival)?</summary>
    private bool BecomesCard(IslandRequest r)
    {
        if (_s.MorphingUI && (r.Shape != IslandShape.Auto || r.Kind == IslandKind.Device)) return false;
        if (r.Match != null || r.Voice != null || r.Summary != null) return false;
        return r.Kind is IslandKind.Notification or IslandKind.Device or IslandKind.Battery or IslandKind.Network or IslandKind.Weather
            or IslandKind.Clipboard or IslandKind.Focus or IslandKind.SystemStats or IslandKind.History or IslandKind.GpuStats or IslandKind.Brightness
            or IslandKind.Launcher or IslandKind.Update or IslandKind.MouseBattery or IslandKind.HeadsetBattery or IslandKind.Calendar
            or IslandKind.Shelf or IslandKind.Timer or IslandKind.Thermal or IslandKind.Discord or IslandKind.Summary;
    }

    /// <summary>Takes the pictures of the card on show before it changes. Null: this is not one card becoming another, so the usual arrival plays.</summary>
    private OldCard? CaptureCard(IslandRequest r)
    {
        if (!MotionOn || !IsVisible || _mode is not (IslandMode.Notice or IslandMode.Widget) || r.Key == _shownKey || !BecomesCard(r)) return null;
        var panel = _panels[_mode];
        if (!panel.IsVisible || panel.Opacity < 0.9 || panel.ActualWidth < 1 || panel.ActualHeight < 1) return null;
        if (_mode == IslandMode.Widget && r.Key == _widgetReq?.Key) return null;      // the same card again (a live one re-presented)
        var tile = CurrentTile();
        try
        {
            var at = Rect.Empty; ImageSource? icon = null;
            if (tile != null && tile.ActualWidth > 0)
            {
                tile.BeginAnimation(OpacityProperty, null); tile.Opacity = 1;
                at = FromTopCentre(tile);
                icon = Picture(tile);
                tile.Opacity = 0;                    // the icon travels on its own: the picture of the words leaves without it
            }
            var words = Picture(panel);
            if (tile != null) tile.Opacity = 1;
            var size = new Size(panel.ActualWidth * CardK, panel.ActualHeight * CardK);
            _swapToken++;                            // a swap that was still waiting is overtaken
            return new OldCard(at, icon, words, size);
        }
        catch (Exception ex)
        {
            Logger.Error("Card morph: picture failed", ex);
            if (tile != null) tile.Opacity = 1;
            return null;
        }
    }

    /// <summary>The new card is in place: the icon sets off from the old one's spot, the old words leave, the new ones arrive.</summary>
    private void MorphCard(OldCard old)
    {
        if (_mode is not (IslandMode.Notice or IslandMode.Widget)) return;
        int run = ++_morphRun;
        var panel = _panels[_mode];
        panel.BeginAnimation(OpacityProperty, null);
        panel.Opacity = 1;
        double speed = Speed;
        TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms / speed);

        // the old words: up and away
        var lift = new TranslateTransform();
        CardGhost.Source = old.Words; CardGhost.Width = old.Size.Width; CardGhost.Height = old.Size.Height;
        CardGhost.RenderTransform = lift; CardGhost.Visibility = Visibility.Visible;
        lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -14, Ms(150)) { EasingFunction = Away });
        var gone = new DoubleAnimation(1, 0, Ms(110)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };      // quick: the new words are on their way
        gone.Completed += (_, _) => { if (run == _morphRun) { CardGhost.Visibility = Visibility.Collapsed; CardGhost.Source = null; } };
        CardGhost.BeginAnimation(OpacityProperty, gone);

        panel.UpdateLayout();                        // the new card's places
        var tile = CurrentTile();
        var to = tile != null && tile.ActualWidth > 0 ? FromTopCentre(tile) : Rect.Empty;
        if (tile != null)
        {
            tile.BeginAnimation(OpacityProperty, null); tile.Opacity = 1;
            if (!old.Tile.IsEmpty && !to.IsEmpty)
            {
                // the same icon, moving: it starts exactly over the old one
                double k = Math.Max(0.1, CardK);
                var grow = new ScaleTransform(old.Tile.Width / to.Width, old.Tile.Height / to.Height);
                var move = new TranslateTransform((old.Tile.X - to.X) / k, (old.Tile.Y - to.Y) / k);
                tile.RenderTransformOrigin = new Point(0, 0);
                tile.RenderTransform = new TransformGroup { Children = { grow, move } };
                var time = Ms(440);
                grow.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(grow.ScaleX, 1, time) { EasingFunction = Travel });
                grow.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(grow.ScaleY, 1, time) { EasingFunction = Travel });
                move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(move.X, 0, time) { EasingFunction = Travel });
                move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(move.Y, 0, time) { EasingFunction = Travel });
            }
            else Rise(tile, 0, 0);
        }

        if (old.Icon != null && !old.Tile.IsEmpty)
        {
            // the old picture rides along on the same path and dissolves into the new one
            var place = new TranslateTransform(old.Tile.X + old.Tile.Width / 2, old.Tile.Y);
            var size = new ScaleTransform(1, 1);
            TileGhost.Source = old.Icon; TileGhost.Width = old.Tile.Width; TileGhost.Height = old.Tile.Height;
            TileGhost.RenderTransform = new TransformGroup { Children = { size, place } };
            TileGhost.Visibility = Visibility.Visible;
            if (!to.IsEmpty)
            {
                var time = Ms(440);
                size.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, to.Width / old.Tile.Width, time) { EasingFunction = Travel });
                size.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, to.Height / old.Tile.Height, time) { EasingFunction = Travel });
                place.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(place.X, to.X + old.Tile.Width / 2, time) { EasingFunction = Travel });
                place.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(place.Y, to.Y, time) { EasingFunction = Travel });
            }
            var fade = new DoubleAnimation(1, 0, Ms(to.IsEmpty ? 150 : 240)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut } };
            fade.Completed += (_, _) => { if (run == _morphRun) { TileGhost.Visibility = Visibility.Collapsed; TileGhost.Source = null; } };
            TileGhost.BeginAnimation(OpacityProperty, fade);
        }
        else TileGhost.Visibility = Visibility.Collapsed;

        // the new words: up from below, one after another
        int i = 0;
        foreach (var part in CardWords())
            if (part.Visibility == Visibility.Visible) Rise(part, 16, i++);
    }

    /// <summary>Everything on the new card except its icon, in the order the eye reads it.</summary>
    private UIElement[] CardWords() => _mode == IslandMode.Notice
        ? new UIElement[] { (UIElement)NoticeTitle.Parent, NoticeMsg, NoticeChip }
        : WidgetContent.Visibility == Visibility.Visible
            ? new UIElement[] { WidgetTitle.Visibility == Visibility.Visible ? WidgetTitle : WidgetDual, WidgetSub, WidgetBtn1, WidgetBtn2, WidgetBody, WidgetBarHost, NetSparkHost, RainMapView, CannonArt }
            : new UIElement[] { CheckHost, ArtHost };

    private void Rise(UIElement e, double from, int order)
    {
        var begin = TimeSpan.FromMilliseconds((100 + order * 28) / Speed);
        var move = new TranslateTransform(0, from);
        e.RenderTransform = move;
        e.BeginAnimation(OpacityProperty, null);
        e.Opacity = 0;
        e.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260 / Speed)) { BeginTime = begin, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        if (from != 0) move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(420 / Speed)) { BeginTime = begin, EasingFunction = Arrive });
    }

    /// <summary>Where an element stands, measured from the island's top centre: that stays true while the island is still changing width.</summary>
    private Rect FromTopCentre(FrameworkElement e)
    {
        var box = e.TransformToVisual(Layers).TransformBounds(new Rect(e.RenderSize));
        box.X -= Layers.ActualWidth / 2;
        return box;
    }

    /// <summary>A still picture of an element as it looks now.</summary>
    private ImageSource Picture(FrameworkElement e)
    {
        double w = e.ActualWidth, h = e.ActualHeight, dpi = Math.Clamp(VisualTreeHelper.GetDpi(this).DpiScaleX * CardK, 1, 3);
        // A VisualBrush maps what the element draws (its bounding box), wherever the element stands in its parent: paint it back over that
        // same box, one to one, and the picture lines up with the element itself.
        var drawn = VisualTreeHelper.GetDescendantBounds(e);
        drawn.Union(VisualTreeHelper.GetContentBounds(e));
        var drawing = new DrawingVisual();
        if (!drawn.IsEmpty)
            using (var dc = drawing.RenderOpen())
                dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, drawn);
        var picture = new RenderTargetBitmap((int)Math.Ceiling(w * dpi), (int)Math.Ceiling(h * dpi), 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
        picture.Render(drawing);
        picture.Freeze();
        return picture;
    }
}
