using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;

namespace PCDynamicIsland.Views;

/// <summary>
/// Broadcast-style match card, drawn directly (no XAML tree): a TV score bug that wipes in, the scoring side's digit rolling over,
/// a GOAL banner sweeping across in the competition colour, then the scorer's photo inside a ring in the team colour.
/// Also: kick-off / half-time / full-time / red card strip, the pre-match countdown with both starting XIs, and a league
/// scoreboard of mini score bugs that slide in one after another. Runs frames only while something moves.
/// </summary>
public sealed partial class MatchBoard : FrameworkElement
{
    private MatchView? _v;
    private bool _expanded, _reduced, _running;
    private string _key = "";
    private double _t;
    private TimeSpan _last;
    private ImageSource? _photo, _homeLogo, _awayLogo;
    private readonly Dictionary<string, ImageSource> _teamLogos = new();

    /// <summary>Crest of any team (scoreboard rows); kept across refreshes.</summary>
    public void SetTeamLogo(string teamId, ImageSource img) { _teamLogos[teamId] = img; if (!_running) UpdateRunning(); InvalidateVisual(); }
    public bool HasTeamLogo(string teamId) => _teamLogos.ContainsKey(teamId);
    private ImageSource? Logo(string id) => id.Length > 0 && _teamLogos.TryGetValue(id, out var i) ? i : null;

