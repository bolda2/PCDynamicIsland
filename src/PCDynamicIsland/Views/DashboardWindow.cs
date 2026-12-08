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
/// The second screen while you play, made to be easy on the eyes: the frame rate on a big dial in the middle with the processor's and the
/// graphics card's temperatures on dials of their own either side, in soft colours on near-black; memory, ping, Discord, scores and the
/// song in a quiet strip along the bottom. With no game the frame rate waits, empty. It never takes the keyboard from the game.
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
        var cross = new TextBlock { Text = "\uE8BB", FontFamily = DarkUi.Icons, FontSize = 12, Foreground = DarkUi.Soft };
        var close = new Button
        {
            Content = cross, Width = 36, Height = 36, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 6, 6, 0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Focusable = false, Opacity = 0.25,
        };
        close.MouseEnter += (_, _) => close.Opacity = 1;
        close.MouseLeave += (_, _) => close.Opacity = 0.25;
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
        // soft colours for long sessions: warm ivory ink (never pure white), champagne for the frame rate, sage / amber / coral for heat
        private static readonly Color Champagne = Color.FromRgb(0xC9, 0xB0, 0x7A), Sage = Color.FromRgb(0x7F, 0xB4, 0x9E), Amber = Color.FromRgb(0xD3, 0x9E, 0x62), Coral = Color.FromRgb(0xD4, 0x77, 0x68);
        private static readonly SolidColorBrush Ink = DarkUi.Brush(0xFFDDD7CA), Muted = DarkUi.Brush(0xFF8A857A), Dim = DarkUi.Brush(0xFF66625A),
            Track = DarkUi.Brush(0x0FFFFFFF), Gold = DarkUi.Brush(0xFFC9B07A), Line = DarkUi.Brush(0x14FFFFFF);
        private static readonly FontFamily Dial = new("Bahnschrift, Segoe UI Variable Display, Segoe UI");
        private static readonly Typeface Light = new(Dial, FontStyles.Normal, FontWeights.Light, FontStretches.Normal),
            Regular = new(Dial, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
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
            if (s - _lastFrame < 0.032 && s < 0.5) return;           // about 30 frames a second, and only while the dials move
            _lastFrame = s;
            double k = Math.Min(1, s / 0.5), ease = 1 - Math.Pow(1 - k, 3);
            for (int i = 0; i < _now.Length; i++) _now[i] = _from[i] + (_to[i] - _from[i]) * ease;
            InvalidateVisual();
            if (k >= 1) Stop();
        }

        private static FormattedText Ft(string s, double size, Brush ink, Typeface face, double maxW = 0)
        {
            var t = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, ink, 1.25);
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

        private static SolidColorBrush Solid(Color c, byte a = 0xFF) { var b = new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B)); b.Freeze(); return b; }

        /// <summary>The heat in a colour and a word: cool, warm, hot.</summary>
        private static (Color Colour, string Word) Heat(double t) => t >= 80 ? (Coral, "hot") : t >= 65 ? (Amber, "warm") : (Sage, "cool");

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(DarkUi.Brush(0xFF08080A), null, new Rect(0, 0, ActualWidth, ActualHeight));
            if (ActualHeight <= 0 || ActualWidth <= 0) return;
            // a design 1000 high and as wide as the screen's shape: nothing is boxed off with black bars
            double k = ActualHeight / 1000, w = ActualWidth / k;
            dc.PushTransform(new ScaleTransform(k, k));
            dc.PushOpacity(0.2);
            dc.DrawRectangle(Stone, null, new Rect(0, 0, w, 1000));
            dc.Pop();
            var d = _d;
            if (d != null)
            {
                Header(dc, d, w);
                Heart(dc, d, new Point(w / 2, 470));
                double side = Math.Max(230, w / 2 - 480);
                Temperature(dc, new Point(side, 480), "Processor", d.CpuTemp, _now[2], d.Cpu, _now[1]);
                Temperature(dc, new Point(w - side, 480), "Graphics card", d.GpuTemp, _now[4], d.Gpu, _now[3]);
                Strip(dc, d, w);
            }
            dc.Pop();
        }

        private static void Header(DrawingContext dc, DashData d, double w)
        {
            dc.DrawText(Ft(d.Game.Length > 0 ? d.Game : "Game dashboard", 30, d.Game.Length > 0 ? Ink : Muted, Words, w * 0.5), new Point(60, 40));
            if (d.Game.Length > 0)
            {
                string how = d.Playing.TotalHours >= 1 ? $"{(int)d.Playing.TotalHours}h {d.Playing.Minutes:00}m" : $"{Math.Max(1, (int)d.Playing.TotalMinutes)} min";
                dc.DrawText(Ft("playing for " + how, 18, Muted, Plain), new Point(61, 84));
            }
            var clock = Ft(d.Now.ToString("h:mm", CultureInfo.InvariantCulture), 30, Muted, Regular);
            dc.DrawText(clock, new Point(w - 66 - clock.Width, 40));
        }

        /// <summary>The frame rate: the biggest thing on the screen, its recent course smoothed under it.</summary>
        private void Heart(DrawingContext dc, DashData d, Point c)
        {
            const double r = 262, from = 135, sweep = 270;
            dc.DrawGeometry(null, Round(Track, 18), Arc(c, r, from, sweep));
            if (d.Fps == null)
            {
                Centre(dc, Ft("\u2014", 150, Dim, Light), c.X, c.Y - 40);
                Centre(dc, Ft("FPS", 40, Muted, Words), c.X, c.Y + 76);
                Centre(dc, Ft("waiting for a game", 22, Muted, Plain), c.X, c.Y + 130);
                return;
            }
            double top = d.FpsHistory.Count > 0 ? d.FpsHistory.Max() : 0;
            double scale = Math.Max(144, Math.Ceiling(top * 1.08 / 30) * 30), value = Math.Clamp(_now[0] / scale, 0, 1);
            if (value > 0.004)
            {
                dc.DrawGeometry(null, Round(Solid(Champagne), 18), Arc(c, r, from, sweep * value));
                dc.DrawEllipse(Ink, null, Polar(c, r, from + sweep * value), 5, 5);
            }
            Centre(dc, Ft($"{_now[0]:0}", 224, Ink, Light), c.X, c.Y - 38);
            Centre(dc, Ft("FPS", 36, Gold, Words), c.X, c.Y + 104);
            if (d.FpsHistory.Count > 4)
            {
                Centre(dc, Ft($"lowest {d.FpsHistory.Min()}    average {d.FpsHistory.Average():0}", 22, Muted, Regular), c.X, c.Y + 152);
                Course(dc, new Rect(c.X - 150, c.Y + 186, 300, 44), d.FpsHistory);
            }
        }

        /// <summary>A temperature on its own dial, coloured by how hot it is, with the load under it.</summary>
        private static void Temperature(DrawingContext dc, Point c, string name, double? temp, double shown, double? load, double shownLoad)
        {
            const double r = 168, from = 135, sweep = 270;
            dc.DrawGeometry(null, Round(Track, 14), Arc(c, r, from, sweep));
            Centre(dc, Ft(name, 28, Ink, Words), c.X, c.Y + r + 34);
            if (temp == null)
            {
                Centre(dc, Ft("\u2014", 100, Dim, Light), c.X, c.Y - 18);
                Centre(dc, Ft("no reading", 20, Muted, Plain), c.X, c.Y + 62);
            }
            else
            {
                var (colour, word) = Heat(temp.Value);
                double value = Math.Clamp((shown - 30) / 70, 0.02, 1);
                dc.DrawGeometry(null, Round(Solid(colour), 14), Arc(c, r, from, sweep * value));
                Centre(dc, Ft($"{shown:0}\u00B0", 132, Ink, Light), c.X + 12, c.Y - 18);
                Centre(dc, Ft(word, 28, Solid(colour), Words), c.X, c.Y + 72);
            }
            if (load != null) Centre(dc, Ft($"{shownLoad:0}% load", 21, Muted, Regular), c.X, c.Y + r + 72);
        }

        /// <summary>The recent frame rate, smoothed so it doesn't flicker.</summary>
        private static void Course(DrawingContext dc, Rect r, IReadOnlyList<int> history)
        {
            var values = history.Select((_, i) => history.Skip(Math.Max(0, i - 3)).Take(Math.Min(i, 3) + 4).Average()).ToList();
            if (values.Count < 2) return;
            double max = values.Max(), min = values.Min();
            if (max - min < 20) { max += 10; min -= 10; }
            var pts = values.Select((v, i) => new Point(r.Left + r.Width * i / (values.Count - 1), r.Bottom - r.Height * (v - min) / (max - min))).ToList();
            var line = new StreamGeometry();
            using (var g = line.Open()) { g.BeginFigure(pts[0], false, false); g.PolyLineTo(pts.Skip(1).ToList(), true, true); }
            dc.DrawGeometry(null, Round(Solid(Champagne, 0x90), 2.4), line);
        }

        /// <summary>The quiet strip: memory, ping, Discord, the scores and the song.</summary>
        private void Strip(DrawingContext dc, DashData d, double w)
        {
            const double top = 842;
            dc.DrawRectangle(Line, null, new Rect(60, top, w - 120, 1));
            double col = (w - 120) / 5;
            for (int i = 1; i < 5; i++) dc.DrawRectangle(Line, null, new Rect(60 + i * col, top + 26, 1, 90));
            double Cell(int i) => 60 + i * col + (i == 0 ? 0 : 28);
            void Label(int i, string s) => dc.DrawText(Ft(s, 18, Muted, Plain, col - 50), new Point(Cell(i), top + 24));

            Label(0, "Memory");
            dc.DrawText(Ft(d.Ram != null ? $"{_now[5]:0}%" : "\u2014", 40, d.Ram >= 85 ? Solid(Coral) : Ink, Light), new Point(Cell(0), top + 50));
            dc.DrawRoundedRectangle(Track, null, new Rect(Cell(0), top + 106, col - 56, 5), 2.5, 2.5);
            if (d.Ram != null) dc.DrawRoundedRectangle(Gold, null, new Rect(Cell(0), top + 106, Math.Max(5, (col - 56) * _now[5] / 100), 5), 2.5, 2.5);

            Label(1, "Ping");
            var ping = Solid(d.Ping > 90 ? Coral : d.Ping > 55 ? Amber : Sage);
            dc.DrawText(Ft(d.Ping != null ? $"{_now[6]:0} ms" : "\u2014", 40, d.Ping != null ? ping : Dim, Light), new Point(Cell(1), top + 50));

            Label(2, d.VoiceChannel.Length > 0 ? d.VoiceChannel : "Discord");
            if (d.Voice.Count == 0) dc.DrawText(Ft("not in voice", 20, Dim, Plain), new Point(Cell(2), top + 62));
            int faces = Math.Min(d.Voice.Count, Math.Max(1, (int)((col - 40) / 50)));
            for (int i = 0; i < faces; i++)
            {
                var (name, speaking, muted) = d.Voice[i];
                var c = new Point(Cell(2) + 20 + i * 50, top + 78);
                dc.DrawEllipse(DarkUi.Brush(0xFF17171B), Round(speaking ? Solid(Sage) : Line, speaking ? 3 : 1.2), c, 20, 20);
                Centre(dc, Ft(name.Length > 0 ? name[..1].ToUpperInvariant() : "?", 19, muted ? Muted : Ink, Words), c.X, c.Y);
                if (muted) dc.DrawEllipse(Solid(Coral), null, new Point(c.X + 14, c.Y + 14), 5, 5);
                Centre(dc, Ft(name, 13, speaking ? Solid(Sage) : Muted, Plain, 48), c.X, c.Y + 33);
            }

            Label(3, "Live football");
            if (d.Scores.Count == 0) dc.DrawText(Ft("no live matches", 20, Dim, Plain), new Point(Cell(3), top + 62));
            for (int i = 0; i < Math.Min(2, d.Scores.Count); i++) dc.DrawText(Ft(d.Scores[i], 23, Ink, Regular, col - 40), new Point(Cell(3), top + 52 + i * 36));

            Label(4, "Now playing");
            var track = d.Track.Split('\n');
            if (d.Track.Length == 0) dc.DrawText(Ft("nothing", 20, Dim, Plain), new Point(Cell(4), top + 62));
            else
            {
                dc.DrawText(Ft(track[0], 23, Ink, Words, col - 36), new Point(Cell(4), top + 54));
                if (track.Length > 1) dc.DrawText(Ft(track[1], 17, Muted, Plain, col - 36), new Point(Cell(4), top + 90));
            }
        }
    }
}
