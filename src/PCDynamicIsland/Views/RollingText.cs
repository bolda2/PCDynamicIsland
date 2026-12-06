using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// Text whose changed characters roll like an odometer: the old digit slides out and the new one slides in (up when the number grows,
/// down when it counts down). Unchanged characters stay still. Right-aligned, so numbers grow to the left. Frames run only while rolling.
/// With <see cref="Emphasis"/> the numbers are drawn a size bigger, bold and brighter and their units ("PM", "%", "MB/s") smaller and quieter;
/// with <see cref="Halo"/> a soft dark outline keeps the letters readable over a veined stone.
/// </summary>
public sealed class RollingText : FrameworkElement
{
    private string _text = "", _old = "";
    private int[] _dirs = Array.Empty<int>();
    private RunKind[] _kNew = Array.Empty<RunKind>(), _kOld = Array.Empty<RunKind>();
    private double _k = 1;
    private bool _running;
    private TimeSpan _last;
    private Brush _fg = Brushes.White, _numBrush = Brushes.White, _unitBrush = Brushes.White;
    private FontFamily _family = new("Segoe UI Variable Display, Segoe UI");
    private double _size = 11.5;
    private FontWeight _weight = FontWeights.SemiBold;
    private bool _emph, _halo;

    /// <summary>Roll on change (off = plain text swap, e.g. reduced effects).</summary>
    public bool Animate { get; set; } = true;
    public double Duration { get; set; } = 0.34;
    /// <summary>Right-aligned (numbers grow to the left) or left-aligned inside the element's width.</summary>
    public bool RightAlign { get; set; } = true;

    /// <summary>Numbers bold, a size bigger and brighter; units smaller and quieter; words as they are.</summary>
    public bool Emphasis
    {
        get => _emph;
        set
        {
            if (_emph == value) return;
            _emph = value;
            _kNew = value ? TextRuns.Classify(_text) : Array.Empty<RunKind>();
            _kOld = value ? TextRuns.Classify(_old) : Array.Empty<RunKind>();
            ClearCaches(); InvalidateMeasure(); InvalidateVisual();
        }
    }

    /// <summary>A soft dark outline around the letters.</summary>
    public bool Halo { get => _halo; set { if (_halo == value) return; _halo = value; InvalidateVisual(); } }

    public string Text
    {
        get => _text;
        set
        {
            value ??= "";
            if (value == _text) return;
            bool roll = Animate && _text.Length > 0 && value.Length > 0 && IsVisible;
            _old = _text; _text = value;
            _kOld = _kNew; _kNew = _emph ? TextRuns.Classify(_text) : Array.Empty<RunKind>();
            _prefix.Clear();
            _dirs = roll ? RollLogic.Directions(_old, _text) : new int[_text.Length];
            _k = roll ? 0 : 1;
            InvalidateMeasure(); InvalidateVisual();
            if (roll) Start();
        }
    }

    public Brush Foreground
    {
        get => _fg;
        set
        {
            _fg = value ?? Brushes.White;
            if (_fg is SolidColorBrush sb)
            {
                var c = sb.Color; uint argb = ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
                _numBrush = Solid(StatLook.Number(argb)); _unitBrush = Solid(StatLook.Unit(argb));
            }
            else { _numBrush = _fg; _unitBrush = _fg; }
            ClearCaches(); InvalidateVisual();
        }
    }
    public FontFamily FontFamily { get => _family; set { _family = value; ClearCaches(); InvalidateMeasure(); InvalidateVisual(); } }
    public double FontSize { get => _size; set { _size = value; ClearCaches(); InvalidateMeasure(); InvalidateVisual(); } }
    public FontWeight FontWeight { get => _weight; set { _weight = value; ClearCaches(); InvalidateMeasure(); InvalidateVisual(); } }

