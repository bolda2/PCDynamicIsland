using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Windows.Threading;

namespace PCDynamicIsland.Core;

/// <summary>
/// Puts the right picture in the tray at the right moment. It only swaps the icon when the picture changes, keeps a small cache of the
/// ones it has drawn, and sleeps completely when there is nothing to animate.
/// </summary>
public sealed class TrayAnimator : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private readonly TrayMotion _motion = new();
    private readonly Dictionary<(TrayStyle, TrayMood, int, int, int, int, int), (Icon Icon, IntPtr Handle)> _cache = new();
    private (TrayStyle, TrayMood, int, int, int, int, int) _shown;
    private bool _hasShown;
    private TrayState _state = TrayState.Normal;
    private TrayStyle _style;
    private bool _coloured = true;
    private int _size = 16;
    private Color _goal = Color.White, _ping = Color.White;

    /// <summary>The island's measure of the music's bass (0..1, -1 when it isn't measuring).</summary>
    public Func<float>? Bass { get; set; }

    public TrayAnimator(NotifyIcon icon)
    {
        _icon = icon;
        _timer.Tick += (_, _) => Step();
        Resize();
    }

    /// <summary>The tray's icon size follows the main screen's scaling (16 px at 100 %, 20 at 125 %).</summary>
    public void Resize()
    {
        int size = Math.Clamp((int)Math.Round(16 * NativeMethods.MonitorScaleAt(0, 0)), 16, 64);
        if (size == _size && _hasShown) return;
        _size = size;
        Step();
    }

    public void Configure(TrayStyle style, bool animate)
    {
        _style = Enum.IsDefined(style) ? style : TrayStyle.Island;
        _motion.Animate = animate;
        Step();
    }

    public void SetState(TrayState state, bool coloured)
    {
        _state = state;
        _coloured = coloured;
        Step();
    }

    public void SetPace(bool game, bool calm)
    {
        if (_motion.Game == game && _motion.Calm == calm) return;
        _motion.Game = game;
        _motion.Calm = calm;
        Step();
    }

    public void Goal(uint teamArgb)
    {
        _goal = Solid(teamArgb);
        _motion.Goal(Environment.TickCount64);
        Step();
    }

    public void Ping(byte r, byte g, byte b)
    {
        _ping = Color.FromArgb(r, g, b);
        _motion.Ping(Environment.TickCount64);
        Step();
    }

    /// <summary>A team colour that is too dark to see on the taskbar is lifted a little.</summary>
    private static Color Solid(uint argb)
    {
        var c = Color.FromArgb(0xFF, (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        if (c.R * 0.299 + c.G * 0.587 + c.B * 0.114 >= 60) return c;
        return Color.FromArgb(Math.Min(255, c.R + 80), Math.Min(255, c.G + 80), Math.Min(255, c.B + 80));
    }

    private void Step()
    {
        try
        {
            _timer.Stop();
            var shot = _motion.At(Environment.TickCount64, _state, Bass?.Invoke() ?? -1);
            Show(shot);
            if (shot.WaitMs <= 0) return;
            _timer.Interval = TimeSpan.FromMilliseconds(shot.WaitMs);
            _timer.Start();
        }
        catch (Exception ex) { Logger.Error("Tray animation failed", ex); }
    }

    private void Show(TrayShot shot)
    {
        var rim = Color.FromArgb(unchecked((int)TrayStateLogic.Argb(_coloured ? _state : TrayState.Normal)));
        if (shot.Dimmed) rim = Color.FromArgb(0xFF, rim.R / 3, rim.G / 3, rim.B / 3);
        var tint = shot.Mood == TrayMood.Goal ? _goal : shot.Mood == TrayMood.Ping ? _ping : Color.Empty;
        var key = (_style, shot.Mood, shot.Frame, shot.Levels, rim.ToArgb(), tint.ToArgb(), _size);
        if (_hasShown && key.Equals(_shown)) return;

        if (!_cache.TryGetValue(key, out var made))
        {
            if (_cache.Count >= 160) Forget(_shown);
            using var bmp = TrayArt.Draw(_size, _style, shot.Mood, shot.Frame, shot.Levels, rim, tint);
            IntPtr h = bmp.GetHicon();
            _cache[key] = made = (Icon.FromHandle(h), h);
        }
        _icon.Icon = made.Icon;
        _shown = key;
        _hasShown = true;
    }

    /// <summary>Frees every cached icon except the one on show (the shell keeps its own copy, but NotifyIcon still points at it).</summary>
    private void Forget((TrayStyle, TrayMood, int, int, int, int, int) keep)
    {
        var old = new List<(TrayStyle, TrayMood, int, int, int, int, int)>(_cache.Keys);
        foreach (var k in old)
        {
            if (_hasShown && k.Equals(keep)) continue;
            NativeMethods.DestroyIcon(_cache[k].Handle);
            _cache.Remove(k);
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        foreach (var e in _cache.Values) NativeMethods.DestroyIcon(e.Handle);
        _cache.Clear();
    }
}
