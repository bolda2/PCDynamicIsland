using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// Broadcast-style match card, drawn directly (no XAML tree): a TV score bug that wipes in, the scoring side's digit rolling over,
/// a GOAL banner sweeping across in the competition colour, then the scorer's photo inside a ring in the team colour.
/// Also: kick-off / half-time / full-time / red card strip, the pre-match countdown with both starting XIs, and a league
/// scoreboard of mini score bugs that slide in one after another. Runs frames only while something moves.
/// </summary>
public sealed class MatchBoard : FrameworkElement
{
    private MatchView? _v;
    private bool _expanded, _reduced, _running;
    private string _key = "";
    private double _t;
    private TimeSpan _last, _lastDraw;
    private ImageSource? _photo, _homeLogo, _awayLogo;
    private readonly Dictionary<string, ImageSource> _teamLogos = new();

    /// <summary>Crest of any team (scoreboard rows); kept across refreshes.</summary>
    public void SetTeamLogo(string teamId, ImageSource img) { _teamLogos[teamId] = img; if (!_running) UpdateRunning(); InvalidateVisual(); }
    public bool HasTeamLogo(string teamId) => _teamLogos.ContainsKey(teamId);
    private ImageSource? Logo(string id) => id.Length > 0 && _teamLogos.TryGetValue(id, out var i) ? i : null;

    /// <summary>A crest on a light disc: many crests are navy / black on transparent and would vanish on the black island.</summary>
    private static void Crest(DrawingContext dc, ImageSource img, Point c, double r)
    {
        dc.DrawEllipse(B(0xF5FFFFFF), new Pen(B(0x26000000), 0.8), c, r, r);
        Img(dc, img, new Rect(c.X - r * 0.78, c.Y - r * 0.78, r * 1.56, r * 1.56));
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
        IsVisibleChanged += (_, _) => UpdateRunning();
        Unloaded += (_, _) => { if (_running) { _running = false; CompositionTarget.Rendering -= OnFrame; } };
    }

    public ImageSource? Photo { get => _photo; set { _photo = value; _photoAt = _reduced ? -1 : _t; if (!_running) UpdateRunning(); InvalidateVisual(); } }
    public ImageSource? HomeLogo { get => _homeLogo; set { _homeLogo = value; InvalidateVisual(); } }
    public ImageSource? AwayLogo { get => _awayLogo; set { _awayLogo = value; InvalidateVisual(); } }

    /// <summary>Shows a view; a different match / moment replays the intro, a refresh of the same one keeps its timeline.</summary>
    public void Set(MatchView? v, bool expanded, bool reduced)
    {
        string key = v == null ? "" : $"{v.Kind}|{v.Tag}|{v.Match?.Id}|{v.Match?.HomeScore}-{v.Match?.AwayScore}|{v.League.Id}|{v.Rows.Count}|{v.Goal?.Scorer}|{v.Match?.HomeId}|{v.Match?.AwayId}|{v.Table?.Count}";
        if (key != _key) { _key = key; _t = 0; _photo = null; _photoAt = -1; _homeLogo = _awayLogo = null; _texts.Clear(); _confetti = null; }
        _v = v; _expanded = expanded; _reduced = reduced;
        Visibility = v == null ? Visibility.Collapsed : Visibility.Visible;
        if (reduced) _t = 99;
        UpdateRunning();
        InvalidateVisual();
    }