    public RollingText()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Unloaded += (_, _) => Stop();
    }

    private static SolidColorBrush Solid(uint argb)
    {
        var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)); b.Freeze();
        return b;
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
    private sealed class Piece { public FormattedText Ft = null!; public Geometry? Outline; public bool OutlineBuilt; }
    private readonly Dictionary<(string S, bool New), Piece> _prefix = new();     // whole strings and their growing prefixes (new text / old text)
    private readonly Dictionary<(char C, RunKind K), Piece> _chars = new();       // single characters, by the kind of run they sit in

    private void ClearCaches() { _prefix.Clear(); _chars.Clear(); }

    private static RunKind KindAt(RunKind[] kinds, int i) => i < kinds.Length ? kinds[i] : RunKind.Word;

    private FormattedText Build(string s, RunKind[] kinds)
    {
        var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(_family, FontStyles.Normal, _weight, FontStretches.Normal),
            _size, _fg, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (!_emph) return ft;
        int i = 0;
        while (i < s.Length)
        {
            var kd = KindAt(kinds, i);
            int j = i + 1;
            while (j < s.Length && KindAt(kinds, j) == kd) j++;
            if (kd == RunKind.Number)
            {
                ft.SetFontWeight(FontWeights.Bold, i, j - i); ft.SetFontSize(_size * StatLook.NumberScale, i, j - i); ft.SetForegroundBrush(_numBrush, i, j - i);
            }
            else if (kd == RunKind.Unit)
            {
                ft.SetFontWeight(FontWeights.Normal, i, j - i); ft.SetFontSize(_size * StatLook.UnitScale, i, j - i); ft.SetForegroundBrush(_unitBrush, i, j - i);
            }
            i = j;
        }
        return ft;
    }

    private Piece Prefix(string s, bool isNew)
    {
        if (_prefix.TryGetValue((s, isNew), out var p)) return p;
        if (_prefix.Count > 256) _prefix.Clear();
        p = new Piece { Ft = Build(s, isNew ? _kNew : _kOld) };
        _prefix[(s, isNew)] = p;
        return p;
    }

    private Piece Glyph(char c, RunKind kind)
    {
        if (_chars.TryGetValue((c, kind), out var p)) return p;
        if (_chars.Count > 256) _chars.Clear();
        p = new Piece { Ft = Build(c.ToString(), new[] { kind }) };
        _chars[(c, kind)] = p;
        return p;
    }

    // three strokes of growing width and falling opacity = a soft dark glow hugging the letters
    private static readonly Pen HaloWide = MakePen(4.4, 0x16), HaloMid = MakePen(3.0, 0x2A), HaloTight = MakePen(1.7, 0x52);
    private static Pen MakePen(double w, byte a)
    {
        var b = new SolidColorBrush(Color.FromArgb(a, 0, 0, 0)); b.Freeze();
        var p = new Pen(b, w) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze();
        return p;
    }

    private static Geometry? OutlineOf(Piece p)
    {
        if (!p.OutlineBuilt)
        {
            p.OutlineBuilt = true;
            try { var g = p.Ft.BuildGeometry(new Point(0, 0)); if (g != null && !g.IsEmpty()) { g.Freeze(); p.Outline = g; } } catch { }
        }
        return p.Outline;
    }

    private void Draw(DrawingContext dc, Piece p, double x, double y)
    {
        if (_halo && OutlineOf(p) is { } g)
        {
            dc.PushTransform(new TranslateTransform(x, y));
            dc.DrawGeometry(null, HaloWide, g); dc.DrawGeometry(null, HaloMid, g); dc.DrawGeometry(null, HaloTight, g);
            dc.Pop();
        }
        dc.DrawText(p.Ft, new Point(x, y));
    }

    protected override Size MeasureOverride(Size available)
    {
        var ft = Prefix(_text.Length > 0 ? _text : " ", true).Ft;
        return new Size(_text.Length > 0 ? Math.Ceiling(ft.WidthIncludingTrailingWhitespace) : 0, Math.Ceiling(ft.Height));
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_text.Length == 0) return;
        double W = ActualWidth, H = ActualHeight;
        var all = Prefix(_text, true);
        if (_k >= 1) { Draw(dc, all, RightAlign ? W - all.Ft.WidthIncludingTrailingWhitespace : 0, (H - all.Ft.Height) / 2); return; }
        // ease out with a little settle at the end
        double x = _k, e = 1 + 2.2 * Math.Pow(x - 1, 3) + 1.2 * Math.Pow(x - 1, 2);
        double newW = all.Ft.WidthIncludingTrailingWhitespace, oldW = Prefix(_old, false).Ft.WidthIncludingTrailingWhitespace;
        double nx = RightAlign ? W - newW : 0, ox = RightAlign ? W - oldW : 0;
        int shift = _text.Length - _old.Length;
        // left edge of each character of the new and old strings
        var nPos = new double[_text.Length + 1]; for (int i = 0; i < _text.Length; i++) nPos[i + 1] = Prefix(_text[..(i + 1)], true).Ft.WidthIncludingTrailingWhitespace;
        var oPos = new double[_old.Length + 1]; for (int i = 0; i < _old.Length; i++) oPos[i + 1] = Prefix(_old[..(i + 1)], false).Ft.WidthIncludingTrailingWhitespace;
        // characters of different sizes (a bold number next to a small unit) share one baseline
        double baseline = (H - all.Ft.Height) / 2 + all.Ft.Baseline, travel = H * 0.85;
        for (int i = 0; i < _text.Length; i++)
        {
            var g = Glyph(_text[i], KindAt(_kNew, i));
            double ty = baseline - g.Ft.Baseline;
            int d = i < _dirs.Length ? _dirs[i] : 0;
            if (d == 0) { Draw(dc, g, nx + nPos[i], ty); continue; }
            dc.PushOpacity(Math.Clamp(e * 1.4, 0, 1));
            Draw(dc, g, nx + nPos[i], ty + d * (1 - e) * travel);
            dc.Pop();
        }
        // characters leaving (changed, or dropped when the string got shorter)
        for (int j = 0; j < _old.Length; j++)
        {
            int i = j + shift;
            int d = i >= 0 && i < _dirs.Length ? _dirs[i] : (shift < 0 ? RollLogic.Compare(_old, _text) : 0);
            if (i >= 0 && i < _dirs.Length && d == 0) continue;
            if (d == 0) d = 1;
            var g = Glyph(_old[j], KindAt(_kOld, j));
            dc.PushOpacity(Math.Clamp(1 - e * 1.4, 0, 1));
            Draw(dc, g, ox + oPos[j], baseline - g.Ft.Baseline - d * e * travel);
            dc.Pop();
        }
    }
}
