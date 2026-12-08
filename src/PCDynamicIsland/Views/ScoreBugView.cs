using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The resting island's TV score bug: each side's colour washing in from its end, crest and tag, the score in a dark box rimmed in
/// gold, and the minute (or HT) after it. It is as wide as its text needs; when a side scores, its colour flashes behind the box.
/// </summary>
public sealed class ScoreBugView : FrameworkElement
{
    private const double Edge = 3, Gap = 5, Inner = 7, MinBox = 46;

    private ScoreBugData? _d;
    private ImageSource? _home, _away;
    private uint _flash;

    private static readonly Typeface Bold = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
        Number = new(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Brush Ivory = Solid(0xFFF8F5EE), Shadow = Solid(0xC0000000), BoxFill = Solid(0xEE0A0A0E), Amber = Solid(0xFFFFC94A),
        AmberBack = Solid(0x30FFC94A), Coral = Solid(0xFFFF7A68), CoralBack = Solid(0x2CFF7A68), Grey = Solid(0xFFB9B9C2), GreyBack = Solid(0x24FFFFFF);
    private static readonly Pen BoxEdge = FrozenPen(Solid(0x8CE5BE62), 1);

    /// <summary>1 right after a goal, easing to 0: the flash behind the score and the little swell of the numbers.</summary>
    public static readonly DependencyProperty PopProperty = DependencyProperty.Register(nameof(Pop), typeof(double), typeof(ScoreBugView),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Pop { get => (double)GetValue(PopProperty); set => SetValue(PopProperty, value); }

    public void Show(ScoreBugData? data, bool animate)
    {
        var before = _d;
        _d = data;
        if (data == null || before == null || before.MatchId != data.MatchId) { _home = _away = null; BeginAnimation(PopProperty, null); }
        if (animate && data != null && data.Scored(before) is var side && side != 0)
        {
            _flash = side > 0 ? data.HomeArgb : data.AwayArgb;
            BeginAnimation(PopProperty, new DoubleAnimation(1, 0, TimeSpan.FromSeconds(2.2)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } });
        }
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void SetCrests(ImageSource? home, ImageSource? away)
    {
        _home = home; _away = away;
        InvalidateVisual();
    }

    private sealed record Parts(FormattedText Home, FormattedText Away, FormattedText Middle, FormattedText? Status, double Crest, double Side, double Box, double Chip);

    private Parts Measure(ScoreBugData d, double h)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText T(string s, Typeface face, double size, Brush b) =>
            new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, b, null, TextFormattingMode.Display, dpi);
        double tag = h >= 30 ? 12.5 : 11.5;
        var home = T(d.HomeTag, Bold, tag, Ivory);
        var away = T(d.AwayTag, Bold, tag, Ivory);
        bool score = d.HomeScore >= 0;
        var middle = T(d.Middle, Number, score ? (h >= 30 ? 17 : 15) : 12.5, score && StatFormat.Gold ? StatFormat.GoldBrush : Ivory);
        var status = d.Status.Length == 0 ? null : T(d.Status, Bold, 9.5, d.Status == "HT" ? Amber : d.Status == "FT" ? Grey : Coral);
        double crest = Math.Clamp(h - 8, 14, 21);
        double side = Edge + crest + Gap + Math.Ceiling(Math.Max(home.WidthIncludingTrailingWhitespace, away.WidthIncludingTrailingWhitespace)) + Inner;
        double box = Math.Max(MinBox, Math.Ceiling(middle.WidthIncludingTrailingWhitespace) + 16);
        double chip = status == null ? 0 : Math.Ceiling(status.WidthIncludingTrailingWhitespace) + 10 + Gap;
        return new Parts(home, away, middle, status, crest, side, box, chip);
    }

