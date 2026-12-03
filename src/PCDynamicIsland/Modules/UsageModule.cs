using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>Evening recap is due (once a day at the chosen hour).</summary>
public sealed record SummaryDue(DaySummary Summary);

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
    private DateTime _lastSave = DateTime.UtcNow;
    private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCDynamicIsland", "usage.json");

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        try { if (File.Exists(FilePath)) _log = JsonSerializer.Deserialize<UsageLog>(File.ReadAllText(FilePath)) ?? new UsageLog(); }
        catch (Exception ex) { Logger.Error("Usage log unreadable, starting fresh", ex); _log = new UsageLog(); }
        ctx.Bus.Subscribe<FocusTick>(f =>
        {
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
                    lock (_gate) _log.Add(p.ProcessName, SampleSeconds, now);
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
        }
        catch (ArgumentException) { }            // the process exited between the two calls
        catch (Exception ex) { Logger.Error("Usage sample failed", ex); }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(_log));
            _lastSave = DateTime.UtcNow;
        }
        catch (Exception ex) { Logger.Error("Usage log save failed", ex); }
    }

    public void Dispose() { _timer?.Dispose(); lock (_gate) Save(); }
}
