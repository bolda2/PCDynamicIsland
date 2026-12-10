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
    private bool _gameLite, _adaptiveReduce, _adaptiveIdleOnly;
    private int _barTicks;

    private bool BarOn => _bar?.IsVisible == true;
    private string _exclusiveGame = "";

    /// <summary>Once per game: the bar was hidden by the game's exclusive fullscreen, and how to fix it.</summary>
    private void TellExclusive()
    {
        string p = _exclusiveGame; _exclusiveGame = "";
        if (p.Length == 0) return;
        var told = (_s.GameBarExclusiveTold ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (told.Contains(p, StringComparer.OrdinalIgnoreCase)) return;
        told.Add(p); _s.GameBarExclusiveTold = string.Join("|", told.TakeLast(20)); _s.Commit();
        var (title, sub) = GameBarLogic.ExclusiveTip(GameCenter.Name(p));
        Logger.Info($"In-game bar hidden by exclusive fullscreen: {p}");
        _mgr.Submit(new IslandRequest(IslandKind.Notification, 3, "gamebar:exclusive:" + p, 14, title, sub, Glyph: "\uE7FC", Tint: System.Windows.Media.Color.FromRgb(0xBF, 0x5A, 0xF2)));
    }

    private void InitGameBar()
    {
        _barTick.Tick += (_, _) => BarTick();
        SettingsWindow.FpsStatus = () => _fpsMeter.Running ? "FPS: measuring the game in front right now."
            : _fpsMeter.Error.Length > 0 ? "FPS: " + _fpsMeter.Error + ". The bar shows everything else."
            : "FPS is counted from DirectX's own frame events while a game is in front (nothing hooks into the game). Vulkan and OpenGL games show the rest without FPS.";
        UpdateGameBar();
    }

    /// <summary>On over a fullscreen game (the setting on), off otherwise. Light mode follows the game itself (see UpdateGameMode).</summary>
    private void UpdateGameBar()
    {
        UpdateGameBarCore();
        UpdateGameMode();
    }

    /// <summary>
    /// Light mode is on whenever a game is being played: the in-game bar is up, or a known game is running and in front (or a fullscreen game is).
    /// A game that only sits in the background doesn't switch the island's looks off. It used to follow only the in-game bar.
    /// </summary>
    private void UpdateGameMode()
    {
        if (_fs == null || _studio) return;               // a demo or a trial run decides for itself
        bool inFront = _fgProcess.Length > 0 && (Awareness.IsGame(_fgProcess) || (_games.Current != null && string.Equals(_fgProcess, _games.CurrentProcess, StringComparison.OrdinalIgnoreCase)));
        if (!inFront && _fs.IsFullscreen && _games.Current != null) inFront = Awareness.IsGame(ForegroundProcess());
        SetGameLite(!_studio && (BarOn || inFront));
    }

    private void UpdateGameBarCore()
    {
        if (_fs == null) return;
        string front = _fs.IsFullscreen ? ForegroundProcess() : _fgProcess;
        bool want = !_studio && _fs.IsFullscreen && GameBarLogic.ShouldShow(_s.GameBar, FullscreenDetector.FrontFillsScreen(), FullscreenDetector.ExclusiveNow(), front);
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
            TellExclusive();
            if (_dash == null) _fpsMeter.Stop();               // the dashboard keeps reading frames
            _gpu.KeepSampling(false, "bar");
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
            // exclusive fullscreen: Windows draws nothing over the game, so the bar is there but can't be seen - say so afterwards
            if (_barTicks % 3 == 0 && FullscreenDetector.ExclusiveNow()) _exclusiveGame = ForegroundProcess();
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
            Eco(p.Handle, on);
            if (_football != null) _football.Quiet = on;
            Logger.Info(on ? "Game mode on: effects off, efficiency mode, scores read less often" : "Game mode off");
            UpdateTicker();
            if (on)
            {
                GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: true);
                SetProcessWorkingSetSize(p.Handle, -1, -1);
            }
        }
        catch (Exception ex) { Logger.Error("Game light mode failed", ex); }
    }

    /// <summary>Effects are reduced for low battery / idle (adaptive), without GPU acceleration, and while a game runs.</summary>
    private void ApplyEffects()
    {
        _island.ReducedOnlyForIdle = _adaptiveReduce && _adaptiveIdleOnly && !_softwareRendering && !_gameLite;
        _island.EffectsReduced = _adaptiveReduce || _softwareRendering || _gameLite;
        _tray?.Motion.SetPace(_gameLite, _island.EffectsReduced);
    }

    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr process, nint min, nint max);

    [StructLayout(LayoutKind.Sequential)] private struct PowerThrottling { public uint Version, ControlMask, StateMask; }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessInformation(IntPtr process, int cls, ref PowerThrottling info, int size);

    /// <summary>Efficiency mode (EcoQoS), the same thing as Task Manager's: Windows keeps the island on the efficient cores and behind everything else.</summary>
    private static void Eco(IntPtr process, bool on)
    {
        var s = new PowerThrottling { Version = 1, ControlMask = 1, StateMask = on ? 1u : 0u };          // ProcessPowerThrottling, execution speed
        SetProcessInformation(process, 4, ref s, Marshal.SizeOf<PowerThrottling>());
    }
}
