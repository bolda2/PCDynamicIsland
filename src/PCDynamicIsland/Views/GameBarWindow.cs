using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The in-game bar: a slim capsule in a corner of the game's screen with FPS, CPU and GPU load and temperature, ping, who's talking on
/// Discord and the time. Click-through, never takes the focus, no shadows or blur, and it redraws only when a number changes (about
/// once a second), so it costs the game next to nothing. A goal or a low mouse battery slides in for a few seconds in place of the numbers.
/// </summary>
public sealed class GameBarWindow : Window
{
    private readonly TextBlock _stats, _flash;
    private readonly Border _pill, _accent;
    private readonly DispatcherTimer _flashTimer = new();
    private string _shown = "";
    private GameBarCorner _corner;
    private IntPtr _hwnd;
    private (int, int, int) _lastPlace;

    private static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
    private static readonly FontFamily Emoji = new("Segoe UI Emoji, Segoe UI Variable Display, Segoe UI");

    public GameBarWindow(GameBarCorner corner)
    {
        _corner = corner;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true; Focusable = false;
        IsHitTestVisible = false; SizeToContent = SizeToContent.WidthAndHeight; WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -2000; Top = -2000;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

        _stats = new TextBlock { FontFamily = Display, FontSize = 11.5, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        // tabular digits: 98 -> 112 fps doesn't make the bar jiggle
        Typography.SetNumeralAlignment(_stats, FontNumeralAlignment.Tabular);
        _flash = new TextBlock { FontFamily = Emoji, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center, Opacity = 0, MaxWidth = 460, TextTrimming = TextTrimming.CharacterEllipsis };
        _accent = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 5, 8, 5), Opacity = 0 };
        var grid = new Grid();
        grid.Children.Add(_stats);
        grid.Children.Add(_flash);
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_accent, Dock.Left);
        row.Children.Add(_accent);
        row.Children.Add(grid);
        _pill = new Border
        {
            // thin smoked glass: the game shows through, the numbers stay readable on bright and dark scenes alike
            Child = row, Height = 24, CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 0, 11, 0), Margin = new Thickness(0),
            Background = Frozen(new LinearGradientBrush(Color.FromArgb(0xB8, 0x16, 0x18, 0x1E), Color.FromArgb(0xB8, 0x0A, 0x0B, 0x0F), 90)),
            BorderBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF))), BorderThickness = new Thickness(1),
        };
        Content = _pill;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.AddExStyle(_hwnd, NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TRANSPARENT);
        };
        SizeChanged += (_, _) => Place();
        _flashTimer.Tick += (_, _) => EndFlash();
    }

    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }
    private static readonly System.Collections.Generic.Dictionary<uint, SolidColorBrush> Brushes_ = new();
    private static SolidColorBrush B(uint argb)
    {
        if (!Brushes_.TryGetValue(argb, out var b))
            Brushes_[argb] = b = Frozen(new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)));
        return b;
    }

    public GameBarCorner Corner { get => _corner; set { if (_corner == value) return; _corner = value; Place(); } }

    /// <summary>New numbers: redraws only if the text actually changed.</summary>
    public void Update(GameBarStats s)
    {
        string key = $"{s.Fps}|{Round(s.CpuLoad)}|{Round(s.CpuTemp)}|{Round(s.GpuLoad)}|{Round(s.GpuTemp)}|{Round(s.Ping)}|{string.Join(",", s.Speakers)}|{Formatters.Time(s.Local)}";
        if (key == _shown) return;
        _shown = key;
        var runs = _stats.Inlines;
        runs.Clear();
        void Gap() { if (runs.Count > 0) runs.Add(new Run("  ·  ") { Foreground = B(0x33FFFFFF) }); }
        void Label(string t) => runs.Add(new Run(t + " ") { Foreground = B(GameBarLogic.Label), FontSize = 10 });
        void Value(string t, uint c, bool bold = true) => runs.Add(new Run(t) { Foreground = B(c), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal });

        if (s.Fps is int fps) { Value(fps.ToString(System.Globalization.CultureInfo.InvariantCulture), GameBarLogic.FpsColor(fps)); runs.Add(new Run(" fps") { Foreground = B(GameBarLogic.Label), FontSize = 10 }); }
        if (s.CpuLoad != null || s.CpuTemp != null)
        {
            Gap(); Label("CPU");
            if (s.CpuLoad is { } cl) Value(GameBarLogic.Pct(cl), GameBarLogic.LoadColor(cl));
            if (s.CpuTemp is { } ct) { if (s.CpuLoad != null) runs.Add(new Run(" ")); Value(GameBarLogic.Deg(ct), GameBarLogic.TempColor(ct, false), false); }
        }
        if (s.GpuLoad != null || s.GpuTemp != null)
        {
            Gap(); Label("GPU");
            if (s.GpuLoad is { } gl) Value(GameBarLogic.Pct(gl), GameBarLogic.LoadColor(gl));
            if (s.GpuTemp is { } gt) { if (s.GpuLoad != null) runs.Add(new Run(" ")); Value(GameBarLogic.Deg(gt), GameBarLogic.TempColor(gt, true), false); }
        }
        if (s.Ping is { } p)
        {
            Gap();
            runs.Add(new Run("● ") { Foreground = B(GameBarLogic.PingColor(p)), FontSize = 7, BaselineAlignment = BaselineAlignment.Center });
            Value(Math.Round(p).ToString(System.Globalization.CultureInfo.InvariantCulture), GameBarLogic.Value);
            runs.Add(new Run(" ms") { Foreground = B(GameBarLogic.Label), FontSize = 10 });
        }
        if (GameBarLogic.SpeakersText(s.Speakers) is { Length: > 0 } talk)
        {
            Gap();
            runs.Add(new Run(" ") { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 11, Foreground = B(GameBarLogic.Speak), BaselineAlignment = BaselineAlignment.Center });
            Value(talk, GameBarLogic.Speak);
        }
        Gap();
        Value(Formatters.Time(s.Local), 0x99FFFFFF, false);
    }

    private static string Round(double? v) => v is { } x ? Math.Round(x).ToString(System.Globalization.CultureInfo.InvariantCulture) : "";

    /// <summary>A message in place of the numbers for a few seconds (a goal: the team colour runs down the left edge).</summary>
    public void Flash(GameBarFlash f)
    {
        _flash.Text = $"{f.Glyph}  {f.Text}";
        _accent.Background = B(f.Argb | 0xFF000000);
        var d = TimeSpan.FromMilliseconds(180);
        _stats.BeginAnimation(OpacityProperty, new DoubleAnimation(0, d));
        _flash.BeginAnimation(OpacityProperty, new DoubleAnimation(1, d));
        _accent.BeginAnimation(OpacityProperty, new DoubleAnimation(1, d));
        _pill.BorderBrush = B(0x66000000 | (f.Argb & 0xFFFFFF));
        _flashTimer.Stop();
        _flashTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(f.Seconds, 2, 12));
        _flashTimer.Start();
        if (IsVisible) Raise();
    }

    private void EndFlash()
    {
        _flashTimer.Stop();
        var d = TimeSpan.FromMilliseconds(220);
        _stats.BeginAnimation(OpacityProperty, new DoubleAnimation(1, d));
        _flash.BeginAnimation(OpacityProperty, new DoubleAnimation(0, d));
        _accent.BeginAnimation(OpacityProperty, new DoubleAnimation(0, d));
        _pill.BorderBrush = B(0x2AFFFFFF);
    }

    /// <summary>Into its corner of the screen the game is on (pixels, so it is exact on any scaling).</summary>
    public void Place()
    {
        if (_hwnd == IntPtr.Zero || !IsVisible) return;
        var fg = NativeMethods.GetForegroundWindow();
        var mon = NativeMethods.MonitorFromWindow(fg != IntPtr.Zero ? fg : _hwnd, 2);
        var mi = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(mon, ref mi)) return;
        var src = PresentationSource.FromVisual(this);
        double sx = src?.CompositionTarget?.TransformToDevice.M11 ?? 1, sy = src?.CompositionTarget?.TransformToDevice.M22 ?? 1;
        int w = (int)Math.Ceiling(ActualWidth * sx), h = (int)Math.Ceiling(ActualHeight * sy);
        var (x, y) = GameBarLogic.Place(_corner, mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom, w, h, (int)(10 * sx));
        NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_TOPMOST, x, y, 0, 0, 0x0001 /*NOSIZE*/ | NativeMethods.SWP_NOACTIVATE);
        if (w > 0 && (x, y) != (_lastPlace.Item1, _lastPlace.Item2) && Math.Abs(x - _lastPlace.Item1) > 40 && Environment.TickCount64 - _placeLogged > 600_000) { _placeLogged = Environment.TickCount64; Logger.Info($"In-game bar at {x},{y} ({w}x{h} px)"); }
        _lastPlace = (x, y, w);
    }

    private long _placeLogged;

    /// <summary>Back on top (a borderless game can be topmost too).</summary>
    public void Raise()
    {
        if (_hwnd != IntPtr.Zero)
            NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0, 0x0001 | 0x0002 /*NOMOVE*/ | NativeMethods.SWP_NOACTIVATE);
    }

    public void ShowBar()
    {
        if (!IsVisible) Show();
        Place();
    }
}
