using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;
using PCDynamicIsland.Views;

namespace PCDynamicIsland;

/// <summary>The in-game bar and the light mode the island switches to while a fullscreen game runs.</summary>
public sealed partial class App
{
    private GameBarWindow? _bar;
    private readonly FpsMeter _fpsMeter = new();
    private readonly CpuMeter _barCpu = new();
    private readonly DispatcherTimer _barTick = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _gameLite, _adaptiveReduce;
    private int _barTicks;

    private bool BarOn => _bar?.IsVisible == true;

    private void InitGameBar()
    {
        _barTick.Tick += (_, _) => BarTick();
        SettingsWindow.FpsStatus = () => _fpsMeter.Running ? "FPS: measuring the game in front right now."
            : _fpsMeter.Error.Length > 0 ? "FPS: " + _fpsMeter.Error + ". The bar shows everything else."
            : "FPS is counted from DirectX's own frame events while a game is in front (nothing hooks into the game). Vulkan and OpenGL games show the rest without FPS.";
        UpdateGameBar();
    }

    /// <summary>On over a fullscreen game (the setting on), off otherwise.</summary>
    private void UpdateGameBar()
    {
        if (_fs == null) return;
        bool want = !_studio && GameBarLogic.ShouldShow(_s.GameBar, _fs.IsFullscreen, _fs.IsFullscreen ? ForegroundProcess() : _fgProcess);
        var corner = (GameBarCorner)Math.Clamp(_s.GameBarCorner, 0, 4);
        if (want == BarOn) { if (want) _bar!.Corner = corner; return; }
        if (want)
        {
            _bar ??= new GameBarWindow(corner);
            _bar.Corner = corner;
            if (!_fpsMeter.Start()) Logger.Info("In-game bar without FPS: " + _fpsMeter.Error);
            _gpu.KeepSampling(true, "bar");
            _barTicks = 0;
            _bar.ShowBar();
            BarTick();
            _barTick.Start();
            SetGameLite(true);
            Logger.Info($"In-game bar on ({ForegroundProcess()})");
        }
        else
        {
            _barTick.Stop();
            _bar?.Hide();
            _fpsMeter.Stop();
            _gpu.KeepSampling(false, "bar");
            SetGameLite(false);
            Logger.Info("In-game bar off");
        }
    }

    private void BarTick()
    {
        if (_bar == null) return;
        try
        {
            var fg = NativeMethods.GetForegroundWindow();
            NativeMethods.GetWindowThreadProcessId(fg, out uint pid);
            int? fps = _fpsMeter.Running ? _fpsMeter.Fps((int)pid) : null;
            double? cpu = NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user) ? _barCpu.Sample(new CpuTimes(idle, kernel, user)) : null;
            var t = _thermal.Latest;
            double? gpuLoad = t?.GpuLoad ?? _gpu.Fresh?.LoadPercent;
            var speakers = _voice?.Speakers.Select(m => m.Name).ToList() ?? new System.Collections.Generic.List<string>();
            _bar.Update(new GameBarStats(fps, cpu, gpuLoad, t?.CpuTemp, t?.GpuTemp, _games.Current?.LastPing, speakers, DateTime.Now));
            if (++_barTicks % 5 == 0) { _bar.Raise(); if (_barTicks % 30 == 0) _bar.Place(); }
            if (_barTicks is 3 or 10) Logger.Info($"In-game bar: fps {fps?.ToString() ?? "-"} (front pid {pid}, {_fpsMeter.Events} trace events, {_fpsMeter.Tracked} drawing)");
        }
        catch (Exception ex) { Logger.Error("In-game bar tick failed", ex); }
    }

    /// <summary>The app in front right now (the app-theme event arrives a moment after a fullscreen switch).</summary>
    private static string ForegroundProcess()
    {
        try
        {
            NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out uint pid);
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch { return ""; }
    }

    /// <summary>The mouse or headphones running low slide into the bar while you play.</summary>
    private void FlashDeviceLow(DeviceBatteryAlert a)
    {
        if (!BarOn || a.Type != DeviceAlertType.Low) return;
        var d = a.Device;
        string noun = d.Kind == DeviceKind.Mouse ? "Mouse" : "Headphones";
        int lv = d.WarningLevel ?? 0;
        _bar!.Flash(new GameBarFlash(d.Kind == DeviceKind.Mouse ? "🖱" : "🎧", $"{noun} battery {lv}% · {d.Name} · charge it soon", lv <= 10 ? GameBarLogic.Bad : GameBarLogic.Warn, 7));
    }

    /// <summary>
    /// While you play: the island drops its moving effects, runs at below-normal priority (the game always comes first for the CPU) and
    /// gives back the memory it isn't using. Everything comes back when the game closes.
    /// </summary>
    private void SetGameLite(bool on)
    {
        if (_gameLite == on) return;
        _gameLite = on;
        ApplyEffects();
        try
        {
            using var p = Process.GetCurrentProcess();
            p.PriorityClass = on ? ProcessPriorityClass.BelowNormal : ProcessPriorityClass.Normal;
            if (on)
            {
                GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: true);
                SetProcessWorkingSetSize(p.Handle, -1, -1);
            }
        }
        catch (Exception ex) { Logger.Error("Game light mode failed", ex); }
    }

    /// <summary>Effects are reduced for low battery / idle (adaptive), without GPU acceleration, and while a game runs.</summary>
    private void ApplyEffects() => _island.EffectsReduced = _adaptiveReduce || _softwareRendering || _gameLite;

    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr process, nint min, nint max);
}
