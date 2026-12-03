using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Text.Json;
using System.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>Evening recap is due (once a day at the chosen hour).</summary>
public sealed record SummaryDue(DaySummary Summary);
/// <summary>Apps you usually open around now (learned): names + exe paths.</summary>
public sealed record HabitSuggestion(string Title, IReadOnlyList<(string Name, string Path)> Apps);
public sealed record FocusHourDue(int Hour);
public sealed record LateNightNote(int Nights);
public sealed record HeatAnomaly(string App, double Temp, double Usual);

/// <summary>
/// Counts time per foreground app while the user is active (no input for 2 minutes = away, not counted; fullscreen video still
/// counts because media keeps the session "active" only when input happens - a fair, simple rule). Samples every 15 s,
/// saves every few minutes to %APPDATA%\PCDynamicIsland\usage.json. Nothing leaves this PC.
/// </summary>
public sealed class UsageModule : IIslandModule
{
    public string Name => "Daily summary";
    private const double SampleSeconds = 15, IdleLimit = 120;
    private IslandContext _ctx = null!;
    private Timer? _timer;
    private readonly object _gate = new();
    private UsageLog _log = new();
    private HabitLog _habits = new();
    private readonly HeatWatch _heat = new();
    private double? _temp;
    private bool _focusRunning;
    private DateTime _lastHabitCheck;
    private static string HabitPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCDynamicIsland", "habits.json");
    private DateTime _lastSave = DateTime.UtcNow;
    private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCDynamicIsland", "usage.json");

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        try { if (File.Exists(FilePath)) _log = JsonSerializer.Deserialize<UsageLog>(File.ReadAllText(FilePath)) ?? new UsageLog(); }
        catch (Exception ex) { Logger.Error("Usage log unreadable, starting fresh", ex); _log = new UsageLog(); }
        try { if (File.Exists(HabitPath)) _habits = JsonSerializer.Deserialize<HabitLog>(File.ReadAllText(HabitPath)) ?? new HabitLog(); }
        catch (Exception ex) { Logger.Error("Habit log unreadable, starting fresh", ex); _habits = new HabitLog(); }
        ctx.Bus.Subscribe<ThermalChanged>(t => _temp = t.Reading?.GpuTemp ?? t.Reading?.CpuTemp);
        ctx.Bus.Subscribe<FocusTick>(f =>
        {
            _focusRunning = f.Snapshot.Run == FocusRun.Running;
            if (f.Reason == "completed" && f.Snapshot.Phase != FocusPhase.Work)
                lock (_gate) _log.AddFocus(_ctx.Settings.FocusWorkMinutes, DateTime.Now);
        });
        _timer = new Timer(_ => Sample(), null, TimeSpan.FromSeconds(SampleSeconds), TimeSpan.FromSeconds(SampleSeconds));
    }

    /// <summary>Today so far (for the tray item "Today's summary").</summary>
    public DaySummary Today() { lock (_gate) return _log.Summary(DateTime.Now); }

    private void Sample()
    {
        try
        {
            if (!_ctx.Settings.UsageSummary) return;
            var now = DateTime.Now;
            if (NativeMethods.IdleSeconds() < IdleLimit)
            {
                var hwnd = NativeMethods.GetForegroundWindow();
                NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid != 0 && pid != Environment.ProcessId)
                {
                    using var p = Process.GetProcessById((int)pid);
                    string path = "";
                    try { path = p.MainModule?.FileName ?? ""; } catch { /* elevated process */ }
                    HeatAnomaly? hot = null;
                    lock (_gate)
                    {
                        _log.Add(p.ProcessName, SampleSeconds, now);
                        if (_ctx.Settings.HabitTips)
                        {
                            _habits.Sample(p.ProcessName, path, now, SampleSeconds);
                            if (_temp is { } t)
                            {
                                var usual = _habits.UsualHeat(p.ProcessName);
                                if (_heat.Update(t, usual, DateTime.UtcNow) && _habits.Once("heat:" + p.ProcessName, now.ToString("yyyy-MM-dd-HH")))
                                    hot = new HeatAnomaly(AppThemes.For(p.ProcessName).Name, t, usual!.Value);
                                _habits.LearnHeat(p.ProcessName, t);
                            }
                        }
                    }
                    if (hot != null) _ctx.Bus.Publish(hot);
                }
            }
            DaySummary? due = null;
            lock (_gate)
            {
                _log.Roll(now);
                if (_log.SummaryDue(now, _ctx.Settings.SummaryHour)) { _log.SummaryShownDay = UsageLog.DayKey(now); due = _log.Summary(now); Save(); }
                else if ((DateTime.UtcNow - _lastSave).TotalMinutes >= 5) Save();
            }
            if (due != null) _ctx.Bus.Publish(new SummaryDue(due));
            if (_ctx.Settings.HabitTips && (DateTime.UtcNow - _lastHabitCheck).TotalMinutes >= 5 && NativeMethods.IdleSeconds() < IdleLimit) CheckHabits(now);
        }
        catch (ArgumentException) { }            // the process exited between the two calls
        catch (Exception ex) { Logger.Error("Usage sample failed", ex); }
    }

    /// <summary>Every 5 minutes: usual apps for this time, the focus hour, late nights (each at most once per slot / day / week).</summary>
    private void CheckHabits(DateTime now)
    {
        _lastHabitCheck = DateTime.UtcNow;
        string day = UsageLog.DayKey(now);
        HabitSuggestion? usual = null; bool focus = false; int late = 0;
        var running = new HashSet<string>(Process.GetProcesses().Select(p => { try { return AppThemes.Normalize(p.ProcessName); } catch { return ""; } finally { p.Dispose(); } }), StringComparer.OrdinalIgnoreCase);
        lock (_gate)
        {
            var apps = _habits.UsualNow(now, running);
            if (apps.Count > 0 && _habits.Once("usual:" + now.Hour, day))
            {
                bool games = apps.Any(a => FocusGuard.IsDistracting(a) && AppThemes.For(a).Style == CompactStyle.Neon);
                string title = games && now.Hour >= 18 ? "Gaming night?" : now.Hour < 12 ? "Your morning apps" : "Your usual apps";
                usual = new HabitSuggestion(title, apps.Select(a => (AppThemes.For(a).Name is { } n && n != a ? n : char.ToUpperInvariant(a[0]) + a[1..], _habits.Paths[a])).ToList());
            }
            int fh = _habits.FocusHour(now);
            focus = fh == now.Hour && !_focusRunning && _habits.Once("focushour", day);
            if (now.Hour is >= 23 or < 3)
            {
                int n = _habits.LateNights(now);
                if (n >= 4 && _habits.Once("late", System.Globalization.ISOWeek.GetWeekOfYear(now).ToString())) late = n;
            }
        }
        if (usual != null) _ctx.Bus.Publish(usual);
        if (focus) _ctx.Bus.Publish(new FocusHourDue(now.Hour));
        if (late > 0) _ctx.Bus.Publish(new LateNightNote(late));
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(_log));
            File.WriteAllText(HabitPath, JsonSerializer.Serialize(_habits));
            _lastSave = DateTime.UtcNow;
        }
        catch (Exception ex) { Logger.Error("Usage log save failed", ex); }
    }

    public void Dispose() { _timer?.Dispose(); lock (_gate) Save(); }
}
