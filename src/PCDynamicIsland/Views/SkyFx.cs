using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The island in the weather, live for as long as it lasts: thin rain falling across it while it rains, the same with a flash of
/// lightning now and then in a thunderstorm, a drifting amber haze with blown dust in a dust storm. Light: 24 frames a second, brushes
/// made once, and it sleeps while the island is hidden or effects are reduced (a game in front, low battery).
/// </summary>
public sealed class SkyFx : FrameworkElement
{
    private Sky _sky = Sky.Clear;
    private bool _running, _allowed = true;
    private double _t;
    private TimeSpan _last;
    public double Corner { get; set; } = 17;

    public SkyFx() { IsHitTestVisible = false; IsVisibleChanged += (_, _) => Update(); }

    public Sky State { get => _sky; set { if (_sky == value) return; _sky = value; Update(); InvalidateVisual(); } }
    /// <summary>False while effects are reduced (it then stays still and invisible).</summary>
    public bool Allowed { get => _allowed; set { if (_allowed == value) return; _allowed = value; Update(); InvalidateVisual(); } }

    private void Update()
    {
        bool run = _sky != Sky.Clear && _allowed && IsVisible;
        if (run == _running) return;
        _running = run;
        if (run) { _last = TimeSpan.Zero; CompositionTarget.Rendering += OnFrame; }
        else CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? s, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (_last != TimeSpan.Zero && (now - _last).TotalMilliseconds < 1000.0 / 24 - 1.5) return;
        _t += _last == TimeSpan.Zero ? 0.04 : Math.Min(0.1, (now - _last).TotalSeconds);
        _last = now;
        InvalidateVisual();
    }

    private static double R(int i, int salt) { uint x = (uint)(i * 374761393 + salt * 668265263); x = (x ^ (x >> 13)) * 1274126177; return ((x ^ (x >> 16)) & 0xFFFFFF) / (double)0xFFFFFF; }
    private static T F<T>(T f) where T : Freezable { f.Freeze(); return f; }

    private static readonly Pen RainPen = F(new Pen(F(new LinearGradientBrush(Color.FromArgb(0, 0xB8, 0xDC, 0xFF), Color.FromArgb(0x8C, 0xB8, 0xDC, 0xFF), 90)), 1.1));
    private static readonly Brush RainTint = F(new LinearGradientBrush(Color.FromArgb(0x2E, 0x4C, 0x9D, 0xFF), Color.FromArgb(0x08, 0x4C, 0x9D, 0xFF), 90));
    private static readonly Brush DustHaze = F(new LinearGradientBrush(new GradientStopCollection
        { new(Color.FromArgb(0x50, 0xC8, 0x8A, 0x3C), 0), new(Color.FromArgb(0x24, 0xE0, 0xA8, 0x60), 0.5), new(Color.FromArgb(0x48, 0xB0, 0x74, 0x30), 1) }, 0));
    private static readonly Brush DustGrain = F(new SolidColorBrush(Color.FromArgb(0x9C, 0xF0, 0xC8, 0x8C)));
    private static readonly Brush Flash = F(new SolidColorBrush(Color.FromArgb(0x55, 0xE8, 0xF0, 0xFF)));

    protected override void OnRender(DrawingContext dc)
    {
        if (_sky == Sky.Clear || !_allowed) return;
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), Corner, Corner));
        if (_sky == Sky.Dust) Dust(dc, w, h); else Rain(dc, w, h, _sky == Sky.Storm);
        dc.Pop();
    }

    private void Rain(DrawingContext dc, double w, double h, bool storm)
    {
        dc.DrawRectangle(RainTint, null, new Rect(0, 0, w, h));
        // streaks fall at a slant; how many depends on the size (the resting pill gets a few, a card more)
        int n = (int)Math.Clamp(w * h / (storm ? 420 : 650), 6, 70);
        double len = Math.Clamp(h * 0.35, 7, 16), slant = 0.28;
        for (int i = 0; i < n; i++)
        {
            double speed = (storm ? 230 : 170) * (0.8 + 0.4 * R(i, 1));
            double period = (h + len) / speed;
            double ph = (_t + R(i, 2) * period) % period;
            double y = -len + ph * speed, x = R(i, 3) * (w + h * slant) - h * slant + y * slant;
            dc.DrawLine(RainPen, new Point(x, y), new Point(x + len * slant, y + len));
        }
        if (storm)
        {
            // a lightning flash every few seconds: two quick pulses
            double c = _t % 6.5;
            if (c is > 0.0 and < 0.09 or > 0.18 and < 0.26) dc.DrawRectangle(Flash, null, new Rect(0, 0, w, h));
        }
    }

    private void Dust(DrawingContext dc, double w, double h)
    {
        // the haze drifts slowly sideways
        double shift = Math.Sin(_t * 0.35) * w * 0.15;
        dc.PushTransform(new TranslateTransform(shift, 0));
        dc.DrawRectangle(DustHaze, null, new Rect(-w * 0.2, 0, w * 1.4, h));
        dc.Pop();
        int n = (int)Math.Clamp(w * h / 500, 8, 80);
        for (int i = 0; i < n; i++)
        {
            double speed = 60 + 90 * R(i, 1), period = (w + 20) / speed;
            double ph = (_t + R(i, 2) * period) % period;
            double x = -10 + ph * speed, y = R(i, 3) * h + Math.Sin(_t * 2 + i) * 2.5;
            double r = 0.6 + 1.1 * R(i, 4);
            dc.DrawEllipse(DustGrain, null, new Point(x, y), r, r);
        }
    }
}
