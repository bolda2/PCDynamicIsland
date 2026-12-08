using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// Effects that leave the island for a couple of seconds: its veins running over the screen (your team's goal) and a burst of gold dust
/// (something finished). A see-through window over part of the screen that clicks go straight through, gone as soon as it's done. One at
/// a time; the caller decides when it's welcome (never over a game or a fullscreen app).
/// </summary>
public static class ScreenFx
{
    private static Window? _open;

    /// <summary>The veins break out of the island across its whole screen, gold with the team's colour glowing around them.</summary>
    public static void Veins(System.Windows.Forms.Screen screen, Rect islandPx, Color team)
    {
        var b = screen.Bounds;
        var area = new Int32Rect(b.Left, b.Top, b.Width, b.Height);
        Show(area, scale => new VeinsElement(area.Width / scale, area.Height / scale, Local(islandPx, area, scale), team, Environment.TickCount));
    }

    /// <summary>A burst of gold dust out of the island.</summary>
    public static void Dust(System.Windows.Forms.Screen screen, Rect islandPx)
    {
        var b = screen.Bounds;
        double reach = Math.Max(260, islandPx.Width);
        int left = (int)Math.Max(b.Left, islandPx.Left - reach), right = (int)Math.Min(b.Right, islandPx.Right + reach);
        int top = (int)Math.Max(b.Top, islandPx.Top - reach), bottom = (int)Math.Min(b.Bottom, islandPx.Bottom + reach);
        var area = new Int32Rect(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
        Show(area, scale => new DustElement(Local(islandPx, area, scale), Environment.TickCount));
    }

    private static Rect Local(Rect px, Int32Rect area, double scale) => new((px.Left - area.X) / scale, (px.Top - area.Y) / scale, px.Width / scale, px.Height / scale);

    private static void Show(Int32Rect area, Func<double, FxElement> make)
    {
        try
        {
            _open?.Close();
            double scale = NativeMethods.MonitorScaleAt(area.X + area.Width / 2, area.Y + 10);
            var content = make(scale);
            var w = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, ShowActivated = false, Topmost = true, Focusable = false, IsHitTestVisible = false,
                Width = area.Width / scale, Height = area.Height / scale, Content = content,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = area.X / scale, Top = area.Y / scale,
            };
            w.SourceInitialized += (_, _) =>
            {
                var h = new WindowInteropHelper(w).Handle;
                NativeMethods.AddExStyle(h, NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);
                NativeMethods.SetClickThrough(h, true);
                NativeMethods.SetWindowPos(h, NativeMethods.HWND_TOPMOST, area.X, area.Y, area.Width, area.Height, NativeMethods.SWP_NOACTIVATE);
            };
            w.Closed += (_, _) => { content.Stop(); if (ReferenceEquals(_open, w)) _open = null; };
            content.Done += w.Close;
            _open = w;
            w.Show();
            content.Start();
        }
        catch (Exception ex) { Logger.Info("Screen effect failed: " + ex.GetType().Name); }
    }

    /// <summary>Draws itself from a clock while it lasts (about 40 frames a second), then says it's done.</summary>
    internal abstract class FxElement : FrameworkElement
    {
        private readonly Stopwatch _clock = new();
        private bool _running;
        private double _last = -1;
        public event Action? Done;
        protected abstract double Duration { get; }

        public void Start() { _clock.Restart(); _running = true; CompositionTarget.Rendering += Frame; }
        public void Stop() { if (!_running) return; _running = false; CompositionTarget.Rendering -= Frame; }

        private void Frame(object? s, EventArgs e)
        {
            double t = _clock.Elapsed.TotalSeconds;
            if (t - _last < 0.022) return;
            _last = t;
            if (t > Duration) { Stop(); Done?.Invoke(); return; }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc) => Draw(dc, _clock.Elapsed.TotalSeconds);
        protected abstract void Draw(DrawingContext dc, double t);