    protected override Size MeasureOverride(Size available)
    {
        double h = double.IsInfinity(available.Height) ? 26 : available.Height;
        if (_d == null) return new Size(0, h);
        var p = Measure(_d, h);
        return new Size(p.Side * 2 + p.Box + p.Chip, h);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_d is not { } d) return;
        double h = ActualHeight, cy = h / 2;
        if (h <= 0) return;
        var p = Measure(d, h);
        double w = p.Side * 2 + p.Box;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w + p.Chip, h));      // the whole bug takes clicks

        double pop = Pop;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), h / 2, h / 2));
        Wash(dc, new Rect(0, 0, p.Side + 8, h), d.HomeArgb, true);
        Wash(dc, new Rect(w - p.Side - 8, 0, p.Side + 8, h), d.AwayArgb, false);
        // a goal: the whole bug floods with the scorer's colour and settles back
        if (pop > 0.01) dc.DrawRectangle(Solid(((uint)(pop * 0x90) << 24) | (Seen(_flash) & 0x00FFFFFF)), null, new Rect(0, 0, w, h));
        dc.Pop();

        Crest(dc, new Point(Edge + p.Crest / 2, cy), p.Crest, _home, d.HomeArgb, d.HomeTag);
        Lettering(dc, p.Home, Edge + p.Crest + Gap, cy);
        Crest(dc, new Point(w - Edge - p.Crest / 2, cy), p.Crest, _away, d.AwayArgb, d.AwayTag);
        Lettering(dc, p.Away, w - Edge - p.Crest - Gap - p.Away.WidthIncludingTrailingWhitespace, cy);

        var box = new Rect(p.Side, 1, p.Box, h - 2);
        double radius = Math.Min(9, box.Height / 2);
        dc.DrawRoundedRectangle(BoxFill, pop > 0.05 ? FrozenPen(Solid(Seen(_flash)), 1 + pop) : BoxEdge, box, radius, radius);
        double swell = 1 + 0.22 * pop, mx = box.X + box.Width / 2;
        dc.PushTransform(new ScaleTransform(swell, swell, mx, cy));
        dc.DrawText(p.Middle, new Point(mx - p.Middle.WidthIncludingTrailingWhitespace / 2, cy - p.Middle.Height / 2));
        dc.Pop();

        if (p.Status is { } s)
        {
            var chip = new Rect(w + Gap, cy - 8, p.Chip - Gap, 16);
            dc.DrawRoundedRectangle(d.Status == "HT" ? AmberBack : d.Status == "FT" ? GreyBack : CoralBack, null, chip, 8, 8);
            dc.DrawText(s, new Point(chip.X + 5, cy - s.Height / 2));
        }
    }

    /// <summary>A kit colour that still shows on black (a near-black kit is lifted).</summary>
    private static uint Seen(uint c)
    {
        double lum = (0.2126 * ((c >> 16) & 0xFF) + 0.7152 * ((c >> 8) & 0xFF) + 0.0722 * (c & 0xFF)) / 255;
        if (lum >= 0.16) return c | 0xFF000000;
        uint Lift(int s) => (uint)(((c >> s) & 0xFF) + (255 - ((c >> s) & 0xFF)) * 0.4);
        return 0xFF000000 | (Lift(16) << 16) | (Lift(8) << 8) | Lift(0);
    }

    /// <summary>The team's colour fading in from its end of the bug; pale kits wash more lightly so the white tag stays readable.</summary>
    private static void Wash(DrawingContext dc, Rect r, uint argb, bool fromLeft)
    {
        uint c = Seen(argb);
        byte strength = MatchViewLayout.DarkText(c) ? (byte)0x6A : (byte)0xB8;
        var full = Color.FromArgb(strength, (byte)(c >> 16), (byte)(c >> 8), (byte)c);
        var none = Color.FromArgb(0, full.R, full.G, full.B);
        var brush = new LinearGradientBrush(fromLeft ? full : none, fromLeft ? none : full, 0);
        brush.Freeze();
        dc.DrawRectangle(brush, null, r);
    }

    private static void Lettering(DrawingContext dc, FormattedText text, double x, double cy)
    {
        // a soft dark twin a pixel below keeps the letters crisp on any kit colour
        var shade = text.BuildGeometry(new Point(x, cy - text.Height / 2 + 1));
        dc.DrawGeometry(Shadow, null, shade);
        dc.DrawText(text, new Point(x, cy - text.Height / 2));
    }

    private static void Crest(DrawingContext dc, Point c, double size, ImageSource? image, uint argb, string tag)
    {
        if (image != null && image.Width > 0 && image.Height > 0)
        {
            double k = Math.Min(size / image.Width, size / image.Height);
            dc.DrawImage(image, new Rect(c.X - image.Width * k / 2, c.Y - image.Height * k / 2, image.Width * k, image.Height * k));
            return;
        }
        dc.DrawEllipse(Solid(Seen(argb)), FrozenPen(Solid(0x40FFFFFF), 1), c, size / 2 - 1, size / 2 - 1);
    }

    private static Brush Solid(uint c)
    {
        var b = new SolidColorBrush(Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c));
        b.Freeze();
        return b;
    }

    private static Pen FrozenPen(Brush b, double width) { var p = new Pen(b, width); p.Freeze(); return p; }
}
