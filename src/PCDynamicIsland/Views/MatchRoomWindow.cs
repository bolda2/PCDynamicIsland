using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;

namespace PCDynamicIsland.Views;

/// <summary>
/// The match room: every match of the moment on one wall, on the second screen. Each tile has the crests, a big score, the minute and
/// who scored; a goal lights its tile in the scoring side's colour. Never takes the keyboard; the × closes it.
/// </summary>
public sealed class MatchRoomWindow : Window
{
    private readonly RoomView _view = new();

    public MatchRoomWindow()
    {
        Title = "Match room"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false;
        Background = Brushes.Black; Focusable = false;
        var close = new Button
        {
            Content = new TextBlock { Text = "", FontFamily = DarkUi.Icons, FontSize = 12, Foreground = DarkUi.Soft },
            Width = 36, Height = 36, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 6, 6, 0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Focusable = false, Opacity = 0.3,
        };
        close.MouseEnter += (_, _) => close.Opacity = 1;
        close.MouseLeave += (_, _) => close.Opacity = 0.3;
        close.Click += (_, _) => { ClosedByUser?.Invoke(); Close(); };
        var root = new Grid();
        root.Children.Add(_view);
        root.Children.Add(close);
        Content = root;
        SourceInitialized += (_, _) => NativeMethods.AddExStyle(new WindowInteropHelper(this).Handle, NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);
        Closed += (_, _) => _view.Stop();
    }

    public event Action? ClosedByUser;

