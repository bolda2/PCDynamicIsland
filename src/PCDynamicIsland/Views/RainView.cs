using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The rain map: the land at night (NASA's city lights), the forecast rain over it in radar colours (the 9 x 7 grid drawn smooth), your place in the middle,
/// and the next two hours playing as a loop (a frame every 0.7 s, a pause on the last). Runs only while it is on screen.
/// </summary>
public sealed class RainView : FrameworkElement
{
    private RainMap? _map;
    private readonly List<(int X, int Y, ImageSource Img)> _tiles = new();
    private readonly List<BitmapSource> _frames = new();
    private int _frame;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public RainView()
    {
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        _timer.Tick += (_, _) => Step();
        IsVisibleChanged += (_, _) => Run();
    }

    public RainMap? Map
    {
        get => _map;
        set
        {
            if (ReferenceEquals(value, _map)) return;
            _map = value; _frame = 0;
            _tiles.Clear(); _frames.Clear();
            if (value != null)
            {
                foreach (var (x, y, png) in value.Tiles)
                {
                    try
                    {
                        var bi = new BitmapImage();
                        bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = new MemoryStream(png); bi.EndInit(); bi.Freeze();
                        _tiles.Add((x, y, bi));
                    }
                    catch { }
                }
                for (int f = 0; f < value.Frames; f++) _frames.Add(Frame(value, f));
            }
            Run();
            InvalidateVisual();
        }
    }

    private void Run()
    {
        bool run = _map != null && _map.Frames > 1 && IsVisible;
        if (run && !_timer.IsEnabled) _timer.Start(); else if (!run) _timer.Stop();
    }

    private int _hold;
    private void Step()
    {
        if (_map == null) return;
        if (_frame == _map.Frames - 1 && ++_hold < 3) return;     // a pause on the last frame before it starts over
        _hold = 0;
        _frame = (_frame + 1) % _map.Frames;
        InvalidateVisual();
    }

    /// <summary>One frame of rain as a tiny picture (one pixel per grid point), drawn smooth over the map.</summary>
    private static BitmapSource Frame(RainMap m, int f)
    {
        var px = new byte[RainMap.Cols * RainMap.Rows * 4];
        for (int r = 0; r < RainMap.Rows; r++)
            for (int c = 0; c < RainMap.Cols; c++)
            {
                uint argb = RainMaps.Color(m.At(f, c, r));
                byte a = (byte)(argb >> 24);
                int i = (r * RainMap.Cols + c) * 4;
                px[i] = (byte)((argb & 0xFF) * a / 255); px[i + 1] = (byte)(((argb >> 8) & 0xFF) * a / 255); px[i + 2] = (byte)(((argb >> 16) & 0xFF) * a / 255); px[i + 3] = a;
            }
        var bmp = BitmapSource.Create(RainMap.Cols, RainMap.Rows, 96, 96, PixelFormats.Pbgra32, null, px, RainMap.Cols * 4);
        bmp.Freeze();
        return bmp;
    }

    private static SolidColorBrush B(uint argb) { var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)); b.Freeze(); return b; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        var m = _map;
        if (m == null || w <= 0 || h <= 0) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 12, 12));
        dc.DrawRectangle(B(0xFF0E1016), null, new Rect(0, 0, w, h));
        var (x0, y0) = RainMaps.TileXY(m.North, m.West);
        var (x1, y1) = RainMaps.TileXY(m.South, m.East);
        Point P(double tx, double ty) => new((tx - x0) / (x1 - x0) * w, (ty - y0) / (y1 - y0) * h);
        // the city lights, a little dimmed so the rain colours stay the brightest thing on the map
        dc.PushOpacity(0.8);
        foreach (var (x, y, img) in _tiles)
        {
            var a = P(x, y); var b = P(x + 1, y + 1);
            dc.DrawImage(img, new Rect(a, b));
        }
        dc.Pop();
        dc.DrawRectangle(B(0x26000000), null, new Rect(0, 0, w, h));
        // the rain: pixel centres on the grid points (half a step beyond the outer points)
        if (_frames.Count > 0)
        {
            double dLon = 2 * RainMap.HalfLon / (RainMap.Cols - 1), dLat = 2 * RainMap.HalfLat / (RainMap.Rows - 1);
            var nw = RainMaps.TileXY(m.North + dLat / 2, m.West - dLon / 2); var se = RainMaps.TileXY(m.South - dLat / 2, m.East + dLon / 2);
            dc.DrawImage(_frames[Math.Clamp(_frame, 0, _frames.Count - 1)], new Rect(P(nw.X, nw.Y), P(se.X, se.Y)));
        }
        // you are here
        var me = RainMaps.TileXY(m.Lat, m.Lon);
        var c = P(me.X, me.Y);
        dc.DrawEllipse(B(0x55FFFFFF), null, c, 9, 9);
        dc.DrawEllipse(B(0xFFFFFFFF), new Pen(B(0xFF3767C6), 2), c, 4.5, 4.5);
        var name = new FormattedText(m.Place, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, 11, B(0xF2FFFFFF), 1.25);
        Haloed(dc, name, new Point(c.X + 10, c.Y - name.Height / 2));
        // the time of the frame and the loop's dots
        string when = _frame == 0 ? "Now" : $"+{(int)Math.Round((m.Times[_frame] - m.Times[0]).TotalMinutes)} min";
        var t = new FormattedText(when + (m.Demo ? " · demo" : ""), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 12, B(0xFFFFFFFF), 1.25);
        dc.DrawRoundedRectangle(B(0xA0000000), null, new Rect(8, h - 26, t.Width + 16, 20), 10, 10);
        dc.DrawText(t, new Point(16, h - 16 - t.Height / 2));
        for (int i = 0; i < m.Frames; i++)
            dc.DrawEllipse(B(i == _frame ? 0xFFFFFFFF : 0x55FFFFFF), null, new Point(t.Width + 34 + i * 9, h - 16), 2.6, 2.6);
        var credit = new FormattedText("Map NASA Earth at Night · forecast Open-Meteo", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 9, B(0x99FFFFFF), 1.25);
        Haloed(dc, credit, new Point(w - credit.Width - 8, 6));
        dc.Pop();
    }

    private static readonly Pen Halo = MakeHalo();
    private static Pen MakeHalo() { var p = new Pen(B(0x99000000), 2.5) { LineJoin = PenLineJoin.Round }; p.Freeze(); return p; }

    /// <summary>Text with a soft dark edge, readable over the bright city lights.</summary>
    private static void Haloed(DrawingContext dc, FormattedText t, Point at)
    {
        dc.DrawGeometry(null, Halo, t.BuildGeometry(at));
        dc.DrawText(t, at);
    }
}
