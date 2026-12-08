using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The match clock: a little gold-rimmed tab riding on the score bug, with the minute and a red dot that blinks while the ball is in play;
/// added time in amber ("90+4′"), HT in amber, FT in grey.
/// </summary>
public sealed class MatchClockTab : FrameworkElement
{
    public const double TabHeight = 15;

    private ScoreBugData? _d;
    private bool _lit = true, _motion = true;
    private (FormattedText? Main, FormattedText? Added, bool Dot) _text;
    private readonly DispatcherTimer _blink = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(900) };

    private static readonly Typeface Number = new(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Brush Back = Solid(0xF50E0E12), Ivory = Solid(0xFFF8F5EE), Amber = Solid(0xFFFFB020), Grey = Solid(0xFFB9B9C2),
        Red = Solid(0xFFFF4B4B), Halo = Solid(0x55FF4B4B), RedDim = Solid(0xFF8E2E2E), Shadow = Solid(0x66000000);

    public MatchClockTab()
    {
        _blink.Tick += (_, _) => { _lit = !_lit; InvalidateVisual(); };
        IsVisibleChanged += (_, _) => UpdateBlink();
        Unloaded += (_, _) => _blink.Stop();
    }

    /// <summary>Whether the live dot may blink (off while effects are reduced).</summary>
    public bool Motion
    {
        get => _motion;
        set { if (_motion == value) return; _motion = value; UpdateBlink(); }
    }

    /// <summary>Something to show: the match has a clock (not before kick-off).</summary>
    public bool HasClock => _d is { Status.Length: > 0 };

    public void Show(ScoreBugData? data)
    {
        _d = data;
        _text = default;
        if (data is { Status.Length: > 0 })
        {
            var (_, minute, added) = data.Dial();
            bool word = data.Status is "HT" or "FT" or "PEN";
            _text = (Text(word ? minute : minute + (added.Length == 0 ? "′" : ""), data.Status == "FT" ? Grey : word ? Amber : Ivory),
                added.Length == 0 ? null : Text(added + "′", Amber), !word);
        }
        UpdateBlink();
        InvalidateMeasure();
        InvalidateVisual();
    }

    private FormattedText Text(string s, Brush b) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Number, 11, b, null, TextFormattingMode.Display, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private void UpdateBlink()
    {
        bool on = _motion && IsVisible && _d is { InPlay: true } && _d.Status is not "HT" and not "PEN";
        if (on == _blink.IsEnabled) return;
        if (on) _blink.Start(); else { _blink.Stop(); _lit = true; InvalidateVisual(); }
    }

    private double ContentWidth => (_text.Dot ? 10 : 0) + (_text.Main?.WidthIncludingTrailingWhitespace ?? 0) + (_text.Added?.WidthIncludingTrailingWhitespace ?? 0);

    protected override Size MeasureOverride(Size available) => HasClock ? new Size(Math.Ceiling(Math.Max(30, ContentWidth + 14)), TabHeight) : new Size(0, 0);

    protected override void OnRender(DrawingContext dc)
    {
        if (!HasClock || _text.Main is not { } main) return;
        double w = ActualWidth, h = ActualHeight, cy = h / 2;
        var tab = new Rect(0.5, 0.5, w - 1, h - 1);
        dc.DrawRoundedRectangle(Shadow, null, new Rect(tab.X, tab.Y + 1, tab.Width, tab.Height), tab.Height / 2, tab.Height / 2);
        var rim = new Pen(MarbleFinish.Rim, 1);
        dc.DrawRoundedRectangle(Back, rim, tab, tab.Height / 2, tab.Height / 2);
        double x = (w - ContentWidth) / 2;
        if (_text.Dot)
        {
            if (_lit) dc.DrawEllipse(Halo, null, new Point(x + 2.5, cy), 4, 4);
            dc.DrawEllipse(_lit ? Red : RedDim, null, new Point(x + 2.5, cy), 2.2, 2.2);
            x += 10;
        }
        dc.DrawText(main, new Point(x, cy - main.Height / 2));
        if (_text.Added is { } added) dc.DrawText(added, new Point(x + main.WidthIncludingTrailingWhitespace, cy - added.Height / 2));
    }

    private static Brush Solid(uint c)
    {
        var b = new SolidColorBrush(Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c));
        b.Freeze();
        return b;
    }
}
