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
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>What the dashboard shows at a moment.</summary>
public sealed record DashData(string Game, TimeSpan Playing, int? Fps, IReadOnlyList<int> FpsHistory, double? Cpu, double? CpuTemp, double? Gpu, double? GpuTemp,
    double? Ram, double? Ping, IReadOnlyList<double> PingHistory, string VoiceChannel, IReadOnlyList<(string Name, bool Speaking, bool Muted)> Voice,
    IReadOnlyList<string> Scores, string Track, DateTime Now);

/// <summary>
/// The second screen while you play: an instrument panel in black marble and gold, read from across the desk. The frame rate on a big
/// dial in the middle, the processor and graphics card on one side (their heat in the centre), memory and ping on the other, and along
/// the bottom who's talking on Discord, the live scores and the song. Between games the middle dial is a clock. It never takes the
/// keyboard from the game.
/// </summary>
public sealed class DashboardWindow : Window
{
    private readonly DashView _view = new();

    /// <summary>The × was clicked (the dashboard stays closed for this game).</summary>
    public event Action? ClosedByUser;

    public DashboardWindow()
    {
        Title = "Game dashboard"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false;
        Background = Brushes.Black; Focusable = false;
        var cross = new TextBlock { Text = "", FontFamily = DarkUi.Icons, FontSize = 12, Foreground = DarkUi.Soft };
        var close = new Button
        {
            Content = cross, Width = 36, Height = 36, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 6, 6, 0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Focusable = false, Opacity = 0.35,
        };
        close.MouseEnter += (_, _) => close.Opacity = 1;
        close.MouseLeave += (_, _) => close.Opacity = 0.35;
        close.Click += (_, _) => { ClosedByUser?.Invoke(); Close(); };
        var root = new Grid();
        root.Children.Add(_view);
        root.Children.Add(close);
        Content = root;
        SourceInitialized += (_, _) => NativeMethods.AddExStyle(new WindowInteropHelper(this).Handle, NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);
        Closed += (_, _) => _view.Stop();
    }

    /// <summary>Fills a screen (pixels), on top of what's there but not kept on top: anything you open afterwards comes over it.</summary>
    public void Fill(System.Windows.Forms.Screen screen)
    {
        var b = screen.Bounds;
        double scale = NativeMethods.MonitorScaleAt(b.Left + b.Width / 2, b.Top + b.Height / 2);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = b.Left / scale; Top = b.Top / scale; Width = b.Width / scale; Height = b.Height / scale;
        Show();
        var h = new WindowInteropHelper(this).Handle;
        NativeMethods.SetWindowPos(h, IntPtr.Zero, b.Left, b.Top, b.Width, b.Height, NativeMethods.SWP_NOACTIVATE);
    }

    public void Update(DashData d) => _view.Set(d);