    private static readonly Dictionary<uint, Brush> Glows = new();
    private static readonly RadialGradientBrush BadgeDisc = Frozen(new RadialGradientBrush(Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xD9, 0xDC, 0xE4))
    { GradientOrigin = new Point(0.35, 0.25), Center = new Point(0.42, 0.32), RadiusX = 0.75, RadiusY = 0.75 });
    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    /// <summary>Soft radial glow in a colour (cached per colour).</summary>
    private static Brush Glow(uint argb, double strength = 0.55)
    {
        uint key = Alpha(argb | 0xFF000000, strength);
        if (!Glows.TryGetValue(key, out var g))
        {
            var c = Color.FromRgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
            g = Frozen(new RadialGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb((byte)(255 * strength), c.R, c.G, c.B), 0), new(Color.FromArgb((byte)(110 * strength), c.R, c.G, c.B), 0.55),
                new(Color.FromArgb(0, c.R, c.G, c.B), 1)
            }));
            if (Glows.Count > 200) Glows.Clear();
            Glows[key] = g;
        }
        return g;
    }

    /// <summary>
    /// A crest, the modern way: a bright crest stands on its own over a soft glow in the team colour; a dark one (navy or black ink)
    /// sits on a light, slightly domed badge ringed in the team colour, so it still reads on the black island.
    /// </summary>
    private static void Badge(DrawingContext dc, ImageSource img, Point c, double r, uint team)
    {
        if (FootballImages.IsDarkCrest(img))
        {
            dc.DrawEllipse(B(0x55000000), null, new Point(c.X, c.Y + r * 0.1), r + 0.8, r + 0.8);
            dc.DrawEllipse(BadgeDisc, new Pen(B(Alpha(team | 0xFF000000, 0.95)), Math.Max(1, r * 0.1)), c, r, r);
            Img(dc, img, new Rect(c.X - r * 0.7, c.Y - r * 0.7, r * 1.4, r * 1.4));
        }
        else
        {
            // a soft dark halo lifts it off whatever is behind (its own team colour included)
            dc.DrawEllipse(Glow(0xFF000000, 0.55), null, c, r * 1.3, r * 1.3);
            Img(dc, img, new Rect(c.X - r, c.Y - r, r * 2, r * 2));
        }
    }

    /// <summary>Stand-in for a crest that hasn't arrived: a disc in the team colour with the team's tag.</summary>
    private void NoCrest(DrawingContext dc, Point c, double r, uint team, string tag)
    {
        dc.DrawEllipse(B(team | 0xFF000000), new Pen(B(0x33FFFFFF), 1), c, r, r);
        if (r >= 11 && tag.Length > 0) TextMid(dc, tag.Length > 3 ? tag[..3] : tag, r * 0.62, c.X, c.Y, 800, MatchViewLayout.DarkText(team) ? 0xFF111111 : White);
    }

    /// <summary>Team colour wash fading toward the middle (<paramref name="fromLeft"/>: strongest at the left edge).</summary>
    private static Brush Wash(uint col, bool fromLeft, double strength)
    {
        var c = Color.FromRgb((byte)(col >> 16), (byte)(col >> 8), (byte)col);
        return Frozen(new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb((byte)(255 * strength), c.R, c.G, c.B), 0), new(Color.FromArgb((byte)(90 * strength), c.R, c.G, c.B), 0.45),
            new(Color.FromArgb(0, c.R, c.G, c.B), 1)
        }, fromLeft ? new Point(0, 0.5) : new Point(1, 0.5), fromLeft ? new Point(1, 0.5) : new Point(0, 0.5)));
    }

    /// <summary>Text centred vertically on <paramref name="cy"/>; <paramref name="align"/> -1 left / 0 centre / 1 right of <paramref name="x"/>.</summary>
    private void TextV(DrawingContext dc, string s, double size, double x, double cy, int weight, uint color, int align, double maxW = 0, bool display = true, bool stat = false)
    {
        var ft = Txt(s, size, weight, color, maxW, display, stat);
        double w = maxW > 0 ? Math.Min(ft.WidthIncludingTrailingWhitespace, maxW) : ft.WidthIncludingTrailingWhitespace;
        dc.DrawText(ft, new Point(align < 0 ? x : align == 0 ? x - w / 2 : x - w, cy - ft.Height / 2));
    }

    private double _photoAt = -1;

    private static readonly Dictionary<uint, SolidColorBrush> Brushes = new();
    private readonly Dictionary<(string, double, int, uint), FormattedText> _texts = new();
    private static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
    private static readonly FontFamily TextFont = new("Segoe UI Variable Text, Segoe UI");
    private const uint White = 0xFFFFFFFF, Dim = 0xB3FFFFFF, Faint = 0x80FFFFFF, BugBg = 0xF2111115, ScoreBg = 0xFF09090B, LiveRed = 0xFFFF375F;

    public MatchBoard()
    {
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        IsVisibleChanged += (_, _) => UpdateRunning();
        _slow.Tick += (_, _) => SlowTick();
        Unloaded += (_, _) => { _slow.Stop(); if (_running) { _running = false; CompositionTarget.Rendering -= OnFrame; } };
    }

    public ImageSource? Photo { get => _photo; set { _photo = value; _photoAt = _reduced ? -1 : _t; if (!_running) UpdateRunning(); InvalidateVisual(); } }
    public ImageSource? HomeLogo { get => _homeLogo; set { _homeLogo = value; InvalidateVisual(); } }
    public ImageSource? AwayLogo { get => _awayLogo; set { _awayLogo = value; InvalidateVisual(); } }

    /// <summary>Shows a view; a different match / moment replays the intro, a refresh of the same one keeps its timeline.</summary>
    public void Set(MatchView? v, bool expanded, bool reduced)
    {
        string key = v == null ? "" : $"{v.Kind}|{v.Tag}|{v.Match?.Id}|{v.Match?.HomeScore}-{v.Match?.AwayScore}|{v.League.Id}|{v.Rows.Count}|{v.Match?.HomeId}|{v.Match?.AwayId}|{v.Table?.Count}";
        bool fresh = key != _key;
        if (fresh) { _key = key; _t = 0; _photo = null; _photoAt = -1; _homeLogo = _awayLogo = null; _texts.Clear(); _confetti = null; _assistAt = -1; }
        // the assist arrives a little after the goal: it fades in where it belongs
        else if (v?.Assist.Length > 0 && (_v?.Assist.Length ?? 0) == 0 && !reduced) _assistAt = _t;
        NoteArrivals(v, fresh, reduced);
        // the scorer filled in on a goal already on show: same timeline, new face
        if (v?.Goal?.Scorer != _v?.Goal?.Scorer && _photo != null && v?.Kind == MatchViewKind.Goal) { _photo = null; _photoAt = -1; }
        _v = v; _expanded = expanded; _reduced = reduced;
        Visibility = v == null ? Visibility.Collapsed : Visibility.Visible;
        if (reduced) _t = 99;
        UpdateRunning();
        InvalidateVisual();
    }

    /// <summary>
    /// Frames: on the screen's render clock during the intro (the score bug wiping in, the banner, the photo); afterwards a slow timer for
    /// what still moves (the live dot at 15 fps, the countdown at 4 fps) so the render loop can sleep between frames; nothing at all for a
    /// still card.
    /// </summary>
    private void UpdateRunning()
    {
        bool run = _v != null && !_reduced && IsVisible;
        bool frames = run && InIntro;
        double gap = run && !frames ? SlowGap : double.PositiveInfinity;
        if (frames != _running)
        {
            _running = frames;
            if (frames) { _last = TimeSpan.Zero; CompositionTarget.Rendering += OnFrame; }
            else CompositionTarget.Rendering -= OnFrame;
        }
        if (double.IsPositiveInfinity(gap)) _slow.Stop();
        else
        {
            _slow.Interval = TimeSpan.FromSeconds(gap);
            if (!_slow.IsEnabled) { _slowLast = DateTime.UtcNow; _slow.Start(); }
        }
    }

    private bool InIntro => _t < IntroEnd || (_photoAt >= 0 && _t - _photoAt < 0.8) || (_assistAt >= 0 && _t - _assistAt < 0.5) || ArrivalMoving;
    private double SlowGap => NeedsPulse ? 1.0 / 15 : _v?.Kind is MatchViewKind.Prematch or MatchViewKind.Derby || _v?.Tag == "pre" ? 0.25 : double.PositiveInfinity;

    private readonly System.Windows.Threading.DispatcherTimer _slow = new(System.Windows.Threading.DispatcherPriority.Render);
    private DateTime _slowLast;

    private void SlowTick()
    {
        var now = DateTime.UtcNow;
        _t += Math.Min(0.5, (now - _slowLast).TotalSeconds);
        _slowLast = now;
        InvalidateVisual();
        if (InIntro || !IsVisible) UpdateRunning();
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last || (_last != TimeSpan.Zero && (now - _last).TotalMilliseconds < FrameGate.MinMs)) return;
        double dt = _last == TimeSpan.Zero ? 0.016 : Math.Min(0.05, (now - _last).TotalSeconds);
        _last = now; _t += dt;
        InvalidateVisual();
        if (!InIntro) UpdateRunning();      // the intro is over: hand over to the slow timer (or stop)
    }

    /// <summary>How long the card's own motion lasts (full frame rate until then).</summary>
    private double IntroEnd => _v == null ? 0 : _v.Kind == MatchViewKind.Goal ? 4.9 : _v.Kind == MatchViewKind.ShotMap ? 1.2 + (_v.Shots?.Count ?? 0) * 0.05 : _v.Kind == MatchViewKind.Derby ? 2.1 : _v.Kind == MatchViewKind.Live ? 1.8 : MatchViewLayout.HasStats(_v) ? MatchViewLayout.FlipAt(_v) + 1.8 : 3.4;
    private List<Confetti.Piece>? _confetti;

    private bool NeedsPulse => _v != null && (_v.Match is { Live: true } || _v.Rows.Any(r => r.Live) || (_v.Table?.Any(r => r.Live) ?? false));

    // ------------------------------------------------------------------ helpers
    private static SolidColorBrush B(uint argb)
    {
        if (!Brushes.TryGetValue(argb, out var b))
        {
            b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)); b.Freeze();
            Brushes[argb] = b;
        }
        return b;
    }

    private static uint Alpha(uint argb, double a) => ((uint)Math.Clamp(a * ((argb >> 24) & 0xFF), 0, 255) << 24) | (argb & 0xFFFFFF);
    private static uint Shade(uint argb, double k) =>
        0xFF000000 | ((uint)Math.Clamp(((argb >> 16) & 0xFF) * k, 0, 255) << 16) | ((uint)Math.Clamp(((argb >> 8) & 0xFF) * k, 0, 255) << 8) | (uint)Math.Clamp((argb & 0xFF) * k, 0, 255);
    private static double C01(double x) => Math.Clamp(x, 0, 1);
    private static double OutCubic(double x) { x = C01(x); return 1 - Math.Pow(1 - x, 3); }
    private static double OutBack(double x) { x = C01(x); const double c1 = 1.5, c3 = c1 + 1; return 1 + c3 * Math.Pow(x - 1, 3) + c1 * Math.Pow(x - 1, 2); }
    private double P(double start, double dur) => C01((_t - start) / dur);

    /// <summary>A piece of text, built once and reused. <paramref name="stat"/>: its numbers are drawn bold and bright and their units small and
    /// quiet (times, minutes, percentages), when Settings > Highlight text and numbers is on.</summary>
    private FormattedText Txt(string s, double size, int weight = 600, uint color = White, double maxW = 0, bool display = true, bool stat = false)
    {
        stat = stat && StatFormat.Enabled && TextRuns.HasNumber(s);
        var gold = stat && StatFormat.Gold && StatLook.IsNeutral(color);     // neutral text only: a live red minute keeps its colour
        var k = (s + "\u0001" + maxW + (stat ? (gold ? "\u0003" : "\u0002") : ""), size, weight, color);
        if (_texts.TryGetValue(k, out var ft)) return ft;
        var face = new Typeface(display ? Display : TextFont, FontStyles.Normal, FontWeight.FromOpenTypeWeight(weight), FontStretches.Normal);
        ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, B(color), 1.25);
        if (stat) StatFormat.Apply(ft, s, size, weight, gold ? StatFormat.GoldBrush : B(StatLook.Number(color)), gold ? StatFormat.GoldUnit : B(StatLook.Unit(color)));
        if (maxW > 0) { ft.MaxTextWidth = maxW; ft.MaxLineCount = 1; ft.Trimming = TextTrimming.CharacterEllipsis; }
        if (_texts.Count > 400) _texts.Clear();
        _texts[k] = ft;
        return ft;
    }

    private void TextAt(DrawingContext dc, string s, double size, double x, double y, int weight = 600, uint color = White, double maxW = 0, int align = -1, bool display = true, bool stat = false)
    {
        var ft = Txt(s, size, weight, color, maxW, display, stat);
        double w = maxW > 0 ? Math.Min(ft.WidthIncludingTrailingWhitespace, maxW) : ft.WidthIncludingTrailingWhitespace;
        dc.DrawText(ft, new Point(align < 0 ? x : align == 0 ? x - w / 2 : x - w, y));
    }

    private void TextMid(DrawingContext dc, string s, double size, double cx, double cy, int weight = 700, uint color = White)
    {
        var ft = Txt(s, size, weight, color);
        dc.DrawText(ft, new Point(cx - ft.WidthIncludingTrailingWhitespace / 2, cy - ft.Height / 2));
    }

    private static void Img(DrawingContext dc, ImageSource img, Rect r)
    {
        double iw = img.Width, ih = img.Height; if (iw <= 0 || ih <= 0) return;
        double k = Math.Min(r.Width / iw, r.Height / ih);
        dc.DrawImage(img, new Rect(r.X + (r.Width - iw * k) / 2, r.Y + (r.Height - ih * k) / 2, iw * k, ih * k));
    }

    private void LiveDot(DrawingContext dc, double x, double y)
    {
        double a = 0.45 + 0.55 * (0.5 + 0.5 * Math.Sin(_t * 4.2));
        dc.DrawEllipse(B(Alpha(LiveRed, 0.3 * a)), null, new Point(x, y), 3 + 3.5 * a, 3 + 3.5 * a);
        dc.DrawEllipse(B(LiveRed), null, new Point(x, y), 3, 3);
    }

    // ------------------------------------------------------------------ drawing
    protected override void OnRender(DrawingContext dc)
    {
        var v = _v; if (v == null) return;
        double w = ActualWidth, h = ActualHeight; if (w <= 0 || h <= 0) return;
        switch (v.Kind)
        {
            case MatchViewKind.Goal: DrawGoal(dc, v, w); break;
            case MatchViewKind.Update: DrawUpdate(dc, v, w); break;
            case MatchViewKind.Prematch: DrawPrematch(dc, v, w); break;
            case MatchViewKind.Table: DrawTable(dc, v, w); break;
            case MatchViewKind.Live: DrawLive(dc, v, w); break;
            case MatchViewKind.Shootout: DrawShootout(dc, v, w); break;
            case MatchViewKind.ShotMap: DrawShotMap(dc, v, w); break;
            case MatchViewKind.Derby: DrawDerby(dc, v, w); break;
            default: DrawBoard(dc, v, w); break;
        }
    }

    private Point _bugHome, _bugAway;          // where the crests sit in the score bug (a goal's crest flies out from there)
    private const double BugW = 372, BugH = 42, BugY = 10;

    /// <summary>
    /// The score bug as a glass capsule: each side washed in its team colour behind a big crest and the team's tag, the score large in
    /// the middle with the clock under it, and a hairline in the competition colour along the top. <paramref name="reveal"/> opens it
    /// from the middle out; the scoring side's digit rolls over (<paramref name="roll"/>) and the score glows (<paramref name="flash"/>).
    /// </summary>
    private void ScoreBug(DrawingContext dc, MatchView v, FootballMatch m, double cx, double y, double reveal, int rollSide, double roll, double flash, bool slam = false)
    {
        const double W = BugW, H = BugH, rad = H / 2;
        double x = cx - W / 2;
        _bugHome = new Point(x + 24, y + H / 2); _bugAway = new Point(x + W - 24, y + H / 2);
        if (reveal <= 0) return;
        double k = OutCubic(reveal), open = W * (0.3 + 0.7 * k);
        var shape = new Rect(cx - open / 2, y, open, H);
        dc.PushOpacity(Math.Min(1, reveal * 2.5));
        dc.DrawRoundedRectangle(B(0x66000000), null, new Rect(shape.X + 2, shape.Y + 3, shape.Width - 4, shape.Height), rad, rad);   // shadow
        dc.PushClip(new RectangleGeometry(shape, rad, rad));
        dc.DrawRectangle(BugGlass, null, new Rect(x, y, W, H));
        uint lc = v.League.Argb;
        dc.DrawRectangle(Wash(Visible(m.HomeArgb), true, 0.62), null, new Rect(x, y, W * 0.44, H));
        dc.DrawRectangle(Wash(Visible(m.AwayArgb), false, 0.62), null, new Rect(x + W * 0.56, y, W * 0.44, H));
        dc.DrawRectangle(BugSheen, null, new Rect(x, y, W, H * 0.5));
        // the competition's colour as a hairline along the top of the score
        dc.DrawRectangle(Frozen(new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(0, (byte)(lc >> 16), (byte)(lc >> 8), (byte)lc), 0), new(Color.FromRgb((byte)(lc >> 16), (byte)(lc >> 8), (byte)lc), 0.5),
            new(Color.FromArgb(0, (byte)(lc >> 16), (byte)(lc >> 8), (byte)lc), 1)
        }, 0)), null, new Rect(cx - 70, y, 140, 2));
        // crests and tags
        uint hcol = Visible(m.HomeArgb), acol = Visible(m.AwayArgb);
        if (_homeLogo != null) Badge(dc, _homeLogo, _bugHome, 14, hcol); else NoCrest(dc, _bugHome, 12, hcol, m.HomeTag);
        if (_awayLogo != null) Badge(dc, _awayLogo, _bugAway, 14, acol); else NoCrest(dc, _bugAway, 12, acol, m.AwayTag);
        TextV(dc, m.HomeTag, 15.5, x + 46, y + H / 2, 800, White, -1);
        TextV(dc, m.AwayTag, 15.5, x + W - 46, y + H / 2, 800, White, 1);
        // the score: glows when it changes, the scoring digit rolls up
        if (flash > 0) dc.DrawEllipse(Glow(lc, 0.9 * flash), null, new Point(cx, y + H / 2), 70, 30);
        bool pre = m.State == "pre";
        double sy = y + 17;
        dc.PushClip(new RectangleGeometry(new Rect(cx - 46, y, 92, H)));
        void Digit(int now, int before, double dx, bool rolling)
        {
            if (rolling && slam && before >= 0 && roll < 1)
            {
                // the goal: the old number flies up and away, the new one drops in big and lands with a bounce
                double ko = C01(roll / 0.35), kn = C01((roll - 0.12) / 0.55);
                if (ko < 1)
                {
                    double so = 1 - 0.45 * ko;
                    dc.PushOpacity(1 - ko);
                    dc.PushTransform(new ScaleTransform(so, so, dx, sy));
                    TextMid(dc, before.ToString(CultureInfo.InvariantCulture), 23, dx, sy - ko * 26, 800);
                    dc.Pop(); dc.Pop();
                }
                if (kn > 0)
                {
                    double sn = 2.3 - 1.3 * OutBack(kn);
                    dc.PushOpacity(C01(kn * 3));
                    dc.PushTransform(new ScaleTransform(sn, sn, dx, sy));
                    TextMid(dc, now.ToString(CultureInfo.InvariantCulture), 23, dx, sy, 800);
                    dc.Pop(); dc.Pop();
                }
            }
            else if (rolling && roll < 1 && before >= 0)
            {
                double kk = OutBack(roll);
                TextMid(dc, before.ToString(CultureInfo.InvariantCulture), 23, dx, sy - kk * H, 800);
                TextMid(dc, now.ToString(CultureInfo.InvariantCulture), 23, dx, sy + (1 - kk) * H, 800);
            }
            else TextMid(dc, now.ToString(CultureInfo.InvariantCulture), 23, dx, sy, 800);
        }
        if (pre) TextMid(dc, Formatters.Time(m.StartUtc.ToLocalTime()), 18, cx, sy, 750);
        else
        {
            Digit(m.HomeScore, v.PrevHome, cx - 19, rollSide == 1);
            Digit(m.AwayScore, v.PrevAway, cx + 19, rollSide == 2);
            dc.DrawRoundedRectangle(B(0x8CFFFFFF), null, new Rect(cx - 3.5, sy - 1, 7, 2.2), 1.1, 1.1);
        }
        dc.Pop();
        // the landing of the new number: a ring and short rays in the scoring team's colour
        if (slam && rollSide > 0 && roll is > 0.4 and < 1)
        {
            double q = C01((roll - 0.4) / 0.6), dx = cx + (rollSide == 1 ? -19 : 19);
            uint tc = Visible(rollSide == 1 ? m.HomeArgb : m.AwayArgb);
            dc.PushOpacity(1 - q);
            dc.DrawEllipse(Glow(tc, 0.9), null, new Point(dx, sy), 14 + 16 * q, 14 + 16 * q);
            dc.DrawEllipse(null, new Pen(B(White), 2.2 * (1 - q) + 0.4), new Point(dx, sy), 8 + 22 * OutCubic(q), 8 + 22 * OutCubic(q));
            var ray = new Pen(B(tc), 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4 + 0.3, r0 = 10 + 16 * OutCubic(q), r1 = r0 + 7 * (1 - q);
                dc.DrawLine(ray, new Point(dx + Math.Cos(a) * r0, sy + Math.Sin(a) * r0), new Point(dx + Math.Cos(a) * r1, sy + Math.Sin(a) * r1));
            }
            dc.Pop();
        }
        // the clock under the score
        double ly = y + 33.5;
        if (m.Live && !m.HalfTime)
        {
            var ft = Txt(m.Clock, 10, 750, LiveText, 0, false);
            double tw = ft.WidthIncludingTrailingWhitespace, lx = cx - (tw + 9) / 2;
            double a = 0.55 + 0.45 * (0.5 + 0.5 * Math.Sin(_t * 4.2));
            dc.DrawEllipse(B(Alpha(LiveRed, a)), null, new Point(lx + 2.5, ly), 2.6, 2.6);
            dc.DrawText(ft, new Point(lx + 9, ly - ft.Height / 2));
        }
        else
        {
            string clock = m.HalfTime ? "HALF-TIME" : m.Finished ? "FULL-TIME" : pre ? v.League.Short : m.Status;
            TextV(dc, clock, 9, cx, ly, 750, m.HalfTime ? 0xFFFF9F0A : Faint, 0, 0, false);
        }
        // one shine across the capsule as it lands
        double sp = P(0.35, 0.7);
        if (sp is > 0 and < 1)
        {
            double shx = x - 40 + (W + 80) * sp;
            dc.PushTransform(new SkewTransform(-20, 0, shx, y));
            dc.DrawRectangle(Shine, null, new Rect(shx - 22, y, 44, H));
            dc.Pop();
        }
        dc.Pop(); // clip
        dc.DrawRoundedRectangle(null, BugEdge, shape, rad, rad);
        dc.Pop(); // opacity
    }

    private const uint LiveText = 0xFFFF6B81;
    private static readonly Brush BugGlass = Frozen(new LinearGradientBrush(Color.FromRgb(0x26, 0x26, 0x2E), Color.FromRgb(0x0E, 0x0E, 0x12), 90));
    private static readonly Brush BugSheen = Frozen(new LinearGradientBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF), Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 90));
    private static readonly Pen BugEdge = Frozen(new Pen(Frozen(new LinearGradientBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF), 90)), 1));
    private static readonly Brush Shine = Frozen(new LinearGradientBrush(new GradientStopCollection
        { new(Color.FromArgb(0, 255, 255, 255), 0), new(Color.FromArgb(0x50, 255, 255, 255), 0.5), new(Color.FromArgb(0, 255, 255, 255), 1) }, 0));

    // goal sequence (seconds): score bug 0-0.45, digit rolls 0.6, the scoring crest flies out of the bug to the centre 0.75-1.25,
    // lands with a shock wave and confetti in the team's colours 1.25, GOAL banner 1.5-2.6 while the crest flies on to the scorer's badge,
    // scorer photo, name and minute from 2.4
    private const double FlyOut = 0.75, Land = 1.25, BannerIn = 1.5, FlyOn = 1.55, BadgeAt = 2.0, Scorer = 2.4;

    /// <summary>The colour of whoever set the goal up, on the card and in the replay.</summary>
    private const uint AssistBlue = 0xFF4FD6FF;
    private double _assistAt = -1;

    /// <summary>"ASSIST Rodrigo Muniz": who set it up, under the scorer.</summary>
    private void AssistLine(DrawingContext dc, string who, double x, double y, double maxW)
    {
        var tag = Txt("ASSIST", 8.5, 800, 0xFF06141C);
        var box = new Rect(x, y + 2.5, tag.WidthIncludingTrailingWhitespace + 11, 13);
        dc.DrawRoundedRectangle(B(AssistBlue), null, box, 6.5, 6.5);
        dc.DrawText(tag, new Point(box.X + 5.5, box.Y + (box.Height - tag.Height) / 2));
        TextAt(dc, who, 13, box.Right + 7, y, 700, 0xFFDDF6FF, Math.Max(40, maxW - box.Width - 7));
    }

    private void DrawGoal(DrawingContext dc, MatchView v, double w)
    {
        // a replay (the play-by-play came after the card had gone): the celebration is over already, only the drawing plays
        double clock = _t;
        if (v.Tag == "replay") _t = clock + 6;
        try { DrawGoalCard(dc, v, w, clock); }
        finally { _t = clock; }
    }

    private void DrawGoalCard(DrawingContext dc, MatchView v, double w, double clock)
    {
        var m = v.Match!; var g = v.Goal;
        bool home = g?.ForHome ?? true;
        uint teamC = home ? m.HomeArgb : m.AwayArgb;
        double h = ActualHeight;
        // the celebration of this competition (Premier League streamers, LaLiga fire, Bundesliga pyro...), behind everything else
        bool mine = v.Tag == "mine";
        if (!_reduced && h > 0) DrawCelebration(dc, Celebrations.For(v.League.Id), _t - Land, w, h, teamC, home ? m.AwayArgb : m.HomeArgb, v.League.Argb, mine);
        // the score bug: GOAL with the scorers' crest takes it over first, then the new score rolls in underneath
        // the new score at once (the old number flies off, the new one slams in); GOAL takes over the scoring side next to it
        const double rollAt = 0.5;
        ScoreBug(dc, v, m, w / 2, BugY, P(0, 0.45), home ? 1 : 2, P(rollAt, 0.75), Math.Max(0, 1 - P(rollAt + 0.3, 0.9)) * (_t >= rollAt + 0.3 ? 1 : 0), slam: true);
        if (!_reduced) GoalTakeover(dc, v, m, home, w / 2, BugY);
        var crest = home ? _homeLogo : _awayLogo;
        var centre = new Point(w / 2, 84);

        // the landing: a flash of the team colour and a shock wave
        double lk = P(Land, 0.7);
        if (lk is > 0 and < 1 && !_reduced)
        {
            byte fa = (byte)(0x70 * (1 - lk));
            var rb = new RadialGradientBrush(Color.FromArgb(fa, (byte)(teamC >> 16), (byte)(teamC >> 8), (byte)teamC), Color.FromArgb(0, (byte)(teamC >> 16), (byte)(teamC >> 8), (byte)teamC));
            dc.DrawEllipse(rb, null, centre, 90 + 60 * lk, 60 + 30 * lk);
            dc.PushOpacity(1 - lk);
            dc.DrawEllipse(null, new Pen(B(teamC), 3 * (1 - lk) + 0.5), centre, 30 + 70 * OutCubic(lk), 30 + 70 * OutCubic(lk));
            dc.DrawEllipse(null, new Pen(B(0xCCFFFFFF), 1.2), centre, 26 + 50 * OutCubic(P(Land + 0.08, 0.6)), 26 + 50 * OutCubic(P(Land + 0.08, 0.6)));
            dc.Pop();
        }

        // GOAL banner sweeping across the lower half, in the competition colour (my team scoring: in my team's colour)
        double bin = OutCubic(P(BannerIn, 0.35)), bout = P(BannerIn + 0.8, 0.32);
        if (_t >= BannerIn && bout < 1)
        {
            double by = 56, bh = 58, left = -w + w * bin + w * OutCubic(bout) * 1.05;
            uint lc = mine ? teamC : v.League.Argb;
            dc.PushTransform(new SkewTransform(-14, 0, 0, by + bh));
            var band = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0xF0, (byte)((Shade(lc, 1.25) >> 16) & 0xFF), (byte)((Shade(lc, 1.25) >> 8) & 0xFF), (byte)(Shade(lc, 1.25) & 0xFF)), 0),
                new(Color.FromArgb(0xF0, (byte)(lc >> 16), (byte)(lc >> 8), (byte)lc), 0.55),
                new(Color.FromArgb(0xF0, (byte)((Shade(lc, 0.6) >> 16) & 0xFF), (byte)((Shade(lc, 0.6) >> 8) & 0xFF), (byte)(Shade(lc, 0.6) & 0xFF)), 1)
            }, 0);
            dc.DrawRoundedRectangle(band, null, new Rect(left + 14, by, w - 28, bh), 10, 10);
            dc.Pop();
            // the word in the competition's language (GOAL! / ¡GOL! / TOR! / BUT! / جووول!); its letters drift together as the band arrives
            string word = Celebrations.Word(v.League.Id);
            double gather = OutCubic(P(BannerIn + 0.1, 0.5)), size = 36;
            uint tc = MatchViewLayout.DarkText(lc) ? 0xFF111111 : White;
            if (Celebrations.IsArabic(word))
            {
                // Arabic letters join, so the word grows in as one piece instead
                var ft = new FormattedText(word, CultureInfo.GetCultureInfo("ar-EG"), FlowDirection.RightToLeft,
                    new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Black, FontStretches.Normal), size, B(tc), 1.25);
                double sc = 0.7 + 0.3 * OutBack(gather), fw = ft.WidthIncludingTrailingWhitespace, mx = left + w / 2;
                dc.PushTransform(new ScaleTransform(sc, sc, mx, by + bh / 2));
                // right-to-left text is laid out leftwards from its origin
                dc.DrawText(ft, new Point(mx + fw / 2, by + bh / 2 - ft.Height / 2));
                dc.Pop();
            }
            else
            {
                double spacing = 4 + 22 * (1 - gather);
                double tw = word.Sum(c => Txt(c.ToString(), size, 900, tc).WidthIncludingTrailingWhitespace) + spacing * (word.Length - 1);
                double lx = left + w / 2 - tw / 2;
                foreach (char c in word)
                {
                    var ft = Txt(c.ToString(), size, 900, tc);
                    dc.DrawText(ft, new Point(lx, by + bh / 2 - ft.Height / 2));
                    lx += ft.WidthIncludingTrailingWhitespace + spacing;
                }
            }
        }

        // scorer: photo in a ring drawn in the team colour, name and minute sliding in
        double sp = P(Scorer, 0.55);
        double cx = 52, cy = 88, r = 27 * (0.6 + 0.4 * OutBack(sp));
        if (sp > 0)
        {
            dc.PushOpacity(C01(sp * 2));
            // a studio backdrop in the team colour behind the face, lit from above
            uint tv = Visible(teamC);
            dc.DrawEllipse(Glow(tv, 0.55), null, new Point(cx, cy), r * 1.5, r * 1.5);
            dc.DrawEllipse(Frozen(new RadialGradientBrush(Color.FromRgb((byte)(Shade(tv, 1.25) >> 16), (byte)(Shade(tv, 1.25) >> 8), (byte)Shade(tv, 1.25)),
                Color.FromRgb((byte)(Shade(tv, 0.45) >> 16), (byte)(Shade(tv, 0.45) >> 8), (byte)Shade(tv, 0.45))) { GradientOrigin = new Point(0.5, 0.2), Center = new Point(0.5, 0.3) }),
                null, new Point(cx, cy), r, r);
            if (_photo != null)
            {
                double fade = _photoAt < 0 ? 1 : C01((_t - _photoAt) / 0.5);
                double ri = r - 2.5;
                dc.PushClip(new EllipseGeometry(new Point(cx, cy), ri, ri));
                dc.PushOpacity(fade);
                // photos come square and centred on the face; anything else (a shirt picture) fills the circle from the top
                double iw = _photo.Width, ih = _photo.Height, d = ri * 2, k = Math.Max(d / iw, d / ih);
                double top = ih * k > d * 1.05 ? cy - ri - (ih * k - d) * 0.1 : cy - ih * k / 2;
                dc.DrawImage(_photo, new Rect(cx - iw * k / 2, top, iw * k, ih * k));
                dc.Pop(); dc.Pop();
                dc.DrawEllipse(null, new Pen(B(0x40FFFFFF), 0.8), new Point(cx, cy), ri, ri);
            }
            else TextMid(dc, MatchViewLayout.Initials(g?.Scorer ?? ""), 17, cx, cy, 800, MatchViewLayout.DarkText(teamC) ? 0xFF111111 : White);
            dc.DrawGeometry(null, new Pen(B(Visible(teamC)), 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(new Point(cx, cy), r, OutCubic(P(Scorer + 0.15, 0.7))));
            dc.Pop();

            double tx = 92 + (1 - OutCubic(P(Scorer + 0.1, 0.5))) * 26;
            dc.PushOpacity(P(Scorer + 0.1, 0.4));
            string name = (g?.Scorer ?? "") + (g?.OwnGoal == true ? " (OG)" : g?.Penalty == true ? " (pen)" : "");
            // with an assist the two lines move up to make room for it
            double set = v.Assist.Length == 0 ? 0 : _assistAt < 0 ? 1 : OutCubic(C01((_t - _assistAt) / 0.45));
            TextAt(dc, name, 19, tx, 64 - 5 * set, 750, White, w - tx - 18);
            TextAt(dc, v.Detail, 12.5, tx, 90 - 6 * set, 500, Dim, w - tx - 18, display: false);
            dc.Pop();
            string league = v.League.Name.ToUpperInvariant();
            if (set > 0)
            {
                dc.PushOpacity(set * P(Scorer + 0.3, 0.4));
                AssistLine(dc, v.Assist, 92, 103, w - 92 - 16 - Txt(league, 9.5, 700, Faint).WidthIncludingTrailingWhitespace - 10);
                dc.Pop();
            }
            dc.PushOpacity(P(Scorer + 0.45, 0.5));
            TextAt(dc, league, 9.5, w - 16, 112, 700, Faint, 0, 1);
            dc.Pop();
        }

        // how it came about: the goal drawn pass by pass once the play-by-play has it, else the moments before it in words
        if (v.Move != null) { double shifted = _t; _t = clock; DrawMove(dc, v, m, w); _t = shifted; }
        else DrawBuildUp(dc, v, m, w);

        // the crest: out of the score bug, spinning to the centre, then on to the scorer's badge
        if (crest == null) return;
        double bugX = (home ? _bugHome : _bugAway).X, bugY = (home ? _bugHome : _bugAway).Y;
        var badge = new Point(cx + 27 * 0.78, cy + 27 * 0.72);
        if (_t < FlyOut) return;
        Point pos; double cr, spin = 1;
        if (_t < Land)
        {
            double k = OutCubic(P(FlyOut, Land - FlyOut));
            // a small arc rather than a straight line
            pos = new Point(bugX + (centre.X - bugX) * k, bugY + (centre.Y - bugY) * k - Math.Sin(k * Math.PI) * 16);
            cr = 14 + 16 * k;
            spin = Math.Cos(k * Math.PI * 2);
        }
        else if (_t < FlyOn)
        {
            double k = P(Land, 0.3);
            pos = centre; cr = 30 * (1 + 0.12 * Math.Sin(k * Math.PI));
        }
        else
        {
            double k = OutCubic(P(FlyOn, BadgeAt - FlyOn));
            pos = new Point(centre.X + (badge.X - centre.X) * k, centre.Y + (badge.Y - centre.Y) * k - Math.Sin(k * Math.PI) * 22);
            cr = 30 + (11.5 - 30) * k;
            if (_t >= BadgeAt) cr = 11.5 * (1 + 0.25 * Math.Sin(C01((_t - BadgeAt) / 0.3) * Math.PI));
        }
        if (_t < Land + 0.6 && _t >= FlyOut)
        {
            // soft halo in the team colour while it travels
            dc.DrawEllipse(B(Alpha(teamC, 0.35)), null, pos, cr + 7, cr + 7);
        }
        dc.PushTransform(new ScaleTransform(Math.Max(0.06, Math.Abs(spin)), 1, pos.X, pos.Y));
        dc.DrawEllipse(B(0xFFFFFFFF), new Pen(B(teamC), cr > 20 ? 3 : 2), pos, cr, cr);
        Img(dc, crest, new Rect(pos.X - cr * 0.78, pos.Y - cr * 0.78, cr * 1.56, cr * 1.56));
        dc.Pop();
    }

    private void DrawUpdate(DrawingContext dc, MatchView v, double w)
    {
        var m = v.Match!;
        if (v.Tag == "var") ScoreBug(dc, v, m, w / 2, BugY, P(0, 0.45), v.Goal?.ForHome == false ? 2 : 1, P(0.7, 0.6), Math.Max(0, 1 - P(0.7, 0.9)) * (_t >= 0.7 ? 1 : 0));
        else ScoreBug(dc, v, m, w / 2, BugY, P(0, 0.45), 0, 1, 0);
        if (v.Star != null) DrawStar(dc, v, m, w);
        if (!MatchViewLayout.HasStats(v)) { DrawUpdateFront(dc, v, m, w); return; }
        // the lower half turns over like a card: timeline on the front, the match stats on the back
        double f = P(MatchViewLayout.FlipAt(v), 0.62), yc = (52 + ActualHeight) / 2;
        double sy = f < 0.5 ? Math.Cos(f * Math.PI) : -Math.Cos(f * Math.PI);
        dc.PushTransform(new ScaleTransform(1, Math.Max(0.001, sy), w / 2, yc));
        if (f < 0.5) DrawUpdateFront(dc, v, m, w); else DrawStats(dc, v, m, w);
        dc.Pop();
        // a light glint along the turning edge
        if (f is > 0.3 and < 0.7)
        {
            double a = 1 - Math.Abs(f - 0.5) / 0.2;
            dc.DrawRoundedRectangle(B(Alpha(0x99FFFFFF, a)), null, new Rect(16, yc - 1, w - 32, 2), 1, 1);
        }
    }

    /// <summary>Back of the full-time card: possession, shots, on target, corners, fouls as split bars in the team colours,
    /// the numbers counting up as the bars grow.</summary>
    private void DrawStats(DrawingContext dc, MatchView v, FootballMatch m, double w)
    {
        double t0 = MatchViewLayout.FlipAt(v) + 0.31;
        TextAt(dc, "MATCH STATS", 9.5, w / 2, 56, 750, Faint, 0, 0, false);
        var stats = v.Stats!;
        int n = MatchViewLayout.StatRows(v);
        double x0 = 74, x1 = w - 74;
        for (int i = 0; i < n; i++)
        {
            var st = stats[i];
            double k = OutCubic((_t - t0 - 0.1 - i * 0.08) / 0.55);
            if (k <= 0) continue;
            double y = 70 + i * MatchViewLayout.StatRowH;
            bool hb = st.Home > st.Away, ab = st.Away > st.Home;
            dc.PushOpacity(Math.Min(1, k * 1.6));
            TextAt(dc, MatchViewLayout.StatText(st.Home * k, st.Percent), 12.5, 22, y - 1, hb ? 800 : 600, hb ? White : Dim);
            TextAt(dc, MatchViewLayout.StatText(st.Away * k, st.Percent), 12.5, w - 22, y - 1, ab ? 800 : 600, ab ? White : Dim, 0, 1);
            TextAt(dc, st.Label, 9.5, w / 2, y - 2, 650, Faint, 0, 0, false);
            double share = MatchViewLayout.HomeShare(st), split = x0 + (x1 - x0) * share, by = y + 11;
            dc.DrawRoundedRectangle(B(0x1FFFFFFF), null, new Rect(x0, by, x1 - x0, 3.5), 1.75, 1.75);
            double hw = (split - x0 - 1) * k, aw = (x1 - split - 1) * k;
            if (hw > 0) dc.DrawRoundedRectangle(B(m.HomeArgb), null, new Rect(split - 1 - hw, by, hw, 3.5), 1.75, 1.75);
            if (aw > 0) dc.DrawRoundedRectangle(B(m.AwayArgb), null, new Rect(split + 1, by, aw, 3.5), 1.75, 1.75);
            dc.Pop();
        }
    }

    private void DrawUpdateFront(DrawingContext dc, MatchView v, FootballMatch m, double w)
    {
        double k = OutCubic(P(0.45, 0.45));
        if (k <= 0) return;
        uint chip = v.Tag switch { "kickoff" => 0xFF30D158, "halftime" => 0xFFFF9F0A, "fulltime" => 0xFFE5E5EA, "red" => 0xFFFF3B30, "yellow" => 0xFFFFD60A, "penmiss" => 0xFFFF9F0A, "var" => VarPurple, _ => v.League.Argb };
        double y = 58, x = 16 + (1 - k) * 20;
        dc.PushOpacity(k);
        var lbl = Txt(v.Headline, 11, 800, chip is 0xFFE5E5EA or 0xFFFFD60A ? 0xFF111111 : White);
        bool card = v.Tag is "red" or "yellow", var = v.Tag == "var";
        double cw = lbl.WidthIncludingTrailingWhitespace + (card || var ? 34 : 20);
        dc.DrawRoundedRectangle(B(chip), null, new Rect(x, y, cw, 24), 12, 12);
        double lx = x + 10;
        if (card)
        {
            dc.PushTransform(new RotateTransform(-12, x + 15, y + 12));
            dc.DrawRoundedRectangle(B(v.Tag == "red" ? White : 0xFF111111), null, new Rect(x + 10, y + 5, 10, 14), 2, 2);
            dc.DrawRoundedRectangle(B(v.Tag == "red" ? 0xFFD70015 : 0xFFFFD60A), null, new Rect(x + 11, y + 6, 8, 12), 1.5, 1.5);
            dc.Pop();
            lx = x + 24;
        }
        if (var)
        {
            // the referee's TV screen, traced in the air
            double tr = OutCubic(P(0.5, 0.6));
            var screen = new Rect(x + 8, y + 6, 13, 10);
            dc.DrawGeometry(null, new Pen(B(White), 1.6) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Traced(screen, tr));
            if (tr >= 1) dc.DrawRectangle(B(White), null, new Rect(screen.X + 4.5, screen.Bottom + 1.5, 4, 1.6));
            lx = x + 26;
        }
        dc.DrawText(lbl, new Point(lx, y + 12 - lbl.Height / 2));
        // your guess on the full-time card: green when it scored
        double right = w - 16;
        if (v.Guess.Length > 0)
        {
            bool won = v.Guess.Contains(" +", StringComparison.Ordinal);
            var gt = Txt(v.Guess, 10.5, 750, won ? 0xFF0B0B0B : White, 0, false);
            double gw = gt.WidthIncludingTrailingWhitespace + 18;
            dc.DrawRoundedRectangle(B(won ? 0xFF30D158 : 0x33FFFFFF), null, new Rect(right - gw, y + 2, gw, 20), 10, 10);
            dc.DrawText(gt, new Point(right - gw + 9, y + 12 - gt.Height / 2));
            right -= gw + 8;
        }
        if (!MatchViewLayout.HasTimeline(v)) TextAt(dc, v.Detail, 12.5, x + cw + 10, y + 3, 500, Dim, right - (x + cw + 10), display: false);
        else TextAt(dc, $"{m.Home} v {m.Away}", 12, x + cw + 10, y + 4, 500, Faint, right - (x + cw + 10), display: false);
        dc.Pop();
        if (MatchViewLayout.HasTimeline(v)) DrawTimeline(dc, m, w, v.Tag == "halftime" ? 45 : 90);
    }

    /// <summary>The match as a line from 0' to the end: goals as dots in the scoring team's colour (home above with the scorer's
    /// surname, away below), red cards as small red cards. The line draws itself, then the events pop in one by one.</summary>
    private void DrawTimeline(DrawingContext dc, FootballMatch m, double w, double end)
    {
        double x0 = 22, x1 = w - 22, y = 110;
        double draw = OutCubic(P(0.55, 0.7));
        if (draw <= 0) return;
        var events = m.Goals.Select(g => (Min: MatchViewLayout.MinuteOf(g.Minute), Home: g.ForHome, Label: g.Scorer.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "", Red: false))
            .Concat(m.RedCards.Select(c => (Min: MatchViewLayout.MinuteOf(c.Minute), Home: c.ForHome, Label: "", Red: true)))
            .Where(e => e.Min >= 0).OrderBy(e => e.Min).ToList();
        double span = Math.Max(end, events.Count > 0 ? events.Max(e => e.Min) : end);
        double X(double min) => x0 + (x1 - x0) * Math.Clamp(min / span, 0, 1);
        dc.DrawRoundedRectangle(B(0x33FFFFFF), null, new Rect(x0, y - 1.5, (x1 - x0) * draw, 3), 1.5, 1.5);
        foreach (double mark in end >= 90 ? new double[] { 0, 45, 90 } : new double[] { 0, 45 })
        {
            if (X(mark) > x0 + (x1 - x0) * draw + 1) continue;
            dc.DrawRectangle(B(0x59FFFFFF), null, new Rect(X(mark) - 0.75, y - 4, 1.5, 8));
            TextAt(dc, mark == 0 ? "KO" : mark + "'", 8.5, X(mark), y + (mark == 45 ? -15 : 6), 600, Faint, 0, 0, display: false);
        }
        double lastHomeX = -99, lastAwayX = -99;
        for (int i = 0; i < events.Count; i++)
        {
            var e = events[i];
            double a = OutBack(P(1.0 + i * 0.12, 0.35));
            if (a <= 0) continue;
            double x = X(e.Min);
            uint col = e.Home ? m.HomeArgb : m.AwayArgb;
            dc.PushOpacity(Math.Min(1, a));
            if (e.Red)
            {
                dc.PushTransform(new RotateTransform(-10, x, y));
                dc.DrawRoundedRectangle(B(0xFFE5243B), new Pen(B(0xFF000000), 1), new Rect(x - 3.5, y - 5 * a, 7, 10 * a), 1.5, 1.5);
                dc.Pop();
            }
            else
            {
                dc.DrawEllipse(B(0xFF000000), null, new Point(x, y), 6.5 * a, 6.5 * a);
                dc.DrawEllipse(B(col), new Pen(B(0xE6FFFFFF), 1.2), new Point(x, y), 5 * a, 5 * a);
                // labels alternate sides by team and skip when they'd overlap the previous one of that side
                if (e.Home && x - lastHomeX > 46) { TextAt(dc, e.Label, 9.5, x, y - 21, 650, Dim, 70, 0, false); lastHomeX = x; }
                else if (!e.Home && x - lastAwayX > 46) { TextAt(dc, e.Label, 9.5, x, y + 8, 650, Dim, 70, 0, false); lastAwayX = x; }
            }
            dc.Pop();
        }
    }

    private void DrawPrematch(DrawingContext dc, MatchView v, double w)
    {
        var m = v.Match!;
        double k1 = OutCubic(P(0, 0.4)), k2 = OutCubic(P(0.2, 0.5)), k3 = OutCubic(P(0.45, 0.5));
        // header: competition + countdown
        dc.PushOpacity(k1);
        uint lc = v.League.Argb;
        LeagueChip(dc, v.League, new Point(28, 26), 12);
        TextAt(dc, v.League.Name, 13, 48, 12, 650, White, 220);
        TextAt(dc, "Kick-off " + Formatters.Time(m.StartUtc.ToLocalTime()), 11, 48, 29, 500, Faint, 220, display: false, stat: true);
        TextAt(dc, v.Headline, 9.5, w - 16, 10, 700, Faint, 0, 1);
        string cd = MatchViewLayout.Countdown(m.StartUtc, DateTime.UtcNow);
        TextAt(dc, cd, 27, w - 16, 20, 800, White, 0, 1, stat: true);
        dc.Pop();
        // teams: crest + name, coloured underline growing from the centre
        dc.PushOpacity(k2);
        double y = 62, slide = (1 - k2) * 18;
        void Team(bool home)
        {
            string name = home ? m.Home : m.Away; uint col = home ? m.HomeArgb : m.AwayArgb; var logo = home ? _homeLogo : _awayLogo;
            double lx = home ? 12 - slide : w - 12 - 40 + slide, ly = y - 6;
            if (logo != null)
            {
                double pop = 0.85 + 0.15 * OutBack(P(0.25, 0.5));
                Badge(dc, logo, new Point(lx + 20, ly + 20), 19 * pop, Visible(col));
            }
            else { dc.DrawEllipse(B(col), null, new Point(lx + 20, ly + 20), 18, 18); TextMid(dc, home ? m.HomeTag : m.AwayTag, 10, lx + 20, ly + 20, 800, MatchViewLayout.DarkText(col) ? 0xFF111111 : White); }
            double nx = home ? lx + 48 : lx - 8;
            TextAt(dc, name, 16.5, nx, y + 3, 750, White, w / 2 - 70, home ? -1 : 1);
            double barW = (w / 2 - 70) * OutCubic(P(0.5, 0.6));
            dc.DrawRoundedRectangle(B(col), null, new Rect(home ? nx : nx - barW, y + 30, barW, 3), 1.5, 1.5);
        }
        Team(true); Team(false);
        TextMid(dc, "VS", 11, w / 2, y + 15, 800, Faint);
        dc.Pop();
        // formations, recent form (last five: green win, grey draw, red loss) and your guess
        dc.PushOpacity(k3);
        bool xi = MatchViewLayout.HasLineups(v);
        if (xi)
        {
            TextAt(dc, v.HomeXI?.Formation is { Length: > 0 } hf ? hf : "–", 12, 56, 99, 650, Dim, 120);
            TextAt(dc, v.AwayXI?.Formation is { Length: > 0 } af ? af : "–", 12, w - 56, 99, 650, Dim, 0, 1);
        }
        else if (v.Guess.Length == 0 && v.HomeForm == null) TextMid(dc, v.Detail, 11.5, w / 2, 110, 500, Faint);
        FormDots(dc, v.HomeForm, xi ? 100 : 56, 119, false);
        FormDots(dc, v.AwayForm, xi ? w - 100 : w - 56, 119, true);
        if (v.Guess.Length > 0)
        {
            var gt = Txt(v.Guess, 10.5, 750, White, 0, false);
            double gw = gt.WidthIncludingTrailingWhitespace + 18;
            dc.DrawRoundedRectangle(B(0x2630D158), new Pen(B(0x8030D158), 1), new Rect(w / 2 - gw / 2, 106, gw, 20), 10, 10);
            dc.DrawText(gt, new Point(w / 2 - gt.WidthIncludingTrailingWhitespace / 2, 116 - gt.Height / 2));
        }
        dc.Pop();
        if (!_expanded || !xi) return;
        DrawPitch(dc, v, m, w, 140);
    }

    private const uint VarPurple = 0xFFAF52DE;

    /// <summary>The last five results as dots, oldest to newest reading toward the middle of the card.</summary>
    private void FormDots(DrawingContext dc, IReadOnlyList<char>? form, double x, double cy, bool fromRight)
    {
        if (form is not { Count: > 0 }) return;
        var list = form.TakeLast(5).ToList();
        for (int i = 0; i < list.Count; i++)
        {
            double a = OutBack(P(0.6 + i * 0.06, 0.3));
            if (a <= 0) continue;
            uint c = list[i] switch { 'W' => 0xFF30D158, 'L' => 0xFFFF453A, _ => 0xFF8E8E93 };
            double cx = fromRight ? x - i * 11 - 4 : x + i * 11 + 4;
            dc.DrawEllipse(B(c), null, new Point(cx, cy), 3.6 * a, 3.6 * a);
        }
    }

    /// <summary>
    /// Both starting XIs on a pitch: home attacking right, away attacking left, each player a shirt-coloured disc with the number and
    /// the surname under it, in the lines of the formation (4-3-3, 4-2-3-1...). The lines run out from the goalkeepers one after another.
    /// </summary>
    private void DrawPitch(DrawingContext dc, MatchView v, FootballMatch m, double w, double top)
    {
        double x0 = 16, x1 = w - 16, ph = MatchViewLayout.PitchH, y1 = top + ph;
        var field = new Rect(x0, top, x1 - x0, ph);
        double k = OutCubic(P(0.05, 0.45));
        dc.PushOpacity(k);
        dc.PushClip(new RectangleGeometry(field, 12, 12));
        dc.DrawRectangle(PitchGrass, null, field);
        for (int i = 0; i < 10; i += 2) dc.DrawRectangle(B(0x0DFFFFFF), null, new Rect(x0 + field.Width * i / 10, top, field.Width / 10, ph));   // mowing stripes
        var line = new Pen(B(0x4DFFFFFF), 1);
        double cx = w / 2, cy = top + ph / 2;
        dc.DrawLine(line, new Point(cx, top), new Point(cx, y1));
        dc.DrawEllipse(null, line, new Point(cx, cy), 24, 24);
        dc.DrawEllipse(B(0x66FFFFFF), null, new Point(cx, cy), 1.6, 1.6);
        double bw = 34, bh = ph * 0.56, gw = 12, gh = ph * 0.26;
        dc.DrawRectangle(null, line, new Rect(x0, cy - bh / 2, bw, bh)); dc.DrawRectangle(null, line, new Rect(x1 - bw, cy - bh / 2, bw, bh));
        dc.DrawRectangle(null, line, new Rect(x0, cy - gh / 2, gw, gh)); dc.DrawRectangle(null, line, new Rect(x1 - gw, cy - gh / 2, gw, gh));
        dc.Pop();
        dc.DrawRoundedRectangle(null, line, field, 12, 12);
        dc.Pop();
        Side(v.HomeXI, Visible(m.HomeArgb), true);
        Side(v.AwayXI, Visible(m.AwayArgb), false);

        void Side(TeamLineup? t, uint col, bool home)
        {
            if (t is not { XI.Count: > 0 }) return;
            var places = Lineup.Place(t);
            uint tc = MatchViewLayout.DarkText(col) ? 0xFF111111 : White;
            foreach (var (pl, depth, across) in places)
            {
                // depth 0 = goalkeeper .. 1 = the most advanced line; each half of the pitch belongs to one team
                double px = home ? x0 + 14 + depth * (cx - 46 - x0) : x1 - 14 - depth * (x1 - 46 - cx);
                // facing right, the home side's right flank is the bottom of the pitch; facing left, the away side's is the top
                double py = top + 12 + (home ? 1 - across : across) * (ph - 30);
                double a = OutBack(P(0.25 + depth * 0.45, 0.35));
                if (a <= 0) continue;
                dc.PushOpacity(Math.Min(1, a));
                dc.DrawEllipse(B(0x59000000), null, new Point(px, py + 1), 8.6 * a, 8.6 * a);
                dc.DrawEllipse(B(col), new Pen(B(0xB3FFFFFF), 1), new Point(px, py), 8 * a, 8 * a);
                TextMid(dc, pl.Jersey, 8.5, px, py, 800, tc);
                string surname = Lineup.ShortName(pl.Name);
                TextAt(dc, surname, 8, px, py + 8.5, 650, 0xE6FFFFFF, 52, 0, false);
                dc.Pop();
            }
        }
    }

    private static readonly Brush PitchGrass = Frozen(new LinearGradientBrush(Color.FromRgb(0x14, 0x3D, 0x26), Color.FromRgb(0x0C, 0x2A, 0x19), 90));

    /// <summary>A rectangle drawn round from its top-left corner, <paramref name="frac"/> of the way.</summary>
    private static Geometry Traced(Rect r, double frac)
    {
        frac = C01(frac);
        if (frac <= 0.001) return Geometry.Empty;
        var pts = new[] { r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft, r.TopLeft };
        double total = 2 * (r.Width + r.Height), left = total * frac;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(pts[0], false, false);
            for (int i = 1; i < pts.Length && left > 0; i++)
            {
                double seg = (pts[i] - pts[i - 1]).Length;
                if (left >= seg) { c.LineTo(pts[i], true, true); left -= seg; }
                else { c.LineTo(pts[i - 1] + (pts[i] - pts[i - 1]) * (left / seg), true, true); left = 0; }
            }
        }
        g.Freeze();
        return g;
    }

    private void DrawBoard(DrawingContext dc, MatchView v, double w)
    {
        uint lc = v.League.Argb;
        double k = OutCubic(P(0, 0.35));
        dc.PushOpacity(k);
        LeagueChip(dc, v.League, new Point(29, 25), 13);
        bool pre = v.Tag == "pre";
        TextAt(dc, pre ? "Kick-off soon" : v.League.Name, 14.5, 52, 9, 700, White, 200);
        string sub = pre && v.Rows.Count > 0 ? "in " + MatchViewLayout.Countdown(v.Rows[0].StartUtc, DateTime.UtcNow) + " · " + v.League.Name : v.Detail;
        TextAt(dc, sub, 11.5, 52, 28, 500, Faint, 230, display: false, stat: true);
        dc.Pop();

        int n = MatchViewLayout.BoardRows(v, _expanded);
        double x0 = 16, x1 = w - 16, y0 = MatchViewLayout.BoardHeader;
        for (int i = 0; i < n; i++)
        {
            var m = v.Rows[i];
            double a = OutCubic((_t - 0.15 - i * 0.07) / 0.35);
            if (a <= 0) continue;
            double y = y0 + i * MatchViewLayout.BoardRowH, slide = (1 - a) * 28;
            dc.PushOpacity(a);
            dc.PushTransform(new TranslateTransform(slide, 0));
            // a glass row washed in both teams' colours from the ends, the score bold in the middle, the clock on the right
            const double statusW = 50, rh = 24;
            var row = new Rect(x0, y, x1 - x0, rh);
            double stripR = x1 - statusW;
            double cx = (x0 + stripR) / 2, cy = y + rh / 2;
            dc.DrawRoundedRectangle(m.Live ? RowLive : RowGlass, m.Live ? RowLiveEdge : RowEdge, row, 10, 10);
            dc.PushClip(new RectangleGeometry(row, 10, 10));
            dc.DrawRectangle(Wash(Visible(m.HomeArgb), true, 0.34), null, new Rect(x0, y, (stripR - x0) * 0.4, rh));
            dc.DrawRectangle(Wash(Visible(m.AwayArgb), false, 0.34), null, new Rect(stripR - (stripR - x0) * 0.4, y, (stripR - x0) * 0.4, rh));
            dc.Pop();
            dc.DrawRectangle(B(0x14FFFFFF), null, new Rect(stripR, y + 5, 1, rh - 10));
            var hl = Logo(m.HomeId); var al = Logo(m.AwayId);
            var hc = new Point(x0 + 15, cy); var ac = new Point(stripR - 15, cy);
            if (hl != null) Badge(dc, hl, hc, 9, Visible(m.HomeArgb)); else NoCrest(dc, hc, 6.5, Visible(m.HomeArgb), "");
            if (al != null) Badge(dc, al, ac, 9, Visible(m.AwayArgb)); else NoCrest(dc, ac, 6.5, Visible(m.AwayArgb), "");
            double hx = x0 + 30, ax = stripR - 30, nameW = cx - 30 - hx;
            // after the final whistle the winner reads bold and the loser steps back
            bool hw = m.Finished && m.HomeScore > m.AwayScore, aw = m.Finished && m.AwayScore > m.HomeScore;
            TextV(dc, m.Home, 12.5, hx, cy, hw ? 750 : 600, aw ? Dim : White, -1, nameW);
            TextV(dc, m.Away, 12.5, ax, cy, aw ? 750 : 600, hw ? Dim : White, 1, nameW);
            if (m.State == "pre")
            {
                string when = pre ? MatchViewLayout.Countdown(m.StartUtc, DateTime.UtcNow) : Formatters.Time(m.StartUtc.ToLocalTime());
                var ft = Txt(when, 11.5, 700, Dim, stat: true);
                double pw = ft.WidthIncludingTrailingWhitespace + 14;
                dc.DrawRoundedRectangle(B(0x1AFFFFFF), null, new Rect(cx - pw / 2, cy - 9, pw, 18), 9, 9);
                dc.DrawText(ft, new Point(cx - ft.WidthIncludingTrailingWhitespace / 2, cy - ft.Height / 2));
            }
            else
            {
                TextV(dc, m.HomeScore.ToString(CultureInfo.InvariantCulture), 15, cx - 8, cy, 800, aw ? Dim : White, 1);
                TextV(dc, m.AwayScore.ToString(CultureInfo.InvariantCulture), 15, cx + 8, cy, 800, hw ? Dim : White, -1);
                dc.DrawRoundedRectangle(B(0x73FFFFFF), null, new Rect(cx - 2.5, cy - 0.8, 5, 1.6), 0.8, 0.8);
            }
            double sx = x1 - statusW / 2;
            if (m.Live && !m.HalfTime)
            {
                var ft = Txt(m.Clock, 11, 750, LiveText, stat: true);
                double tw = ft.WidthIncludingTrailingWhitespace, lx = sx - (tw + 9) / 2;
                double pa = 0.55 + 0.45 * (0.5 + 0.5 * Math.Sin(_t * 4.2));
                dc.DrawEllipse(B(Alpha(LiveRed, pa)), null, new Point(lx + 2.5, cy), 2.6, 2.6);
                dc.DrawText(ft, new Point(lx + 9, cy - ft.Height / 2));
            }
            else if (m.State != "pre") TextV(dc, m.HalfTime ? "HT" : m.Finished ? "FT" : m.Status, 11, sx, cy, 750, m.HalfTime ? 0xFFFF9F0A : Faint, 0);
            else if (!pre) TextV(dc, MatchViewLayout.StartsIn(m.StartUtc, DateTime.UtcNow), 10.5, sx, cy, 650, Faint, 0, stat: true);
            dc.Pop(); dc.Pop();
        }
        if (v.Rows.Count > n)
            TextAt(dc, $"+{v.Rows.Count - n} more", 10.5, x1 - 4, y0 + n * MatchViewLayout.BoardRowH + 1, 600, Faint, 0, 1, display: false);
    }

    private static readonly Brush RowGlass = Frozen(new LinearGradientBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF), 90));
    private static readonly Brush RowLive = Frozen(new LinearGradientBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF), 90));
    private static readonly Pen RowEdge = Frozen(new Pen(B(0x12FFFFFF), 1));
    private static readonly Pen RowLiveEdge = Frozen(new Pen(B(0x52FF375F), 1));

    /// <summary>The competition's mark in a header: a round chip in its colour with its short name.</summary>
    private void LeagueChip(DrawingContext dc, League lg, Point c, double r)
    {
        uint lc = lg.Argb;
        dc.DrawEllipse(Glow(lc, 0.45), null, c, r * 1.5, r * 1.5);
        dc.DrawEllipse(Frozen(new LinearGradientBrush(Color.FromRgb((byte)(Shade(lc, 1.2) >> 16), (byte)(Shade(lc, 1.2) >> 8), (byte)Shade(lc, 1.2)),
            Color.FromRgb((byte)(Shade(lc, 0.7) >> 16), (byte)(Shade(lc, 0.7) >> 8), (byte)Shade(lc, 0.7)), 90)), new Pen(B(0x33FFFFFF), 1), c, r, r);
        TextMid(dc, lg.Short, lg.Short.Length > 3 ? r * 0.55 : r * 0.72, c.X, c.Y, 800, MatchViewLayout.DarkText(lc) ? 0xFF111111 : White);
    }

    /// <summary>League table like on TV: zone strip (Champions League places in the competition colour, relegation in red), rank,
    /// crest, team, played, goal difference and points; rows slide in one after another.</summary>
    private void DrawTable(DrawingContext dc, MatchView v, double w)
    {
        uint lc = v.League.Argb;
        double k = OutCubic(P(0, 0.35));
        dc.PushOpacity(k);
        LeagueChip(dc, v.League, new Point(29, 25), 13);
        TextAt(dc, v.Tag == "live" ? v.League.Name + " · live" : v.League.Name, 14.5, 52, 9, 700, White, 220);
        TextAt(dc, v.Detail, 11.5, 52, 28, 500, v.Tag == "live" ? LiveText : Faint, 260, display: false, stat: true);
        double xP = w - 104, xGd = w - 66, xPts = w - 22, y0 = MatchViewLayout.BoardHeader;
        TextAt(dc, "#", 9.5, 24, y0 - 2, 700, Faint, 0, 0, false);
        TextAt(dc, "TEAM", 9.5, 64, y0 - 2, 700, Faint, 0, -1, false);
        TextAt(dc, "P", 9.5, xP, y0 - 2, 700, Faint, 0, 0, false);
        TextAt(dc, "GD", 9.5, xGd, y0 - 2, 700, Faint, 0, 0, false);
        TextAt(dc, "PTS", 9.5, xPts, y0 - 2, 700, Faint, 0, 0, false);
        dc.Pop();
        var rows = v.Table ?? Array.Empty<TableRow>();
        int n = MatchViewLayout.TableRows(v, _expanded), total = rows.Count;
        for (int i = 0; i < n; i++)
        {
            var r = rows[i];
            double a = OutCubic((_t - 0.1 - i * 0.045) / 0.3);
            if (a <= 0) continue;
            double y = y0 + 16 + i * MatchViewLayout.TableRowH;
            dc.PushOpacity(a);
            dc.PushTransform(new TranslateTransform((1 - a) * 22, 0));
            if (i % 2 == 0) dc.DrawRoundedRectangle(B(0x0DFFFFFF), null, new Rect(14, y - 1, w - 28, MatchViewLayout.TableRowH - 1), 5, 5);
            uint zone = r.Rank <= 4 ? lc : total >= 18 && r.Rank > total - 3 ? 0xFFFF453Au : 0;
            if (zone != 0) dc.DrawRoundedRectangle(B(zone), null, new Rect(14, y + 2, 3, MatchViewLayout.TableRowH - 7), 1.5, 1.5);
            TextAt(dc, r.Rank.ToString(CultureInfo.InvariantCulture), 11.5, 24, y + 1, 700, r.Rank <= 4 ? White : Dim, 0, 0);
            double nx = 40;
            // as it stands: who is playing now, and who moved up or down
            if (r.Live) dc.DrawRoundedRectangle(B(0x1FFF375F), null, new Rect(14, y - 1, w - 28, MatchViewLayout.TableRowH - 1), 5, 5);
            if (r.Move != 0)
            {
                bool up = r.Move > 0;
                double ax = xP - 34, ay = y + 9.5;
                var tri = new StreamGeometry();
                using (var c = tri.Open())
                {
                    c.BeginFigure(new Point(ax - 4, up ? ay + 2.5 : ay - 2.5), true, true);
                    c.LineTo(new Point(ax + 4, up ? ay + 2.5 : ay - 2.5), false, false);
                    c.LineTo(new Point(ax, up ? ay - 3.5 : ay + 3.5), false, false);
                }
                tri.Freeze();
                dc.DrawGeometry(B(up ? 0xFF30D158 : 0xFFFF453A), null, tri);
                TextAt(dc, Math.Abs(r.Move).ToString(CultureInfo.InvariantCulture), 9.5, ax + 6, y + 2.5, 750, up ? 0xFF30D158 : 0xFFFF453A);
            }
            if (Logo(r.TeamId) is { } crest) Badge(dc, crest, new Point(nx + 8.5, y + 9.5), 8.5, 0xFF8E8E93);
            else dc.DrawEllipse(B(0x26FFFFFF), null, new Point(nx + 8.5, y + 9.5), 7, 7);
            TextAt(dc, r.Team, 12, nx + 24, y + 1, r.Live ? 700 : 600, White, xP - (nx + 24) - (r.Move != 0 ? 46 : 16));
            if (r.Live) { double la = 0.55 + 0.45 * (0.5 + 0.5 * Math.Sin(_t * 4.2)); dc.DrawEllipse(B(Alpha(LiveRed, la)), null, new Point(nx + 20, y + 4), 2.4, 2.4); }
            TextAt(dc, r.Played.ToString(CultureInfo.InvariantCulture), 11.5, xP, y + 1, 500, Dim, 0, 0);
            TextAt(dc, (r.GoalDiff > 0 ? "+" : "") + r.GoalDiff.ToString(CultureInfo.InvariantCulture), 11.5, xGd, y + 1, 500, Dim, 0, 0);
            TextAt(dc, r.Points.ToString(CultureInfo.InvariantCulture), 12.5, xPts, y, 800, White, 0, 0);
            dc.Pop(); dc.Pop();
        }
    }

    private static Geometry Arc(Point c, double r, double frac)
    {
        frac = C01(frac);
        if (frac <= 0.001) return Geometry.Empty;
        if (frac >= 0.999) return new EllipseGeometry(c, r, r);
        double a0 = -Math.PI / 2, a1 = a0 + Math.PI * 2 * frac;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(c.X + r * Math.Cos(a0), c.Y + r * Math.Sin(a0)), false, false);
            ctx.ArcTo(new Point(c.X + r * Math.Cos(a1), c.Y + r * Math.Sin(a1)), new Size(r, r), 0, frac > 0.5, SweepDirection.Clockwise, true, true);
        }
        g.Freeze();
        return g;
    }
}