    public void Fill(System.Windows.Forms.Screen screen)
    {
        var b = screen.Bounds;
        double scale = NativeMethods.MonitorScaleAt(b.Left + b.Width / 2, b.Top + b.Height / 2);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = b.Left / scale; Top = b.Top / scale; Width = b.Width / scale; Height = b.Height / scale;
        Show();
        NativeMethods.SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, b.Left, b.Top, b.Width, b.Height, NativeMethods.SWP_NOACTIVATE);
    }

    /// <summary>The matches to show; <paramref name="polled"/> is when they were read (the minute ticks on from there).</summary>
    public void Update(IReadOnlyList<FootballMatch> matches, DateTime polled) => _view.Set(matches, polled);

    private sealed class RoomView : FrameworkElement
    {
        private static readonly Brush Back = DarkUi.Brush(0xFF0B0A09), Tile = DarkUi.Brush(0xFF15130F), Edge = DarkUi.Brush(0x24E3BC66),
            Ink = DarkUi.Brush(0xFFF1E9D8), Muted = DarkUi.Brush(0xFF9A9282), Faint = DarkUi.Brush(0xFF6B655A), Gold = DarkUi.Brush(0xFFE3BC66),
            Live = DarkUi.Brush(0xFFFF5A52), Light = DarkUi.Brush(0xFFF4EFE4), Card = DarkUi.Brush(0xFFE5484D);
        private static readonly Typeface Big = new(new FontFamily("Bahnschrift, Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Condensed),
            Head = new(DarkUi.Display, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            Plain = new(DarkUi.Text, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        private IReadOnlyList<FootballMatch> _matches = Array.Empty<FootballMatch>();
        private DateTime _polled = DateTime.UtcNow;
        private readonly Dictionary<string, (int Home, int Away)> _scores = new();
        private readonly Dictionary<string, (DateTime At, bool Home)> _goals = new();
        private readonly Dictionary<string, ImageSource?> _crests = new();
        private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };

        public RoomView()
        {
            _tick.Tick += (_, _) => InvalidateVisual();
            _tick.Start();
        }

        public void Stop() => _tick.Stop();

        public void Set(IReadOnlyList<FootballMatch> matches, DateTime polled)
        {
            foreach (var m in matches)
            {
                if (_scores.TryGetValue(m.Id, out var was) && m.Live && (m.HomeScore > was.Home || m.AwayScore > was.Away))
                    _goals[m.Id] = (DateTime.UtcNow, m.HomeScore > was.Home);
                _scores[m.Id] = (m.HomeScore, m.AwayScore);
                Crest(m.HomeId); Crest(m.AwayId);
            }
            _matches = matches;
            _polled = polled;
            InvalidateVisual();
        }

        private async void Crest(string id)
        {
            if (id.Length == 0 || _crests.ContainsKey(id)) return;
            _crests[id] = null;
            try { _crests[id] = await FootballImages.LogoAsync(id); InvalidateVisual(); }
            catch (Exception ex) { Logger.Info("Crest: " + ex.GetType().Name); _crests.Remove(id); }
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRectangle(Back, null, new Rect(0, 0, w, h));
            double u = Math.Clamp(h / 900, 0.55, 2.0), head = 62 * u, pad = 14 * u;
            Text(dc, "غرفة الماتشات", Head, 22 * u, Gold, new Point(w / 2, head / 2), w / 2);
            Text(dc, Formatters.Time(DateTime.Now), Big, 22 * u, Muted, new Point(70 * u, head / 2), 200 * u);
            int live = _matches.Count(m => m.Live);
            if (live > 0) Text(dc, live == 1 ? "ماتش واحد شغال" : live == 2 ? "ماتشين شغالين" : $"{live} ماتشات شغالة", Plain, 14 * u, Muted, new Point(w - 170 * u, head / 2), 220 * u);
            if (_matches.Count == 0) { Text(dc, "مفيش ماتشات النهارده في البطولات اللي بتتابعها", Plain, 20 * u, Muted, new Point(w / 2, h / 2), w * 0.8); return; }

            var (cols, rows) = MatchRoomPlan.Grid(_matches.Count, w >= h);
            double tw = (w - pad * (cols + 1)) / cols, th = (h - head - pad * (rows + 1)) / rows;
            for (int i = 0; i < _matches.Count && i < cols * rows; i++)
                Draw(dc, _matches[i], new Rect(pad + (tw + pad) * (i % cols), head + (th + pad) * (i / cols) + pad * 0.2, tw, th));
        }

        private void Draw(DrawingContext dc, FootballMatch m, Rect r)
        {
            var goal = _goals.TryGetValue(m.Id, out var g) && (DateTime.UtcNow - g.At).TotalSeconds < 12 ? g : default;
            bool scored = goal.At != default;
            var side = Colour(goal.Home ? m.HomeArgb : m.AwayArgb);
            dc.DrawRoundedRectangle(Tile, new Pen(scored ? new SolidColorBrush(side) : Edge, scored ? 3 : 1), r, 18, 18);
            if (scored)
            {
                var glow = new LinearGradientBrush(Color.FromArgb(0x6E, side.R, side.G, side.B), Color.FromArgb(0, side.R, side.G, side.B), goal.Home ? 0 : 180);
                dc.DrawRoundedRectangle(glow, null, r, 18, 18);
            }
            dc.PushClip(new RectangleGeometry(r, 18, 18));
            double k = Math.Min(r.Width / 520, r.Height / 300);
            var league = Leagues.Find(m.LeagueId);
            dc.DrawRectangle(new SolidColorBrush(Colour(league.Argb)), null, new Rect(r.X, r.Y, r.Width, 3));
            Text(dc, scored ? "جوووول!" : league.Name, Head, (scored ? 22 : 15) * k, scored ? Gold : Muted, new Point(r.X + r.Width / 2, r.Y + 24 * k), r.Width - 20);

            double crest = 92 * k, middle = r.Y + r.Height * 0.46;
            double left = r.X + r.Width * 0.18, right = r.X + r.Width * 0.82;
            Badge(dc, m.HomeId, m.HomeTag, m.HomeArgb, new Point(left, middle), crest);
            Badge(dc, m.AwayId, m.AwayTag, m.AwayArgb, new Point(right, middle), crest);
            Text(dc, m.Home, Head, 17 * k, Ink, new Point(left, middle + crest / 2 + 18 * k), r.Width * 0.34);
            Text(dc, m.Away, Head, 17 * k, Ink, new Point(right, middle + crest / 2 + 18 * k), r.Width * 0.34);

            var bug = m.State == "pre" ? null : ScoreBugData.ForScore(m, DateTime.UtcNow - _polled);
            if (bug == null)
                Text(dc, Formatters.Time(m.StartUtc.ToLocalTime()), Big, 46 * k, Gold, new Point(r.X + r.Width / 2, middle - 6 * k), r.Width * 0.4);
            else
            {
                Text(dc, $"{m.HomeScore} – {m.AwayScore}", Big, 74 * k, Ink, new Point(r.X + r.Width / 2, middle - 12 * k), r.Width * 0.4);
                string status = m.Shootout ? $"ركلات ترجيح {Math.Max(0, m.HomePens)}-{Math.Max(0, m.AwayPens)}" : m.Finished ? "انتهى" : m.HalfTime ? "بين الشوطين" : bug.Status;
                double sy = middle + 38 * k;
                if (m.Live && !m.HalfTime && DateTime.UtcNow.Second % 2 == 0) dc.DrawEllipse(Live, null, new Point(r.X + r.Width / 2 - 34 * k, sy), 4 * k, 4 * k);
                Text(dc, status, Big, 20 * k, m.Live ? Live : Faint, new Point(r.X + r.Width / 2, sy), r.Width * 0.4);
            }

            // who scored, under each side; red cards as little cards beside the crest
            double from = middle + crest / 2 + 40 * k;
            foreach (bool home in new[] { true, false })
            {
                var lines = m.Goals.Where(x => x.ForHome == home && x.Scorer.Length > 0)
                    .Select(x => $"{x.Minute} {x.Scorer}{(x.OwnGoal ? " (OG)" : x.Penalty ? " (P)" : "")}").ToList();
                int room = Math.Max(0, (int)((r.Bottom - from) / (17 * k)));
                foreach (var (line, n) in lines.TakeLast(Math.Min(3, room)).Select((l, n) => (l, n)))
                    Text(dc, line, Plain, 12.5 * k, Muted, new Point(home ? left : right, from + n * 17 * k), r.Width * 0.34);
                int reds = m.RedCards.Count(c => c.ForHome == home);
                for (int c = 0; c < reds; c++)
                    dc.DrawRoundedRectangle(Card, null, new Rect((home ? left + crest / 2 + 6 * k : right - crest / 2 - 16 * k) + (home ? 1 : -1) * c * 12 * k, middle - crest / 2, 10 * k, 14 * k), 2, 2);
            }
            dc.Pop();
        }

        private void Badge(DrawingContext dc, string id, string tag, uint argb, Point at, double size)
        {
            if (_crests.TryGetValue(id, out var img) && img != null)
            {
                if (FootballImages.IsDarkCrest(img)) dc.DrawEllipse(Light, null, at, size * 0.56, size * 0.56);
                double s = FootballImages.IsDarkCrest(img) ? size * 0.84 : size;
                dc.DrawImage(img, new Rect(at.X - s / 2, at.Y - s / 2, s, s));
                return;
            }
            dc.DrawEllipse(new SolidColorBrush(Colour(argb)), null, at, size / 2, size / 2);
            Text(dc, tag, Head, size * 0.26, Ink, at, size);
        }

        private static Color Colour(uint argb) => Color.FromRgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

        private void Text(DrawingContext dc, string s, Typeface face, double size, Brush brush, Point centre, double width)
        {
            if (s.Length == 0 || size < 1 || width < 4) return;
            var rtl = Summarizer.IsArabic(s);
            var t = new FormattedText(s, CultureInfo.CurrentCulture, rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, face, size, brush,
                VisualTreeHelper.GetDpi(this).PixelsPerDip)
            { MaxTextWidth = width, MaxLineCount = 1, TextAlignment = TextAlignment.Center, Trimming = TextTrimming.CharacterEllipsis };
            // with a maximum width the origin is the box's left edge, whichever way the words read
            dc.DrawText(t, new Point(centre.X - width / 2, centre.Y - t.Height / 2));
        }
    }
}
