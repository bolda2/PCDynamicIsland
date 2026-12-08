using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The resting island's TV score bug: slanted panels in each side's colour with the crests on white discs, the score in two gold tiles
/// underlined in the team colours, and a broadcast clock: an ivory block with the minute in big figures, its mark blinking red while the
/// match is on, a thin line for how far through it is, and the added time on a red board beside it. A goal sweeps the scorer's name
/// across in their colour; when the live ticker moves on to another match, it slides in.
/// </summary>
public sealed class ScoreBugView : FrameworkElement
{
    private const double Edge = 4, Gap = 5, Slant = 8, TileGap = 8, DialGap = 6;

    private ScoreBugData? _d;
    private ImageSource? _home, _away;
    private uint _flash;
    private int _bannerSide;
    private bool _lit = true, _motion = true;
    private readonly DispatcherTimer _blink = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1000) };

    private static readonly Typeface Bold = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
        Number = new(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Brush Ivory = Solid(0xFFF8F5EE), Shade = Solid(0xC0000000), TileFill = Solid(0xF20A0A0E), CardRed = Solid(0xFFE5342C),
        Disc = Solid(0xFFF4F5F8), DiscShadow = Solid(0x66000000), Ink = Solid(0xFF17171C), MarkRed = Solid(0xFFD7263D), MarkFaint = Solid(0x40D7263D),
        ClockFace = Down(0xFFFFFDF8, 0xFFE8E1D1), ClockBreak = Down(0xFFFFD46A, 0xFFF3AE2B), ClockDone = Down(0xFF4A4B57, 0xFF2D2E37),
        Board = Down(0xFFEE4547, 0xFFB30F20), LineBack = Solid(0x2417171C), LineTick = Solid(0x5017171C);
    private static readonly Pen TileEdge = FrozenPen(Solid(0x80E5BE62), 1), DashPen = FrozenPen(Solid(0xB0E5BE62), 1.6);

    /// <summary>1 right after a goal, easing to 0: the flood of the scorer's colour and the swell of their number.</summary>
    public static readonly DependencyProperty PopProperty = Register(nameof(Pop), 0);
    /// <summary>The goal banner: 0 away, 1 across the bug.</summary>
    public static readonly DependencyProperty BannerProperty = Register(nameof(Banner), 0);
    /// <summary>A new match sliding in: 0 below and invisible, 1 in place.</summary>
    public static readonly DependencyProperty EnterProperty = Register(nameof(Enter), 1);
    public double Pop { get => (double)GetValue(PopProperty); set => SetValue(PopProperty, value); }
    public double Banner { get => (double)GetValue(BannerProperty); set => SetValue(BannerProperty, value); }
    public double Enter { get => (double)GetValue(EnterProperty); set => SetValue(EnterProperty, value); }

    private static DependencyProperty Register(string name, double start) =>
        DependencyProperty.Register(name, typeof(double), typeof(ScoreBugView), new FrameworkPropertyMetadata(start, FrameworkPropertyMetadataOptions.AffectsRender));

    public ScoreBugView()
    {
        _blink.Tick += (_, _) => { _lit = !_lit; InvalidateVisual(); };
        IsVisibleChanged += (_, _) => UpdateBlink();
        Unloaded += (_, _) => _blink.Stop();
    }

    /// <summary>Whether the live dot may blink (off while effects are reduced).</summary>
    public bool Motion
    {
        get => _motion;
        set { if (_motion == value) return; _motion = value; UpdateBlink(); }
    }

    private void UpdateBlink()
    {
        bool on = _motion && IsVisible && _d is { InPlay: true } && _d.Status is not "HT" and not "PEN";
        if (on == _blink.IsEnabled) return;
        if (on) _blink.Start(); else { _blink.Stop(); _lit = true; InvalidateVisual(); }
    }

    public void Show(ScoreBugData? data, bool animate)
    {
        var before = _d;
        _d = data;
        bool other = data == null || before == null || before.MatchId != data.MatchId;
        if (other)
        {
            _home = _away = null;
            BeginAnimation(PopProperty, null);
            BeginAnimation(BannerProperty, null);
            if (animate && data != null && before != null)
                BeginAnimation(EnterProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(340)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        else if (animate && data!.Scored(before) is var side && side != 0)
        {
            _flash = side > 0 ? data.HomeArgb : data.AwayArgb;
            _bannerSide = side;
            var flood = new DoubleAnimation(1, 0, TimeSpan.FromSeconds(2.4)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
            Timeline.SetDesiredFrameRate(flood, 30);
            BeginAnimation(PopProperty, flood);
            var sweep = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(900) };
            sweep.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380)), new CubicEase { EasingMode = EasingMode.EaseOut }));
            sweep.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(5200))));
            sweep.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(5600)), new CubicEase { EasingMode = EasingMode.EaseIn }));
            Timeline.SetDesiredFrameRate(sweep, 30);
            BeginAnimation(BannerProperty, sweep);
        }
        UpdateBlink();
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void SetCrests(ImageSource? home, ImageSource? away)
    {
        _home = home; _away = away;
        InvalidateVisual();
    }

    // ------------------------------------------------------------------ layout
    private (ScoreBugData? Data, double Height, Parts? Parts) _layout;

    private Parts Layout(ScoreBugData d, double h)
    {
        if (_layout.Parts is { } cached && ReferenceEquals(_layout.Data, d) && _layout.Height == h) return cached;
        var p = Measure(d, h);
        double cy = h / 2, ax = p.Bug - Edge - p.Crest - Gap - p.Away.WidthIncludingTrailingWhitespace;
        p = p with
        {
            HomeX = Edge + p.Crest + Gap, AwayX = ax,
            HomeShade = p.Home.BuildGeometry(new Point(Edge + p.Crest + Gap, cy - p.Home.Height / 2 + 1)),
            AwayShade = p.Away.BuildGeometry(new Point(ax, cy - p.Away.Height / 2 + 1))
        };
        _layout = (d, h, p);
        return p;
    }

    private sealed record Parts(FormattedText Home, FormattedText Away, double Crest, double Panel, double Tile, double Score, double Clock)
    {
        public double HomeX { get; init; }
        public double AwayX { get; init; }
        public Geometry? HomeShade { get; init; }
        public Geometry? AwayShade { get; init; }
        public FormattedText? Minute { get; init; }
        public FormattedText? Mark { get; init; }
        public FormattedText? MarkOff { get; init; }
        public FormattedText? Added { get; init; }
        public double Block { get; init; }
        public double Bug => Panel * 2 + Score;
        public double Width => Bug + Clock;
    }

    private FormattedText Text(string s, Typeface face, double size, Brush b) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, b, null, TextFormattingMode.Display, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static bool TwoTiles(ScoreBugData d) => d.HomeScore >= 0 && !d.Middle.Contains('(');

    private Parts Measure(ScoreBugData d, double h)
    {
        double tag = h >= 30 ? 13 : 11.5;
        var home = Text(d.HomeTag, Bold, tag, Ivory);
        var away = Text(d.AwayTag, Bold, tag, Ivory);
        double crest = Math.Clamp(h - 9, 15, 23);
        double reds = Math.Max(Math.Min(d.HomeReds, 2), Math.Min(d.AwayReds, 2)) * 6;
        double panel = Math.Ceiling(Edge + crest + Gap + Math.Max(home.WidthIncludingTrailingWhitespace, away.WidthIncludingTrailingWhitespace) + reds + Slant + 3);
        double tile, score;
        if (TwoTiles(d))
        {
            tile = d.HomeScore > 9 || d.AwayScore > 9 ? 28 : Math.Max(20, h * 0.74);
            score = tile * 2 + TileGap;
        }
        else
        {
            tile = Math.Ceiling(Text(d.Middle, Number, 14, Ivory).WidthIncludingTrailingWhitespace) + 16;
            score = Math.Max(46, tile);
        }
        if (d.Status.Length == 0) return new Parts(home, away, crest, panel, tile, score, 0);
        var (_, minute, added) = d.Dial();
        bool word = d.Status is "HT" or "FT" or "PEN";
        double big = h >= 30 ? 15.5 : 14.5;
        var figures = word ? Text(minute, Bold, h >= 30 ? 12 : 11, d.Status == "FT" ? Ivory : Ink) : Text(minute, Number, big, Ink);
        var mark = word ? null : Text("\u2032", Bold, big - 2, MarkRed);
        var plus = added.Length > 0 ? Text(added, Number, h >= 30 ? 12.5 : 11.5, Ivory) : null;
        double block = Math.Max(word ? 30 : 34, Math.Ceiling(figures.WidthIncludingTrailingWhitespace + (mark?.WidthIncludingTrailingWhitespace ?? 0) + 12));
        double clock = DialGap + block + (plus == null ? 0 : 3 + Math.Ceiling(plus.WidthIncludingTrailingWhitespace) + 8);
        return new Parts(home, away, crest, panel, tile, score, clock)
        {
            Minute = figures, Mark = mark, MarkOff = word ? null : Text("\u2032", Bold, big - 2, MarkFaint), Added = plus, Block = block
        };
    }

    protected override Size MeasureOverride(Size available)
    {
        double h = double.IsInfinity(available.Height) ? 30 : available.Height;
        if (_d == null) return new Size(0, h);
        return new Size(Layout(_d, h).Width, h);
    }

    // ------------------------------------------------------------------ drawing
    protected override void OnRender(DrawingContext dc)
    {
        if (_d is not { } d || ActualHeight <= 0) return;
        double h = ActualHeight, cy = h / 2;
        var p = Layout(d, h);
        double w = p.Bug, pop = Pop, enter = Enter;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, p.Width, h));      // the whole bug takes clicks
        dc.PushOpacity(Math.Clamp(enter, 0, 1));
        dc.PushTransform(new TranslateTransform(0, (1 - enter) * 8));

        var capsule = new RectangleGeometry(new Rect(0, 0, w, h), h / 2, h / 2);
        dc.PushClip(capsule);
        Panel(dc, p.Panel, h, d.HomeArgb, true, w);
        Panel(dc, p.Panel, h, d.AwayArgb, false, w);
        if (pop > 0.01) dc.DrawRectangle(Solid(((uint)(pop * 0x80) << 24) | (Seen(_flash) & 0x00FFFFFF)), null, new Rect(0, 0, w, h));
        dc.Pop();

        double rc = p.Crest / 2;
        Crest(dc, new Point(Edge + rc, cy), rc, _home, d.HomeArgb);
        Lettering(dc, p.Home, p.HomeShade, p.HomeX, cy);
        Reds(dc, d.HomeReds, p.HomeX + p.Home.WidthIncludingTrailingWhitespace + 2, cy, 1);
        Crest(dc, new Point(w - Edge - rc, cy), rc, _away, d.AwayArgb);
        Lettering(dc, p.Away, p.AwayShade, p.AwayX, cy);
        Reds(dc, d.AwayReds, p.AwayX - 6, cy, -1);

        Score(dc, d, p, h, pop);
        if (p.Clock > 0) MatchClock(dc, d, p, w + DialGap, h);
        if (Banner > 0.001) GoalBanner(dc, d, capsule, w, h);

        dc.Pop();
        dc.Pop();
    }

    /// <summary>A side's slanted panel in its colour, with a crisp edge on the slant.</summary>
    private static void Panel(DrawingContext dc, double width, double h, uint argb, bool left, double bug)
    {
        var (fill, edge) = Paint(argb, left);
        double outer = left ? 0 : bug, top = left ? width : bug - width, bottom = left ? width - Slant : bug - width + Slant;
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(new Point(outer, 0), true, true);
            g.LineTo(new Point(top, 0), false, false);
            g.LineTo(new Point(bottom, h), false, false);
            g.LineTo(new Point(outer, h), false, false);
        }
        dc.DrawGeometry(fill, null, shape);
        dc.DrawLine(edge, new Point(top, 0), new Point(bottom, h));
    }

    private static readonly Dictionary<(uint, bool), (Brush Fill, Pen Edge)> PanelPaint = new();

    private static (Brush Fill, Pen Edge) Paint(uint argb, bool left)
    {
        if (PanelPaint.TryGetValue((argb, left), out var made)) return made;
        uint c = Seen(argb);
        bool pale = MatchViewLayout.DarkText(c);
        var full = Color.FromArgb(pale ? (byte)0x7A : (byte)0xD0, (byte)(c >> 16), (byte)(c >> 8), (byte)c);
        var soft = Color.FromArgb(pale ? (byte)0x30 : (byte)0x55, full.R, full.G, full.B);
        var fill = new LinearGradientBrush(left ? full : soft, left ? soft : full, 0);
        fill.Freeze();
        var edge = FrozenPen(Solid((0xE0u << 24) | (c & 0x00FFFFFF)), 1.8);
        if (PanelPaint.Count > 64) PanelPaint.Clear();
        return PanelPaint[(argb, left)] = (fill, edge);
    }

    private static void Crest(DrawingContext dc, Point c, double r, ImageSource? image, uint argb)
    {
        dc.DrawEllipse(DiscShadow, null, new Point(c.X, c.Y + 1), r + 0.6, r + 0.6);
        if (image != null && image.Width > 0 && image.Height > 0)
        {
            dc.DrawEllipse(Disc, null, c, r, r);
            double size = r * 1.55, k = Math.Min(size / image.Width, size / image.Height);
            dc.DrawImage(image, new Rect(c.X - image.Width * k / 2, c.Y - image.Height * k / 2, image.Width * k, image.Height * k));
            return;
        }
        dc.DrawEllipse(Solid(Seen(argb)), FrozenPen(Solid(0x90FFFFFF), 1), c, r - 0.5, r - 0.5);
    }

    private static void Lettering(DrawingContext dc, FormattedText text, Geometry? shadow, double x, double cy)
    {
        // a soft dark twin a pixel below keeps the letters crisp on any kit colour
        if (shadow != null) dc.DrawGeometry(Shade, null, shadow);
        dc.DrawText(text, new Point(x, cy - text.Height / 2));
    }

    private static void Reds(DrawingContext dc, int count, double x, double cy, int dir)
    {
        for (int i = 0; i < Math.Min(count, 2); i++)
            dc.DrawRoundedRectangle(CardRed, FrozenPen(Solid(0x66000000), 0.6), new Rect(x + dir * i * 6, cy - 5, 4.4, 8), 1, 1);
    }

    private void Score(DrawingContext dc, ScoreBugData d, Parts p, double h, double pop)
    {
        double x = p.Panel;
        Brush digits = StatFormat.Gold ? StatFormat.GoldBrush : Ivory;
        if (!TwoTiles(d))
        {
            var box = new Rect(x, 1.5, p.Score, h - 3);
            dc.DrawRoundedRectangle(TileFill, TileEdge, box, 7, 7);
            var t = Text(d.Middle, Number, d.HomeScore >= 0 ? 14 : 13, d.HomeScore >= 0 ? digits : Ivory);
            dc.DrawText(t, new Point(box.X + (box.Width - t.WidthIncludingTrailingWhitespace) / 2, h / 2 - t.Height / 2));
            return;
        }
        for (int i = 0; i < 2; i++)
        {
            bool home = i == 0;
            var box = new Rect(x + i * (p.Tile + TileGap), 1.5, p.Tile, h - 3);
            bool scored = pop > 0.01 && (_bannerSide > 0) == home;
            dc.DrawRoundedRectangle(TileFill, scored ? FrozenPen(Solid(Seen(_flash)), 1 + pop) : TileEdge, box, 7, 7);
            // the side's colour under its number
            dc.DrawRoundedRectangle(Solid(Seen(home ? d.HomeArgb : d.AwayArgb)), null, new Rect(box.X + 5, box.Bottom - 3.4, box.Width - 10, 2), 1, 1);
            var n = Text((home ? d.HomeScore : d.AwayScore).ToString(CultureInfo.InvariantCulture), Number, h >= 30 ? 19 : 16, digits);
            var mid = new Point(box.X + box.Width / 2, h / 2 - 1);
            double swell = scored ? 1 + 0.3 * pop : 1;
            dc.PushTransform(new ScaleTransform(swell, swell, mid.X, mid.Y));
            dc.DrawText(n, new Point(mid.X - n.WidthIncludingTrailingWhitespace / 2, mid.Y - n.Height / 2));
            dc.Pop();
        }
        double dx = x + p.Tile + TileGap / 2;
        dc.DrawLine(DashPen, new Point(dx - 2, h / 2), new Point(dx + 2, h / 2));
    }

    /// <summary>The clock as broadcasts draw it: the minute in big figures on an ivory block (its mark blinking while the ball is in play),
    /// a red line underneath for how far through the match is, and the added time on a red board. Amber at half-time, dark at full time.</summary>
    private void MatchClock(DrawingContext dc, ScoreBugData d, Parts p, double x, double h)
    {
        var block = new Rect(x, 2, p.Block, h - 4);
        bool word = d.Status is "HT" or "FT" or "PEN";
        dc.DrawRoundedRectangle(DiscShadow, null, new Rect(block.X, block.Y + 1.2, block.Width, block.Height), 6, 6);
        dc.DrawRoundedRectangle(d.Status == "FT" ? ClockDone : word ? ClockBreak : ClockFace, null, block, 6, 6);
        if (p.Minute is { } figures)
        {
            double markW = p.Mark?.WidthIncludingTrailingWhitespace ?? 0, tx = block.X + (block.Width - figures.WidthIncludingTrailingWhitespace - markW) / 2;
            double ty = block.Y + (block.Height - figures.Height) / 2 - (word ? 0 : 1.4);
            dc.DrawText(figures, new Point(tx, ty));
            if (p.Mark is { } mark) dc.DrawText(_lit ? mark : p.MarkOff!, new Point(tx + figures.WidthIncludingTrailingWhitespace + 0.5, ty));
        }
        if (!word)
        {
            double fraction = d.Dial().Fraction;
            var line = new Rect(block.X + 5, block.Bottom - 3.8, block.Width - 10, 2);
            dc.DrawRoundedRectangle(LineBack, null, line, 1, 1);
            if (fraction > 0) dc.DrawRoundedRectangle(MarkRed, null, new Rect(line.X, line.Y, Math.Max(2, line.Width * fraction), line.Height), 1, 1);
            dc.DrawRectangle(LineTick, null, new Rect(line.X + line.Width / 2 - 0.5, line.Y - 1, 1, line.Height + 2));      // half-time
        }
        if (p.Added is { } added)
        {
            var board = new Rect(block.Right + 3, block.Y, Math.Ceiling(added.WidthIncludingTrailingWhitespace) + 8, block.Height);
            dc.DrawRoundedRectangle(Board, null, board, 5, 5);
            dc.DrawText(added, new Point(board.X + (board.Width - added.WidthIncludingTrailingWhitespace) / 2, board.Y + (board.Height - added.Height) / 2));
        }
    }

    /// <summary>A goal: a band in the scorer's colour sweeps in from their side with the ball and their name.</summary>
    private void GoalBanner(DrawingContext dc, ScoreBugData d, Geometry capsule, double w, double h)
    {
        double k = Math.Clamp(Banner, 0, 1);
        uint team = Seen(_flash);
        bool pale = MatchViewLayout.DarkText(team);
        var ink = Solid(pale ? 0xFF141418 : 0xFFFFFFFF);
        double x = (1 - k) * w * (_bannerSide > 0 ? -1 : 1);
        dc.PushClip(capsule);
        var color = Color.FromRgb((byte)(team >> 16), (byte)(team >> 8), (byte)team);
        var fill = new LinearGradientBrush(color, Color.FromRgb((byte)(color.R * 0.72), (byte)(color.G * 0.72), (byte)(color.B * 0.72)), 90);
        fill.Freeze();
        dc.DrawRectangle(fill, null, new Rect(x, 0, w, h));
        dc.DrawRectangle(Solid(0x38FFFFFF), null, new Rect(x, 0, w, h * 0.45));

        bool named = d.Scorer.Length > 0 && d.ScorerHome == (_bannerSide > 0);
        string words = named ? d.Scorer : $"GOAL!  {(_bannerSide > 0 ? d.HomeTag : d.AwayTag)}";
        var t = Text(words, Bold, h >= 30 ? 13.5 : 12, ink);
        t.MaxLineCount = 1;
        t.Trimming = TextTrimming.CharacterEllipsis;
        t.MaxTextWidth = Math.Max(20, w - 40);
        double ball = h * 0.28, total = ball * 2 + 7 + t.WidthIncludingTrailingWhitespace, left = x + (w - total) / 2;
        MatchBoard.DrawFootball(dc, new Point(left + ball, h / 2), ball, k * 360);
        dc.DrawText(t, new Point(left + ball * 2 + 7, h / 2 - t.Height / 2));
        dc.Pop();
    }

    /// <summary>A kit colour that still shows on black (a near-black kit is lifted).</summary>
    private static uint Seen(uint c)
    {
        double lum = (0.2126 * ((c >> 16) & 0xFF) + 0.7152 * ((c >> 8) & 0xFF) + 0.0722 * (c & 0xFF)) / 255;
        if (lum >= 0.16) return c | 0xFF000000;
        uint Lift(int s) => (uint)(((c >> s) & 0xFF) + (255 - ((c >> s) & 0xFF)) * 0.4);
        return 0xFF000000 | (Lift(16) << 16) | (Lift(8) << 8) | Lift(0);
    }

    private static Brush Down(uint top, uint bottom)
    {
        var b = new LinearGradientBrush(Color.FromArgb((byte)(top >> 24), (byte)(top >> 16), (byte)(top >> 8), (byte)top),
            Color.FromArgb((byte)(bottom >> 24), (byte)(bottom >> 16), (byte)(bottom >> 8), (byte)bottom), 90);
        b.Freeze();
        return b;
    }

    private static Brush Solid(uint c)
    {
        var b = new SolidColorBrush(Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c));
        b.Freeze();
        return b;
    }

    private static Pen FrozenPen(Brush b, double width) { var p = new Pen(b, width); p.Freeze(); return p; }
}
