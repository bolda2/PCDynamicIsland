using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

public sealed record BreakDue(TimeSpan Streak);
public sealed record MorningDue;
public sealed record DownloadFinished(string Path, long Size);

/// <summary>
/// Things the island does by itself, without being asked:
/// a break suggestion after a long unbroken stretch at the PC, a morning brief the first time the PC is used each morning,
/// and a card the moment a download finishes (open it, show it, or drag it straight out of the island).
/// Everything is decided on this PC; nothing is sent anywhere.
/// </summary>
public sealed class AutoAssistModule : IIslandModule
{
    public string Name => "Auto assist";
    private IslandContext _ctx = null!;
    private Timer? _timer;
    private FileSystemWatcher? _watch;
    private readonly BreakCoach _coach = new();
    private readonly object _gate = new();
    private bool _focusRunning, _onCall;
    private readonly ConcurrentDictionary<string, DateTime> _seen = new(StringComparer.OrdinalIgnoreCase);

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        ctx.Bus.Subscribe<FocusTick>(f => _focusRunning = f.Snapshot.Run == FocusRun.Running);
        ctx.Bus.Subscribe<PrivacyChanged>(p => _onCall = p.MicInUse);
        _timer = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(20));
        ctx.Settings.Changed += ApplyWatcher;
        ApplyWatcher();
    }

    public void SnoozeBreak(TimeSpan d) { lock (_gate) _coach.Snooze(DateTime.UtcNow, d); }

    private void Tick()
    {
        try
        {
            var s = _ctx.Settings;
            double idle = NativeMethods.IdleSeconds();
            bool due;
            lock (_gate) due = _coach.Update(idle, DateTime.UtcNow, s.BreakMinutes, _onCall, _focusRunning);
            if (due) _ctx.Bus.Publish(new BreakDue(TimeSpan.FromMinutes(s.BreakMinutes)));
            var local = DateTime.Now;
            if (s.MorningBriefEnabled && MorningBrief.Due(local, s.MorningShownDay, idle < 60))
            {
                _ctx.Dispatcher.Invoke(() => { s.MorningShownDay = UsageLog.DayKey(local); s.Save(); });
                _ctx.Bus.Publish(new MorningDue());
            }
        }
        catch (Exception ex) { Logger.Error("Auto assist tick failed", ex); }
    }

    private void ApplyWatcher()
    {
        bool want = _ctx.Settings.DownloadCards;
        if (want == (_watch != null)) return;
        if (!want) { _watch?.Dispose(); _watch = null; return; }
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (!Directory.Exists(dir)) return;
            _watch = new FileSystemWatcher(dir) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size };
            _watch.Created += (_, e) => Consider(e.FullPath);
            _watch.Renamed += (_, e) => Consider(e.FullPath);      // browsers rename "x.crdownload" -> "x.zip" when done
            _watch.EnableRaisingEvents = true;
        }
        catch (Exception ex) { Logger.Error("Downloads watcher failed", ex); _watch = null; }
    }

    /// <summary>Waits until the file stops growing and can be opened, then announces it once.</summary>
    private void Consider(string path)
    {
        if (!Downloads.IsFinishedName(path)) return;
        var now = DateTime.UtcNow;
        if (_seen.TryGetValue(path, out var t) && (now - t).TotalSeconds < 30) return;
        _seen[path] = now;
        _ = Task.Run(async () =>
        {
            try
            {
                long last = -1;
                for (int i = 0; i < 40; i++)               // up to ~60 s for slow writers
                {
                    await Task.Delay(1500);
                    if (!File.Exists(path)) return;
                    long size = new FileInfo(path).Length;
                    if (size == last && size > 0 && CanOpen(path)) { _ctx.Bus.Publish(new DownloadFinished(path, size)); return; }
                    last = size;
                }
            }
            catch (Exception ex) { Logger.Info("Download check: " + ex.GetType().Name); }
        });
    }

    private static bool CanOpen(string path)
    {
        try { using var f = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read); return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public void Dispose() { _timer?.Dispose(); _watch?.Dispose(); }
}
