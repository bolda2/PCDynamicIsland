using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// Text whose changed characters roll like an odometer: the old digit slides out and the new one slides in (up when the number grows,
/// down when it counts down). Unchanged characters stay still. Right-aligned, so numbers grow to the left. Frames run only while rolling.
/// </summary>
public sealed class RollingText : FrameworkElement
{
    private string _text = "", _old = "";
    private int[] _dirs = Array.Empty<int>();
    private double _k = 1;
    private bool _running;
    private TimeSpan _last;
    private Brush _fg = Brushes.White;
    private FontFamily _family = new("Segoe UI Variable Display, Segoe UI");
    private double _size = 11.5;
    private FontWeight _weight = FontWeights.SemiBold;

    /// <summary>Roll on change (off = plain text swap, e.g. reduced effects).</summary>
    public bool Animate { get; set; } = true;
    public double Duration { get; set; } = 0.34;
    /// <summary>Right-aligned (numbers grow to the left) or left-aligned inside the element's width.</summary>
    public bool RightAlign { get; set; } = true;

    public string Text
    {
        get => _text;
        set
        {
            value ??= "";
            if (value == _text) return;
            bool roll = Animate && _text.Length > 0 && value.Length > 0 && IsVisible;
            _old = _text; _text = value;
            _dirs = roll ? RollLogic.Directions(_old, _text) : new int[_text.Length];
            _k = roll ? 0 : 1;
            InvalidateMeasure(); InvalidateVisual();
            if (roll) Start();
        }
    }

    public Brush Foreground { get => _fg; set { _fg = value ?? Brushes.White; InvalidateVisual(); } }
    public FontFamily FontFamily { get => _family; set { _family = value; InvalidateMeasure(); InvalidateVisual(); } }
    public double FontSize { get => _size; set { _size = value; InvalidateMeasure(); InvalidateVisual(); } }
    public FontWeight FontWeight { get => _weight; set { _weight = value; InvalidateMeasure(); InvalidateVisual(); } }

    public RollingText()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Unloaded += (_, _) => Stop();
    }

    private void Start()
    {
        if (_running) return;
        _running = true; _last = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void Stop()
    {
        if (!_running) return;
        _running = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (_last != TimeSpan.Zero && (now - _last).TotalMilliseconds < FrameGate.SoftMinMs) return;
        double dt = _last == TimeSpan.Zero ? 0.016 : Math.Min(0.05, (now - _last).TotalSeconds);
        _last = now;
        _k = Math.Min(1, _k + dt / Math.Max(0.05, Duration));
        InvalidateVisual();
        if (_k >= 1 || !IsVisible) { _k = 1; Stop(); }
    }

    // text pieces are built once and reused for every frame of the roll (zero allocations while moving)
    private readonly System.Collections.Generic.Dictionary<string, FormattedText> _cache = new();
    private object? _cacheKey;

    private FormattedText Ft(string s)
    {
        var key = (_family, _size, _weight, _fg);
        if (!Equals(key, _cacheKey) || _cache.Count > 256) { _cache.Clear(); _cacheKey = key; }
        if (_cache.TryGetValue(s, out var ft)) return ft;
        ft = new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(_family, FontStyles.Normal, _weight, FontStretches.Normal),
            _size, _fg, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        _cache[s] = ft;
        return ft;
    }

    protected override Size MeasureOverride(Size available)
    {
        var ft = Ft(_text.Length > 0 ? _text : " ");
        return new Size(_text.Length > 0 ? Math.Ceiling(ft.WidthIncludingTrailingWhitespace) : 0, Math.Ceiling(ft.Height));
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_text.Length == 0) return;
        double W = ActualWidth, H = ActualHeight;
        if (_k >= 1) { var all = Ft(_text); dc.DrawText(all, new Point(RightAlign ? W - all.WidthIncludingTrailingWhitespace : 0, (H - all.Height) / 2)); return; }
        // ease out with a little settle at the end
        double x = _k, e = 1 + 2.2 * Math.Pow(x - 1, 3) + 1.2 * Math.Pow(x - 1, 2);
        double newW = Ft(_text).WidthIncludingTrailingWhitespace, oldW = Ft(_old).WidthIncludingTrailingWhitespace;
        double nx = RightAlign ? W - newW : 0, ox = RightAlign ? W - oldW : 0;
        int shift = _text.Length - _old.Length;
        // left edge of each character of the new and old strings
        var nPos = new double[_text.Length + 1]; for (int i = 0; i < _text.Length; i++) nPos[i + 1] = Ft(_text[..(i + 1)]).WidthIncludingTrailingWhitespace;
        var oPos = new double[_old.Length + 1]; for (int i = 0; i < _old.Length; i++) oPos[i + 1] = Ft(_old[..(i + 1)]).WidthIncludingTrailingWhitespace;
        double ty = (H - Ft(_text).Height) / 2, travel = H * 0.85;
        for (int i = 0; i < _text.Length; i++)
        {
            var ft = Ft(_text[i].ToString());
            int d = i < _dirs.Length ? _dirs[i] : 0;
            if (d == 0) { dc.DrawText(ft, new Point(nx + nPos[i], ty)); continue; }
            dc.PushOpacity(Math.Clamp(e * 1.4, 0, 1));
            dc.DrawText(ft, new Point(nx + nPos[i], ty + d * (1 - e) * travel));
            dc.Pop();
        }
        // characters leaving (changed, or dropped when the string got shorter)
        for (int j = 0; j < _old.Length; j++)
        {
            int i = j + shift;
            int d = i >= 0 && i < _dirs.Length ? _dirs[i] : (shift < 0 ? RollLogic.Compare(_old, _text) : 0);
            if (i >= 0 && i < _dirs.Length && d == 0) continue;
            if (d == 0) d = 1;
            var ft = Ft(_old[j].ToString());
            dc.PushOpacity(Math.Clamp(1 - e * 1.4, 0, 1));
            dc.DrawText(ft, new Point(ox + oPos[j], ty - d * e * travel));
            dc.Pop();
        }
    }
}