    private void UpdateRunning()
    {
        bool run = _v != null && !_reduced && IsVisible;
        if (run == _running) return;
        _running = run;
        if (run) { _last = TimeSpan.Zero; CompositionTarget.Rendering += OnFrame; }
        else CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last || (_last != TimeSpan.Zero && (now - _last).TotalMilliseconds < FrameGate.MinMs)) return;
        double dt = _last == TimeSpan.Zero ? 0.016 : Math.Min(0.05, (now - _last).TotalSeconds);
        _last = now; _t += dt;
        // full frame rate during the intro; afterwards only what still moves: live dot (20 fps), countdown (4 fps)
        bool intro = _t < IntroEnd || (_photoAt >= 0 && _t - _photoAt < 0.8);
        double minGap = intro ? 0 : NeedsPulse ? 0.05 : _v?.Kind == MatchViewKind.Prematch || _v?.Tag == "pre" ? 0.25 : double.PositiveInfinity;
        if (double.IsPositiveInfinity(minGap)) { InvalidateVisual(); _running = false; CompositionTarget.Rendering -= OnFrame; return; }
        if ((now - _lastDraw).TotalSeconds < minGap) return;
        _lastDraw = now;
        InvalidateVisual();
    }

    /// <summary>How long the card's own motion lasts (full frame rate until then).</summary>
    private double IntroEnd => _v == null ? 0 : _v.Kind == MatchViewKind.Goal ? 4.9 : MatchViewLayout.HasStats(_v) ? MatchViewLayout.FlipAt(_v) + 1.8 : 3.4;
    private List<Confetti.Piece>? _confetti;

    private bool NeedsPulse => _v != null && (_v.Match is { Live: true } || _v.Rows.Any(r => r.Live));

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

    private FormattedText Txt(string s, double size, int weight = 600, uint color = White, double maxW = 0, bool display = true)
    {
        var k = (s + "\u0001" + maxW, size, weight, color);
        if (_texts.TryGetValue(k, out var ft)) return ft;
        var face = new Typeface(display ? Display : TextFont, FontStyles.Normal, FontWeight.FromOpenTypeWeight(weight), FontStretches.Normal);
        ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, B(color), 1.25);
        if (maxW > 0) { ft.MaxTextWidth = maxW; ft.MaxLineCount = 1; ft.Trimming = TextTrimming.CharacterEllipsis; }
        if (_texts.Count > 400) _texts.Clear();
        _texts[k] = ft;
        return ft;
    }

    private void TextAt(DrawingContext dc, string s, double size, double x, double y, int weight = 600, uint color = White, double maxW = 0, int align = -1, bool display = true)
    {
        var ft = Txt(s, size, weight, color, maxW, display);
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
            default: DrawBoard(dc, v, w); break;
        }
    }

    /// <summary>The TV score bug: competition tab | home block | score box | away block | clock tab. <paramref name="reveal"/> wipes it in.</summary>
    private void ScoreBug(DrawingContext dc, MatchView v, FootballMatch m, double cx, double y, double reveal, int rollSide, double roll, double flash)
    {
        const double H = 34, Tab = 34, Team = 92, Score = 72, Clock = 54;
        double total = Tab + Team + Score + Team + Clock, x = cx - total / 2;
        if (reveal <= 0) return;
        dc.PushClip(new RectangleGeometry(new Rect(x - 1, y - 2, (total + 2) * OutCubic(reveal), H + 4)));
        dc.PushTransform(new TranslateTransform(0, (1 - OutCubic(reveal)) * -6));
        dc.DrawRoundedRectangle(B(BugBg), new Pen(B(0x26FFFFFF), 1), new Rect(x, y, total, H), 8, 8);
        // competition tab
        uint lc = v.League.Argb;
        dc.PushClip(new RectangleGeometry(new Rect(x, y, total, H), 8, 8));
        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb((byte)(lc >> 16), (byte)(lc >> 8), (byte)lc), Color.FromRgb((byte)((Shade(lc, 0.7) >> 16) & 0xFF), (byte)((Shade(lc, 0.7) >> 8) & 0xFF), (byte)(Shade(lc, 0.7) & 0xFF)), 90), null, new Rect(x, y, Tab, H));
        TextMid(dc, v.League.Short, v.League.Short.Length > 3 ? 9 : 11.5, x + Tab / 2, y + H / 2, 800, MatchViewLayout.DarkText(lc) ? 0xFF111111 : White);
        // home / away blocks
        void Block(double bx, uint col, string tag, ImageSource? logo, bool home)
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb((byte)(col >> 16), (byte)(col >> 8), (byte)col),
                Color.FromRgb((byte)((Shade(col, 0.72) >> 16) & 0xFF), (byte)((Shade(col, 0.72) >> 8) & 0xFF), (byte)(Shade(col, 0.72) & 0xFF)), 90), null, new Rect(bx, y, Team, H));
            uint tc = MatchViewLayout.DarkText(col) ? 0xFF111111 : White;
            double lx = home ? bx + 5 : bx + Team - 33;
            if (logo != null)
            {
                // the crest is the star of the block: big, on a light disc so dark crests still read on the team colour
                dc.DrawEllipse(B(0xF2FFFFFF), new Pen(B(0x33000000), 1), new Point(lx + 14, y + H / 2), 14, 14);
                Img(dc, logo, new Rect(lx + 2.5, y + H / 2 - 11.5, 23, 23));
            }
            double tx = logo != null ? (home ? bx + 36 + (Team - 36) / 2 : bx + (Team - 36) / 2) : bx + Team / 2;
            TextMid(dc, tag, 14.5, tx, y + H / 2, 800, tc);
        }
        Block(x + Tab, m.HomeArgb, m.HomeTag, _homeLogo, true);
        Block(x + Tab + Team + Score, m.AwayArgb, m.AwayTag, _awayLogo, false);
        // score box (flashes in the competition colour, scoring digit rolls up)
        var sb = new Rect(x + Tab + Team, y, Score, H);
        dc.DrawRectangle(B(ScoreBg), null, sb);
        if (flash > 0) dc.DrawRectangle(B(Alpha(lc, flash * 0.85)), null, sb);
        double mid = sb.X + Score / 2;
        dc.DrawRectangle(B(0x59FFFFFF), null, new Rect(mid - 3.5, y + H / 2 - 1, 7, 2));
        dc.PushClip(new RectangleGeometry(sb));
        void Digit(int now, int before, double dx, bool rolling)
        {
            if (rolling && roll < 1 && before >= 0)
            {
                double k = OutBack(roll);
                TextMid(dc, before.ToString(CultureInfo.InvariantCulture), 19, dx, y + H / 2 - k * H, 800);
                TextMid(dc, now.ToString(CultureInfo.InvariantCulture), 19, dx, y + H / 2 + (1 - k) * H, 800);
            }
            else TextMid(dc, now.ToString(CultureInfo.InvariantCulture), 19, dx, y + H / 2, 800);
        }
        bool pre = m.State == "pre";
        if (pre) TextMid(dc, m.StartUtc.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture), 15, mid, y + H / 2, 700);
        else
        {
            Digit(m.HomeScore, v.PrevHome, mid - 17, rollSide == 1);
            Digit(m.AwayScore, v.PrevAway, mid + 17, rollSide == 2);
        }
        dc.Pop();
        // clock tab
        var ct = new Rect(x + total - Clock, y, Clock, H);
        dc.DrawRectangle(B(0x1FFFFFFF), null, ct);
        string clock = m.Live ? (m.HalfTime ? "HT" : m.Clock) : m.Finished ? "FT" : pre ? "KO" : m.Status;
        if (m.Live && !m.HalfTime) { LiveDot(dc, ct.X + 11, y + H / 2); TextMid(dc, clock, 13, ct.X + 11 + (Clock - 11) / 2 + 2, y + H / 2, 700); }
        else TextMid(dc, clock, 13, ct.X + Clock / 2, y + H / 2, 700, Dim);
        // glass highlight + one shine across the bug as it lands
        dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF), Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 90), null, new Rect(x, y, total, H / 2));
        double sp = P(0.35, 0.7);
        if (sp is > 0 and < 1)
        {
            double sx = x - 40 + (total + 80) * sp;
            var shine = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0, 255, 255, 255), 0), new(Color.FromArgb(0x55, 255, 255, 255), 0.5), new(Color.FromArgb(0, 255, 255, 255), 1) }, 0);
            dc.PushTransform(new SkewTransform(-20, 0, sx, y));
            dc.DrawRectangle(shine, null, new Rect(sx - 20, y, 40, H));
            dc.Pop();
        }
        dc.Pop(); // clip rounded
        dc.Pop(); dc.Pop();
    }

    // goal sequence (seconds): score bug 0-0.45, digit rolls 0.6, the scoring crest flies out of the bug to the centre 0.75-1.25,
    // lands with a shock wave and confetti in the team's colours 1.25, GOAL banner 1.5-2.6 while the crest flies on to the scorer's badge,
    // scorer photo, name and minute from 2.4
    private const double FlyOut = 0.75, Land = 1.25, BannerIn = 1.5, FlyOn = 1.55, Badge = 2.0, Scorer = 2.4;

    private void DrawGoal(DrawingContext dc, MatchView v, double w)
    {
        var m = v.Match!; var g = v.Goal;
        bool home = g?.ForHome ?? true;
        uint teamC = home ? m.HomeArgb : m.AwayArgb;
        double h = ActualHeight;
        ScoreBug(dc, v, m, w / 2, 12, P(0, 0.45), home ? 1 : 2, P(0.6, 0.5), Math.Max(0, 1 - P(0.6, 0.8)) * (_t >= 0.6 ? 1 : 0));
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
        bool mine = v.Tag == "mine";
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
            // letters drift together as the band arrives
            const string word = "GOAL!";
            double spacing = 4 + 22 * (1 - OutCubic(P(BannerIn + 0.1, 0.5))), size = 36;
            uint tc = MatchViewLayout.DarkText(lc) ? 0xFF111111 : White;
            double tw = word.Sum(c => Txt(c.ToString(), size, 900, tc).WidthIncludingTrailingWhitespace) + spacing * (word.Length - 1);
            double lx = left + w / 2 - tw / 2;
            foreach (char c in word)
            {
                var ft = Txt(c.ToString(), size, 900, tc);
                dc.DrawText(ft, new Point(lx, by + bh / 2 - ft.Height / 2));
                lx += ft.WidthIncludingTrailingWhitespace + spacing;
            }
        }

        // scorer: photo in a ring drawn in the team colour, name and minute sliding in
        double sp = P(Scorer, 0.55);
        double cx = 52, cy = 88, r = 27 * (0.6 + 0.4 * OutBack(sp));
        if (sp > 0)
        {
            dc.PushOpacity(C01(sp * 2));
            dc.DrawEllipse(B(Shade(teamC, 0.55)), null, new Point(cx, cy), r, r);
            if (_photo != null)
            {
                double fade = _photoAt < 0 ? 1 : C01((_t - _photoAt) / 0.5);
                dc.PushClip(new EllipseGeometry(new Point(cx, cy), r - 2.5, r - 2.5));
                dc.PushOpacity(fade);
                double iw = _photo.Width, ih = _photo.Height, d = (r - 2.5) * 2, k = Math.Max(d / iw, d / ih);
                dc.DrawImage(_photo, new Rect(cx - iw * k / 2, cy - (r - 2.5) - Math.Max(0, ih * k - d) * 0.08, iw * k, ih * k));
                dc.Pop(); dc.Pop();
            }
            else TextMid(dc, MatchViewLayout.Initials(g?.Scorer ?? ""), 17, cx, cy, 800, MatchViewLayout.DarkText(teamC) ? 0xFF111111 : White);
            dc.DrawGeometry(null, new Pen(B(teamC), 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(new Point(cx, cy), r, OutCubic(P(Scorer + 0.15, 0.7))));
            dc.Pop();

            double tx = 92 + (1 - OutCubic(P(Scorer + 0.1, 0.5))) * 26;
            dc.PushOpacity(P(Scorer + 0.1, 0.4));
            string name = (g?.Scorer ?? "") + (g?.OwnGoal == true ? " (OG)" : g?.Penalty == true ? " (pen)" : "");
            TextAt(dc, name, 19, tx, 64, 750, White, w - tx - 18);
            TextAt(dc, v.Detail, 12.5, tx, 90, 500, Dim, w - tx - 18, display: false);
            dc.Pop();
            dc.PushOpacity(P(Scorer + 0.45, 0.5));
            TextAt(dc, v.League.Name.ToUpperInvariant(), 9.5, w - 16, 112, 700, Faint, 0, 1);
            dc.Pop();
        }

        // confetti in the scoring team's colours, fired from both bottom corners as the crest lands
        double ct = _t - Land;
        if (ct > 0 && ct < 3.4 && !_reduced && h > 0)
        {
            _confetti ??= Confetti.Burst(mine ? 110 : 64, w, h, _key.GetHashCode());
            // a near-white kit (Real Madrid) gets gold and the competition colour so the confetti still sparkles
            uint[] cols = MatchViewLayout.DarkText(teamC) ? new[] { teamC, 0xFFFEBE10u, v.League.Argb, Shade(teamC, 0.8) } : new[] { teamC, Shade(teamC, 1.45), Shade(teamC, 0.62), 0xFFFFFFFFu };
            double fade = ct < 2.6 ? 1 : 1 - (ct - 2.6) / 0.8;
            dc.PushOpacity(Math.Max(0, fade));
            foreach (var p in _confetti)
            {
                var (x, y) = Confetti.At(p, ct);
                if (y > h + 8 || x < -8 || x > w + 8) continue;
                double flip = Math.Cos(ct * (4 + Math.Abs(p.Spin)) + p.Phase);       // paper turning over in 3D
                dc.PushTransform(new RotateTransform(p.Spin * ct * 40 + p.Phase * 57, x, y));
                dc.DrawRectangle(B(Shade(cols[p.Color], 0.75 + 0.25 * Math.Round(Math.Abs(flip) * 4) / 4)), null,
                    new Rect(x - p.Size / 2 * Math.Abs(flip), y - p.Size * 0.8, Math.Max(0.6, p.Size * Math.Abs(flip)), p.Size * 1.6));
                dc.Pop();
            }
            dc.Pop();
        }

        // the crest: out of the score bug, spinning to the centre, then on to the scorer's badge
        if (crest == null) return;
        double bugX = w / 2 - 172 + (home ? 53 : 271), bugY = 29;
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
            double k = OutCubic(P(FlyOn, Badge - FlyOn));
            pos = new Point(centre.X + (badge.X - centre.X) * k, centre.Y + (badge.Y - centre.Y) * k - Math.Sin(k * Math.PI) * 22);
            cr = 30 + (11.5 - 30) * k;
            if (_t >= Badge) cr = 11.5 * (1 + 0.25 * Math.Sin(C01((_t - Badge) / 0.3) * Math.PI));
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
        ScoreBug(dc, v, m, w / 2, 12, P(0, 0.45), 0, 1, 0);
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
        TextAt(dc, "MATCH STATS", 9.5, w / 2, 52, 750, Faint, 0, 0, false);
        var stats = v.Stats!;
        int n = MatchViewLayout.StatRows(v);
        double x0 = 74, x1 = w - 74;
        for (int i = 0; i < n; i++)
        {
            var st = stats[i];
            double k = OutCubic((_t - t0 - 0.1 - i * 0.08) / 0.55);
            if (k <= 0) continue;
            double y = 66 + i * MatchViewLayout.StatRowH;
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
        uint chip = v.Tag switch { "kickoff" => 0xFF30D158, "halftime" => 0xFFFF9F0A, "fulltime" => 0xFFE5E5EA, "red" => 0xFFFF3B30, "yellow" => 0xFFFFD60A, "penmiss" => 0xFFFF9F0A, _ => v.League.Argb };
        double y = 58, x = 16 + (1 - k) * 20;
        dc.PushOpacity(k);
        var lbl = Txt(v.Headline, 11, 800, chip is 0xFFE5E5EA or 0xFFFFD60A ? 0xFF111111 : White);
        bool card = v.Tag is "red" or "yellow";
        double cw = lbl.WidthIncludingTrailingWhitespace + (card ? 34 : 20);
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
        dc.DrawText(lbl, new Point(lx, y + 12 - lbl.Height / 2));
        if (!MatchViewLayout.HasTimeline(v)) TextAt(dc, v.Detail, 12.5, x + cw + 10, y + 3, 500, Dim, w - (x + cw + 10) - 16, display: false);
        else TextAt(dc, $"{m.Home} v {m.Away}", 12, x + cw + 10, y + 4, 500, Faint, w - (x + cw + 10) - 16, display: false);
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
        dc.DrawRoundedRectangle(B(lc), null, new Rect(16, 14, 24, 24), 7, 7);
        TextMid(dc, v.League.Short, v.League.Short.Length > 3 ? 7.5 : 9.5, 28, 26, 800, MatchViewLayout.DarkText(lc) ? 0xFF111111 : White);
        TextAt(dc, v.League.Name, 13, 48, 12, 650, White, 220);
        TextAt(dc, "Kick-off " + m.StartUtc.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture), 11, 48, 29, 500, Faint, 220, display: false);
        TextAt(dc, v.Headline, 9.5, w - 16, 10, 700, Faint, 0, 1);
        string cd = MatchViewLayout.Countdown(m.StartUtc, DateTime.UtcNow);
        TextAt(dc, cd, 27, w - 16, 20, 800, White, 0, 1);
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
                dc.DrawEllipse(B(Alpha(col, 0.55)), null, new Point(lx + 20, ly + 20), 23 * pop, 23 * pop);
                Crest(dc, logo, new Point(lx + 20, ly + 20), 20 * pop);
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
        // formations
        dc.PushOpacity(k3);
        bool xi = MatchViewLayout.HasLineups(v);
        if (xi)
        {
            TextAt(dc, v.HomeXI?.Formation is { Length: > 0 } hf ? hf : "–", 12, 56, 101, 650, Dim, 120);
            TextAt(dc, v.AwayXI?.Formation is { Length: > 0 } af ? af : "–", 12, w - 56, 101, 650, Dim, 0, 1);
        }
        else TextMid(dc, v.Detail, 11.5, w / 2, 110, 500, Faint);
        dc.Pop();
        if (!_expanded || !xi) return;
        // starting XIs, two columns, rows dropping in one after another
        double top = 140;
        dc.DrawRectangle(B(0x1AFFFFFF), null, new Rect(16, top - 8, w - 32, 1));
        TextAt(dc, "STARTING XI", 9.5, w / 2, top - 4, 750, Faint, 0, 0);
        void Column(TeamLineup? t, double x0, uint col, bool right)
        {
            if (t == null) return;
            for (int i = 0; i < t.XI.Count && i < 11; i++)
            {
                double a = OutCubic((_t - 0.1 - i * 0.04) / 0.3);
                if (a <= 0) continue;
                double yy = top + 14 + i * MatchViewLayout.XiLineH;
                var p = t.XI[i];
                dc.PushOpacity(a);
                double nx = right ? x0 - (1 - a) * 10 : x0 + (1 - a) * 10;
                double chipX = right ? nx - 22 : nx;
                dc.DrawRoundedRectangle(B(Alpha(col, 0.9)), null, new Rect(chipX, yy + 1, 22, 13), 4, 4);
                TextMid(dc, p.Jersey, 9, chipX + 11, yy + 7.5, 800, MatchViewLayout.DarkText(col) ? 0xFF111111 : White);
                TextAt(dc, p.Name, 11.5, right ? chipX - 6 : chipX + 28, yy - 1, 500, 0xE6FFFFFF, w / 2 - 70, right ? 1 : -1, display: false);
                dc.Pop();
            }
        }
        Column(v.HomeXI, 16, m.HomeArgb, false);
        Column(v.AwayXI, w - 16, m.AwayArgb, true);
    }

    private void DrawBoard(DrawingContext dc, MatchView v, double w)
    {
        uint lc = v.League.Argb;
        double k = OutCubic(P(0, 0.35));
        dc.PushOpacity(k);
        dc.DrawRoundedRectangle(B(lc), null, new Rect(16, 12, 26, 26), 7, 7);
        TextMid(dc, v.League.Short, v.League.Short.Length > 3 ? 8 : 10, 29, 25, 800, MatchViewLayout.DarkText(lc) ? 0xFF111111 : White);
        bool pre = v.Tag == "pre";
        TextAt(dc, pre ? "Kick-off soon" : v.League.Name, 14.5, 52, 9, 700, White, 200);
        string sub = pre && v.Rows.Count > 0 ? "in " + MatchViewLayout.Countdown(v.Rows[0].StartUtc, DateTime.UtcNow) + " · " + v.League.Name : v.Detail;
        TextAt(dc, sub, 11.5, 52, 28, 500, Faint, 230, display: false);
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
            dc.DrawRoundedRectangle(B(m.Live ? 0x24FFFFFFu : 0x14FFFFFFu), null, new Rect(x0, y, x1 - x0, 24), 7, 7);
            const double statusW = 46;
            double stripR = x1 - statusW - 6;
            double cx = (x0 + stripR) / 2;
            var hl = Logo(m.HomeId); var al = Logo(m.AwayId);
            // a colour strip only stands in for a crest that isn't there (with a crest it read as a stray bar)
            if (hl == null) dc.DrawRoundedRectangle(B(m.HomeArgb), null, new Rect(x0 + 4, y + 4, 3.5, 16), 1.5, 1.5);
            if (al == null) dc.DrawRoundedRectangle(B(m.AwayArgb), null, new Rect(stripR - 7.5, y + 4, 3.5, 16), 1.5, 1.5);
            double hx = x0 + 14, ax = stripR - 14;
            if (hl != null) { Crest(dc, hl, new Point(hx + 7, y + 12), 9.5); hx += 21; }
            if (al != null) { Crest(dc, al, new Point(ax - 7, y + 12), 9.5); ax -= 21; }
            double nameW = cx - 38 - hx - 4;
            TextAt(dc, m.Home, 12.5, hx, y + 3, 600, White, nameW);
            TextAt(dc, m.Away, 12.5, ax, y + 3, 600, White, nameW, 1);
            dc.DrawRoundedRectangle(B(0xFF0B0B0E), null, new Rect(cx - 32, y + 2, 64, 20), 6, 6);
            string center = m.State == "pre" ? (pre ? MatchViewLayout.Countdown(m.StartUtc, DateTime.UtcNow) : m.StartUtc.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture))
                : $"{m.HomeScore}  –  {m.AwayScore}";
            TextMid(dc, center, 13, cx, y + 12, 800, m.State == "pre" ? Dim : White);
            var st = new Rect(x1 - statusW, y + 2, statusW - 2, 20);
            if (m.Live && !m.HalfTime) { LiveDot(dc, st.X + 8, y + 12); TextMid(dc, m.Clock, 11.5, st.X + 8 + (statusW - 8) / 2 + 1, y + 12, 700); }
            else if (m.State != "pre") TextMid(dc, m.HalfTime ? "HT" : m.Finished ? "FT" : m.Status, 11.5, st.X + statusW / 2, y + 12, 700, Dim);
            else if (!pre) TextMid(dc, MatchViewLayout.StartsIn(m.StartUtc, DateTime.UtcNow), 11, st.X + statusW / 2, y + 12, 650, Faint);
            dc.Pop(); dc.Pop();
        }
        if (v.Rows.Count > n)
            TextAt(dc, $"+{v.Rows.Count - n} more", 10.5, x1 - 4, y0 + n * MatchViewLayout.BoardRowH + 1, 600, Faint, 0, 1, display: false);
    }

    /// <summary>League table like on TV: zone strip (Champions League places in the competition colour, relegation in red), rank,
    /// crest, team, played, goal difference and points; rows slide in one after another.</summary>
    private void DrawTable(DrawingContext dc, MatchView v, double w)
    {
        uint lc = v.League.Argb;
        double k = OutCubic(P(0, 0.35));
        dc.PushOpacity(k);
        dc.DrawRoundedRectangle(B(lc), null, new Rect(16, 12, 26, 26), 7, 7);
        TextMid(dc, v.League.Short, v.League.Short.Length > 3 ? 8 : 10, 29, 25, 800, MatchViewLayout.DarkText(lc) ? 0xFF111111 : White);
        TextAt(dc, v.League.Name, 14.5, 52, 9, 700, White, 200);
        TextAt(dc, v.Detail, 11.5, 52, 28, 500, Faint, 220, display: false);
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
            if (Logo(r.TeamId) is { } crest) Crest(dc, crest, new Point(nx + 8.5, y + 9.5), 9);
            else dc.DrawEllipse(B(0x26FFFFFF), null, new Point(nx + 8.5, y + 9.5), 7, 7);
            TextAt(dc, r.Team, 12, nx + 24, y + 1, 600, White, xP - (nx + 24) - 16);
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