        protected static SolidColorBrush Solid(Color c, double a)
        {
            var b = new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(a, 0, 1) * 255), c.R, c.G, c.B));
            b.Freeze();
            return b;
        }
    }

    private sealed class VeinsElement : FxElement
    {
        private const double Grow = 1.15, Hold = 0.55, Fade = 0.9;
        private readonly List<ScreenVein> _veins;
        private readonly double _reach;
        private readonly Color _team;
        private static readonly Color Gold = Color.FromRgb(0xF2, 0xCE, 0x6B), Light = Color.FromRgb(0xFF, 0xF4, 0xD6);

        public VeinsElement(double width, double height, Rect island, Color team, int seed)
        {
            Width = width; Height = height; _team = team;
            _veins = ScreenVeins.Grow(width, height, island.X, island.Y, island.Width, island.Height, seed);
            _reach = ScreenVeins.Reach(_veins);
        }

        protected override double Duration => Grow + Hold + Fade;

        protected override void Draw(DrawingContext dc, double t)
        {
            double g = 1 - Math.Pow(1 - Math.Clamp(t / Grow, 0, 1), 1.8), front = g * _reach;
            double alpha = t < Grow + Hold ? 1 : Math.Clamp(1 - (t - Grow - Hold) / Fade, 0, 1);
            if (alpha <= 0) return;
            dc.PushOpacity(alpha);
            foreach (var v in _veins)
            {
                if (v.Dist[0] >= front) continue;
                // thick near the island, thinner further out: three lengths of the vein with their own pens
                int visible = 1;
                while (visible < v.Dist.Length && v.Dist[visible] <= front) visible++;
                var tip = new Point(v.Points[visible - 1].X, v.Points[visible - 1].Y);
                if (visible < v.Points.Length)
                {
                    double k = (front - v.Dist[visible - 1]) / Math.Max(1, v.Dist[visible] - v.Dist[visible - 1]);
                    tip = new Point(tip.X + (v.Points[visible].X - tip.X) * k, tip.Y + (v.Points[visible].Y - tip.Y) * k);
                }
                for (int part = 0; part < 3; part++)
                {
                    int a = part * (visible - 1) / 3, b = (part + 1) * (visible - 1) / 3;
                    var pts = new List<Point>();
                    for (int i = a; i <= b; i++) pts.Add(new Point(v.Points[i].X, v.Points[i].Y));
                    if (part == 2) pts.Add(tip);
                    if (pts.Count < 2) continue;
                    double far = v.Dist[Math.Min(a, v.Dist.Length - 1)] / _reach, w = v.Width * Math.Max(0.2, 1 - 0.82 * far);
                    var geo = new StreamGeometry();
                    using (var c = geo.Open()) { c.BeginFigure(pts[0], false, false); c.PolyLineTo(pts.Skip(1).ToList(), true, true); }
                    geo.Freeze();
                    dc.DrawGeometry(null, Round(Solid(_team, 0.13), w * 6), geo);
                    dc.DrawGeometry(null, Round(Solid(_team, 0.3), w * 2.6), geo);
                    dc.DrawGeometry(null, Round(Solid(Gold, 0.95), w), geo);
                    dc.DrawGeometry(null, Round(Solid(Light, 0.85), Math.Max(0.5, w * 0.34)), geo);
                }
                if (visible < v.Points.Length)
                {
                    dc.DrawEllipse(Solid(_team, 0.4), null, tip, v.Width * 2.6, v.Width * 2.6);
                    dc.DrawEllipse(Solid(Light, 0.95), null, tip, v.Width * 0.7, v.Width * 0.7);
                }
            }
            dc.Pop();
        }

        private static Pen Round(Brush b, double w)
        {
            var p = new Pen(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            p.Freeze();
            return p;
        }
    }

    private sealed class DustElement : FxElement
    {
        private readonly List<Speck> _specks;
        private static readonly Color Gold = Color.FromRgb(0xF2, 0xCE, 0x6B), Deep = Color.FromRgb(0xC9, 0x9A, 0x3C), Light = Color.FromRgb(0xFF, 0xF6, 0xDC);

        public DustElement(Rect island, int seed) => _specks = GoldDust.Burst(island.X, island.Y, island.Width, island.Height, 170, seed);

        protected override double Duration => GoldDust.Life + 0.05;

        protected override void Draw(DrawingContext dc, double t)
        {
            int i = 0;
            foreach (var s in _specks)
            {
                var (x, y, a, size) = GoldDust.At(s, t);
                i++;
                if (a <= 0.02) continue;
                var p = new Point(x, y);
                dc.DrawEllipse(Solid(Gold, a * 0.18), null, p, size * 2.6, size * 2.6);
                dc.DrawEllipse(Solid(i % 3 == 0 ? Deep : i % 3 == 1 ? Gold : Light, a), null, p, size * 0.75, size * 0.75);
                if (!s.Glint) continue;
                var pen = new Pen(Solid(Light, a), 0.9);
                double len = size * 3.2;
                dc.DrawLine(pen, new Point(x - len, y), new Point(x + len, y));
                dc.DrawLine(pen, new Point(x, y - len), new Point(x, y + len));
            }
        }
    }
}