    private sealed class DashView : FrameworkElement
    {
        // the palette: black stone, warm gold, ivory ink
        private static readonly Color Gold = Color.FromRgb(0xE9, 0xC4, 0x6A), GoldLight = Color.FromRgb(0xF8, 0xE3, 0xA6), GoldDeep = Color.FromRgb(0xA8, 0x7F, 0x32);
        private static readonly SolidColorBrush Ivory = DarkUi.Brush(0xFFF6F1E6), Muted = DarkUi.Brush(0xFF8F897C), Faint = DarkUi.Brush(0x338F897C),
            Track = DarkUi.Brush(0x16FFFFFF), GoldInk = DarkUi.Brush(0xFFE9C46A), Good = DarkUi.Brush(0xFF7BD88F), Warn = DarkUi.Brush(0xFFF2B45A), Bad = DarkUi.Brush(0xFFFF6B6B);
        private static readonly FontFamily Dial = new("Bahnschrift, Segoe UI Variable Display, Segoe UI");
        private static readonly Typeface Light = new(Dial, FontStyles.Normal, FontWeights.Light, FontStretches.Normal),
            Regular = new(Dial, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            Semi = new(Dial, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            Words = new(DarkUi.Display, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            Plain = new(DarkUi.Text, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        private static readonly Brush Stone = MakeStone();

        private DashData? _d;
        private readonly double[] _from = new double[7], _to = new double[7], _now = new double[7];
        private readonly Stopwatch _tween = new();
        private bool _moving;
        private double _lastFrame;

        private static Brush MakeStone()
        {
            var b = new DrawingBrush(((DrawingBrush)MarbleFinish.Body).Drawing) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Top };
            b.Freeze();
            return b;
        }

        /// <summary>New readings: the dials glide to them over half a second.</summary>
        public void Set(DashData d)
        {
            _d = d;
            var target = new[] { d.Fps ?? 0, d.Cpu ?? 0, d.CpuTemp ?? 0, d.Gpu ?? 0, d.GpuTemp ?? 0, d.Ram ?? 0, d.Ping ?? 0 };
            for (int i = 0; i < target.Length; i++) { _from[i] = _now[i] == 0 ? target[i] : _now[i]; _to[i] = target[i]; }
            _tween.Restart();
            _lastFrame = 0;
            if (!_moving) { _moving = true; CompositionTarget.Rendering += Frame; }
        }

        public void Stop() { if (_moving) { _moving = false; CompositionTarget.Rendering -= Frame; } }

        private void Frame(object? sender, EventArgs e)
        {
            double s = _tween.Elapsed.TotalSeconds;
            if (s - _lastFrame < 0.032 && s < 0.5) return;           // about 30 frames a second, and only while the needles move
            _lastFrame = s;
            double k = Math.Min(1, s / 0.5), ease = 1 - Math.Pow(1 - k, 3);
            for (int i = 0; i < _now.Length; i++) _now[i] = _from[i] + (_to[i] - _from[i]) * ease;
            InvalidateVisual();
            if (k >= 1) Stop();
        }

        private static FormattedText Ft(string s, double size, Brush ink, Typeface face, double maxW = 0, FlowDirection flow = FlowDirection.LeftToRight)
        {
            var t = new FormattedText(s, CultureInfo.InvariantCulture, flow, face, size, ink, 1.25);
            if (maxW > 0) { t.MaxTextWidth = maxW; t.MaxLineCount = 1; t.Trimming = TextTrimming.CharacterEllipsis; }
            return t;
        }

        private static void Centre(DrawingContext dc, FormattedText t, double x, double y) => dc.DrawText(t, new Point(x - t.WidthIncludingTrailingWhitespace / 2, y - t.Height / 2));

        private static Point Polar(Point c, double r, double degrees) => new(c.X + r * Math.Cos(degrees * Math.PI / 180), c.Y + r * Math.Sin(degrees * Math.PI / 180));

        private static Geometry Arc(Point c, double r, double from, double sweep)
        {
            var g = new StreamGeometry();
            using (var x = g.Open())
            {
                x.BeginFigure(Polar(c, r, from), false, false);
                x.ArcTo(Polar(c, r, from + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            return g;
        }

        private static Pen Round(Brush b, double w)
        {
            var p = new Pen(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            p.Freeze();
            return p;
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, ActualWidth, ActualHeight));
            if (ActualHeight <= 0 || ActualWidth <= 0) return;
            // a design 1000 high and as wide as the screen's shape: nothing is boxed off with black bars
            double k = ActualHeight / 1000, w = ActualWidth / k;
            dc.PushTransform(new ScaleTransform(k, k));
            var full = new Rect(0, 0, w, 1000);
            dc.PushOpacity(0.42);
            dc.DrawRectangle(Stone, null, full);
            dc.Pop();
            var vignette = new RadialGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0, 0, 0, 0), 0.35), new(Color.FromArgb(0xB4, 0, 0, 0), 0.8), new(Color.FromArgb(0xF0, 0, 0, 0), 1),
            }) { RadiusX = 0.72, RadiusY = 0.72 };
            dc.DrawRectangle(vignette, null, full);
            var d = _d;
            if (d != null)
            {
                var middle = new Point(w / 2, 486);
                dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0x20, Gold.R, Gold.G, Gold.B), Color.FromArgb(0, Gold.R, Gold.G, Gold.B)), null, middle, 440, 440);
                Header(dc, d, w);
                Hero(dc, d, middle);
                double side = Math.Max(196, w * 0.135);
                double cpuT = _now[2], gpuT = _now[4];
                SideDial(dc, new Point(side, 322), _now[1] / 100, d.CpuTemp != null ? $"{cpuT:0}°" : d.Cpu != null ? $"{_now[1]:0}%" : "–",
                    d.Cpu != null ? $"{_now[1]:0}% load" : "", "Processor", HeatInk(d.CpuTemp));
                SideDial(dc, new Point(side, 650), _now[3] / 100, d.GpuTemp != null ? $"{gpuT:0}°" : d.Gpu != null ? $"{_now[3]:0}%" : "–",
                    d.Gpu != null ? $"{_now[3]:0}% load" : "", "Graphics", HeatInk(d.GpuTemp));
                SideDial(dc, new Point(w - side, 322), _now[5] / 100, d.Ram != null ? $"{_now[5]:0}%" : "–", "in use", "Memory", d.Ram >= 85 ? Bad : Ivory);
                SideDial(dc, new Point(w - side, 650), _now[6] / 150, d.Ping != null ? $"{_now[6]:0}" : "–", d.Ping != null ? "ms" : "no game", "Ping",
                    d.Ping > 90 ? Bad : d.Ping > 55 ? Warn : d.Ping != null ? Good : Muted, d.Ping > 90 ? Bad : d.Ping > 55 ? Warn : d.Ping != null ? Good : null);
                Footer(dc, d, w);
            }
            dc.Pop();
        }

        private static SolidColorBrush HeatInk(double? t) => t >= 85 ? Bad : t >= 75 ? Warn : Ivory;

        private static void Hairline(DrawingContext dc, double x0, double x1, double y)
        {
            var b = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0, Gold.R, Gold.G, Gold.B), 0), new(Color.FromArgb(0x66, Gold.R, Gold.G, Gold.B), 0.5), new(Color.FromArgb(0, Gold.R, Gold.G, Gold.B), 1),
            }, 0);
            dc.DrawRectangle(b, null, new Rect(x0, y, x1 - x0, 1.2));
        }

        private static void Header(DrawingContext dc, DashData d, double w)
        {
            bool playing = d.Game.Length > 0;
            dc.DrawText(Ft(playing ? d.Game : "Game dashboard", playing ? 46 : 30, playing ? Ivory : Muted, Semi, w * 0.5), new Point(64, playing ? 42 : 52));
            if (playing)
            {
                string how = d.Playing.TotalHours >= 1 ? $"{(int)d.Playing.TotalHours}h {d.Playing.Minutes:00}m" : $"{Math.Max(1, (int)d.Playing.TotalMinutes)} min";
                dc.DrawText(Ft("playing for " + how, 21, Muted, Plain), new Point(66, 100));
                var clock = Ft(d.Now.ToString("h:mm", CultureInfo.InvariantCulture), 66, Ivory, Light);
                dc.DrawText(clock, new Point(w - 66 - clock.Width, 30));
                var day = Ft(d.Now.ToString("dddd d MMMM", CultureInfo.InvariantCulture), 20, Muted, Plain);
                dc.DrawText(day, new Point(w - 66 - day.Width, 106));
            }
            Hairline(dc, 64, w - 64, 148);
        }

        /// <summary>The big dial: the frame rate as a gold sweep with ticks; between games, the time.</summary>
        private void Hero(DrawingContext dc, DashData d, Point c)
        {
            const double r = 268, from = 135, sweep = 270;
            bool live = d.Fps != null;
            double top = d.FpsHistory.Count > 0 ? d.FpsHistory.Max() : 0;
            double scale = Math.Max(144, Math.Ceiling(top * 1.08 / 30) * 30);
            double value = live ? Math.Clamp(_now[0] / scale, 0, 1) : (d.Now.Second + d.Now.Millisecond / 1000.0) / 60;
            for (int i = 0; i <= 60; i++)
            {
                bool major = i % 10 == 0, lit = i / 60.0 <= value + 0.001;
                double a = from + sweep * i / 60;
                var ink = lit ? DarkUi.Brush(major ? 0xFFF8E3A6 : 0xB0E9C46A) : major ? DarkUi.Brush(0x66F6F1E6) : Faint;
                dc.DrawLine(Round(ink, major ? 2.6 : 1.4), Polar(c, r + 20, a), Polar(c, r + (major ? 40 : 30), a));
            }
            dc.DrawGeometry(null, Round(Track, 16), Arc(c, r, from, sweep));
            if (value > 0.004)
            {
                var gold = new LinearGradientBrush(new GradientStopCollection { new(GoldDeep, 0), new(Gold, 0.55), new(GoldLight, 1) }, new Point(0, 1), new Point(1, 0));
                dc.DrawGeometry(null, Round(DarkUi.Brush(0x2EE9C46A), 34), Arc(c, r, from, sweep * value));
                dc.DrawGeometry(null, Round(gold, 16), Arc(c, r, from, sweep * value));
                var tip = Polar(c, r, from + sweep * value);
                dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0xC0, GoldLight.R, GoldLight.G, GoldLight.B), Color.FromArgb(0, GoldLight.R, GoldLight.G, GoldLight.B)), null, tip, 30, 30);
                dc.DrawEllipse(Ivory, null, tip, 6, 6);
            }
            if (live)
            {
                Centre(dc, Ft($"{_now[0]:0}", 208, Ivory, Light), c.X, c.Y - 34);
                Centre(dc, Ft("frames per second", 23, GoldInk, Words), c.X, c.Y + 96);
                if (d.FpsHistory.Count > 4)
                {
                    Centre(dc, Ft($"low {d.FpsHistory.Min()}     average {d.FpsHistory.Average():0}", 21, Muted, Regular), c.X, c.Y + 134);
                    Spark(dc, new Rect(c.X - 150, c.Y + 168, 300, 58), d.FpsHistory.Select(v => (double)v).ToList());
                }
            }
            else
            {
                Centre(dc, Ft(d.Now.ToString("h:mm", CultureInfo.InvariantCulture), 176, Ivory, Light), c.X, c.Y - 30);
                Centre(dc, Ft(d.Now.ToString("dddd d MMMM", CultureInfo.InvariantCulture), 26, Muted, Plain), c.X, c.Y + 84);
                Centre(dc, Ft(d.Game.Length > 0 ? "waiting for frames" : "frame rate appears when a game starts", 22, GoldInk, Words), c.X, c.Y + 140);
            }
        }

        private static void SideDial(DrawingContext dc, Point c, double fraction, string big, string small, string label, SolidColorBrush ink, SolidColorBrush? ring = null)
        {
            const double r = 112, from = 135, sweep = 270;
            dc.DrawEllipse(DarkUi.Brush(0x66000000), null, c, r + 20, r + 20);
            dc.DrawGeometry(null, Round(Track, 9), Arc(c, r, from, sweep));
            double v = Math.Clamp(fraction, 0, 1);
            if (v > 0.005)
            {
                var colour = ring?.Color ?? (ink == Bad ? Bad.Color : ink == Warn ? Warn.Color : Gold);
                var b = new SolidColorBrush(colour); b.Freeze();
                dc.DrawGeometry(null, Round(new SolidColorBrush(Color.FromArgb(0x30, colour.R, colour.G, colour.B)), 20), Arc(c, r, from, sweep * v));
                dc.DrawGeometry(null, Round(b, 9), Arc(c, r, from, sweep * v));
                dc.DrawEllipse(Ivory, null, Polar(c, r, from + sweep * v), 4, 4);
            }
            Centre(dc, Ft(big, 66, ink, Light), c.X, c.Y - 10);
            if (small.Length > 0) Centre(dc, Ft(small, 19, Muted, Regular), c.X, c.Y + 44);
            Centre(dc, Ft(label, 24, Ivory, Words), c.X, c.Y + r + 6);
        }

        private static void Spark(DrawingContext dc, Rect r, IReadOnlyList<double> values)
        {
            if (values.Count < 2) return;
            double max = values.Max(), min = values.Min();
            if (max - min < 12) { max += 6; min -= 6; }
            var pts = values.Select((v, i) => new Point(r.Left + r.Width * i / (values.Count - 1), r.Bottom - r.Height * (v - min) / (max - min))).ToList();
            var line = new StreamGeometry();
            using (var g = line.Open()) { g.BeginFigure(pts[0], false, false); g.PolyLineTo(pts.Skip(1).ToList(), true, true); }
            var area = new StreamGeometry();
            using (var g = area.Open()) { g.BeginFigure(new Point(r.Left, r.Bottom), true, true); g.PolyLineTo(pts, false, false); g.LineTo(new Point(r.Right, r.Bottom), false, false); }
            dc.DrawGeometry(new LinearGradientBrush(Color.FromArgb(0x40, Gold.R, Gold.G, Gold.B), Color.FromArgb(0, Gold.R, Gold.G, Gold.B), 90), null, area);
            dc.DrawGeometry(null, new Pen(GoldInk, 2) { LineJoin = PenLineJoin.Round }, line);
        }

        /// <summary>Along the bottom: Discord, the live scores, the song.</summary>
        private static void Footer(DrawingContext dc, DashData d, double w)
        {
            Hairline(dc, 64, w - 64, 838);
            double third = (w - 128) / 3;

            // Discord: faces in a row, the one talking ringed in green
            dc.DrawText(Ft(d.VoiceChannel.Length > 0 ? d.VoiceChannel : "Discord", 21, GoldInk, Words, third - 20), new Point(64, 860));
            if (d.Voice.Count == 0) dc.DrawText(Ft("not in a voice channel", 20, Muted, Plain), new Point(64, 900));
            int shown = Math.Min(d.Voice.Count, (int)((third - 30) / 68));
            for (int i = 0; i < shown; i++)
            {
                var (name, speaking, muted) = d.Voice[i];
                var c = new Point(88 + i * 68, 916);
                if (speaking) dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0x90, 0x7B, 0xD8, 0x8F), Color.FromArgb(0, 0x7B, 0xD8, 0x8F)), null, c, 40, 40);
                dc.DrawEllipse(DarkUi.Brush(0xFF1B1B21), Round(speaking ? Good : Faint, speaking ? 3 : 1.5), c, 23, 23);
                Centre(dc, Ft(name.Length > 0 ? name[..1].ToUpperInvariant() : "?", 21, muted ? Muted : Ivory, Semi), c.X, c.Y);
                if (muted) dc.DrawEllipse(Bad, null, new Point(c.X + 17, c.Y + 17), 6, 6);
                Centre(dc, Ft(name, 13, speaking ? Good : Muted, Plain, 62), c.X, c.Y + 38);
            }

            // live scores in the middle
            double mid = w / 2;
            Centre(dc, Ft("Live football", 21, GoldInk, Words), mid, 874);
            if (d.Scores.Count == 0) Centre(dc, Ft("no live matches", 20, Muted, Plain), mid, 914);
            for (int i = 0; i < Math.Min(2, d.Scores.Count); i++) Centre(dc, Ft(d.Scores[i], 27, Ivory, Regular, third - 20), mid, 912 + i * 38);

            // the song on the right, with little bars that move with each reading
            string[] track = d.Track.Split('\n');
            double right = w - 64;
            var head = Ft("Now playing", 21, GoldInk, Words);
            dc.DrawText(head, new Point(right - head.Width, 860));
            if (d.Track.Length == 0)
            {
                var none = Ft("nothing", 20, Muted, Plain);
                dc.DrawText(none, new Point(right - none.Width, 900));
                return;
            }
            var title = Ft(track[0], 27, Ivory, Words, third - 60);
            dc.DrawText(title, new Point(right - Math.Min(title.WidthIncludingTrailingWhitespace, third - 60), 892));
            if (track.Length > 1)
            {
                var artist = Ft(track[1], 19, Muted, Plain, third - 60);
                dc.DrawText(artist, new Point(right - Math.Min(artist.WidthIncludingTrailingWhitespace, third - 60), 932));
            }
            var rnd = new Random(d.Now.Second * 31 + d.Now.Minute);
            double bx = right - Math.Min(title.WidthIncludingTrailingWhitespace, third - 60) - 42;
            for (int i = 0; i < 4; i++)
            {
                double h = 10 + rnd.NextDouble() * 24;
                dc.DrawRoundedRectangle(GoldInk, null, new Rect(bx + i * 8, 924 - h, 4.5, h), 2, 2);
            }
        }
    }
}
