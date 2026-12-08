using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using PCDynamicIsland.Core;
using PCDynamicIsland.Views;

namespace PCDynamicIsland;

/// <summary>The second-screen dashboard while a game runs.</summary>
public sealed partial class App
{
    private DashboardWindow? _dash;
    private DispatcherTimer? _dashTick;
    private bool _dashDismissed;
    private readonly CpuMeter _dashCpu = new();
    private readonly List<int> _dashFps = new();
    private readonly List<double> _dashPing = new();

    private void DashboardGameStarted()
    {
        _dashDismissed = false;
        After(10, () => { if (_games.Current != null && _s.GameDashboard) OpenDashboard(false); });     // once the game has taken its screen
    }

    private void ToggleDashboard() { if (_dash != null) CloseDashboard(); else OpenDashboard(true); }

    /// <summary>Terminal preview (<c>--widget dashboard-demo</c>): the dashboard with a made-up game's numbers.</summary>
    private void DemoDashboard()
    {
        CloseDashboard();
        OpenDashboard(true);
        if (_dash == null) return;
        _dashTick?.Stop();
        var rnd = new Random(3);
        var fps = Enumerable.Range(0, 90).Select(i => 168 + (int)(14 * Math.Sin(i / 7.0)) + rnd.Next(-9, 8)).ToList();
        _dash.Update(new DashData("VALORANT", TimeSpan.FromMinutes(74), fps[^1], fps, 46, 63, 91, 71, 58, 34, Enumerable.Range(0, 40).Select(i => 30.0 + rnd.Next(10)).ToList(),
            "Squad", new[] { ("Mido", true, false), ("Karim", false, false), ("Youssef", false, true), ("Omar", false, false) },
            new[] { "RMA 2 – 1 BAR   67'", "LIV 0 – 0 ARS   12'" }, "Tamally Maak\nAmr Diab", DateTime.Now));
    }

    private void OpenDashboard(bool asked)
    {
        if (_dash != null || (!asked && _dashDismissed)) return;
        var screens = System.Windows.Forms.Screen.AllScreens;
        if (!asked && screens.Length < 2) return;
        try
        {
            var game = System.Windows.Forms.Screen.FromHandle(NativeMethods.GetForegroundWindow());
            var target = screens.FirstOrDefault(s => s.DeviceName != game.DeviceName && !s.Primary) ?? screens.FirstOrDefault(s => s.DeviceName != game.DeviceName) ?? game;
            _dash = new DashboardWindow();
            _dash.ClosedByUser += () => _dashDismissed = true;
            _dash.Closed += (s, _) => { if (ReferenceEquals(s, _dash)) DashboardGone(); };
            _dash.Fill(target);
        }
        catch (Exception ex) { Logger.Info("Dashboard: " + ex.GetType().Name); _dash = null; return; }
        if (!_fpsMeter.Running) _fpsMeter.Start();
        _gpu.KeepSampling(true, "dash");
        _dashFps.Clear(); _dashPing.Clear();
        _dashTick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _dashTick.Tick += (_, _) => DashTick();
        _dashTick.Start();
        DashTick();
    }

    private void CloseDashboard()
    {
        var w = _dash;
        if (w == null) return;
        DashboardGone();
        w.Close();
    }

    private void DashboardGone()
    {
        _dash = null;
        _dashTick?.Stop(); _dashTick = null;
        _gpu.KeepSampling(false, "dash");
        if (!BarOn) _fpsMeter.Stop();
    }

    private void DashTick()
    {
        if (_dash == null) return;
        try
        {
            var game = _games.Current;
            int? fps = null;
            if (_fpsMeter.Running && _games.CurrentProcess.Length > 0)
                foreach (var p in Process.GetProcessesByName(_games.CurrentProcess))
                    using (p) fps ??= _fpsMeter.Fps(p.Id);
            if (fps is > 0) { _dashFps.Add(fps.Value); if (_dashFps.Count > 90) _dashFps.RemoveAt(0); }
            double? cpu = NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user) ? _dashCpu.Sample(new CpuTimes(idle, kernel, user)) : null;
            var memory = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
            double? ram = NativeMethods.GlobalMemoryStatusEx(ref memory) ? memory.dwMemoryLoad : null;
            var t = _thermal.Latest;
            double? ping = game?.LastPing;
            if (ping is { } ms) { _dashPing.Add(ms); if (_dashPing.Count > 90) _dashPing.RemoveAt(0); }
            var voice = _voice?.Members.Select(m => (m.Name, m.Speaking, m.Muted || m.Deafened)).ToList() ?? new List<(string, bool, bool)>();
            var scores = AllMatches().Where(m => m.Live).OrderByDescending(m => Football.IsFollowed(m, _s.FootballTeams))
                .Take(4).Select(m => $"{m.ScoreLine}   {m.Status}").ToList();
            string track = _lastMedia.IsPlaying ? _lastMedia.Title + (_lastMedia.Artist.Length > 0 ? "\n" + _lastMedia.Artist : "") : "";
            _dash.Update(new DashData(game?.Game ?? "", game != null ? DateTime.UtcNow - game.StartUtc : TimeSpan.Zero, fps, _dashFps.ToList(),
                cpu, t?.CpuTemp, t?.GpuLoad ?? _gpu.Fresh?.LoadPercent, t?.GpuTemp, ram, ping, _dashPing.ToList(), _voice?.Name ?? "", voice, scores, track, DateTime.Now));
        }
        catch (Exception ex) { Logger.Info("Dashboard tick: " + ex.GetType().Name); }
    }
}
