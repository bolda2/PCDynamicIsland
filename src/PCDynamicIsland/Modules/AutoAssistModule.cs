using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

public sealed record BreakDue(TimeSpan Streak);
public sealed record MorningDue;
public sealed record DownloadFinished(string Path, long Size);
/// <summary>Downloads in progress right now (empty when the last one finished or was cancelled).</summary>
public sealed record DownloadsProgress(IReadOnlyList<DownloadItem> Items);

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
    // downloads in progress: temp file -> (name, bytes, speed, started, last sample)
    private readonly Dictionary<string, (string Name, long Bytes, double Speed, DateTime Started, DateTime Sampled)> _live = new(StringComparer.OrdinalIgnoreCase);
    private Timer? _liveTimer;
    private bool _liveAny;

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
            _watch.Created += (_, e) => { Track(e.FullPath, null); Consider(e.FullPath); };
            _watch.Renamed += (_, e) => { Track(e.FullPath, e.OldFullPath); Consider(e.FullPath); };      // browsers rename "x.crdownload" -> "x.zip" when done
            _watch.Deleted += (_, e) => Track(null, e.FullPath);   // cancelled
            _watch.EnableRaisingEvents = true;
            foreach (var f in Directory.EnumerateFiles(dir)) if (LiveDownloads.IsTemp(f) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalMinutes < 2) Track(f, null);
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

    /// <summary>A temporary download file appeared, was renamed (Unconfirmed -> its name, or done) or went away.</summary>
    private void Track(string? now, string? before)
    {
        lock (_live)
        {
            (string Name, long Bytes, double Speed, DateTime Started, DateTime Sampled) prev = default;
            bool had = before != null && _live.Remove(before, out prev);
            if (now != null && LiveDownloads.IsTemp(now))
                _live[now] = had ? prev with { Name = LiveDownloads.FinalName(now) } : (LiveDownloads.FinalName(now), 0, 0, DateTime.UtcNow, DateTime.UtcNow);
            if (_live.Count > 0 && _liveTimer == null) _liveTimer = new Timer(_ => SampleLive(), null, 0, 1000);
        }
    }

    /// <summary>Once a second while something downloads: sizes and speeds; a temp file that stopped changing for two minutes is dropped.</summary>
    private void SampleLive()
    {
        List<DownloadItem> items;
        lock (_live)
        {
            var now = DateTime.UtcNow;
            foreach (var path in _live.Keys.ToList())
            {
                var d = _live[path];
                long size;
                try { var fi = new FileInfo(path); if (!fi.Exists) { _live.Remove(path); continue; } size = fi.Length; if ((now - fi.LastWriteTimeUtc).TotalMinutes > 2 && size == d.Bytes) { _live.Remove(path); continue; } }
                catch { continue; }
                double dt = Math.Max(0.2, (now - d.Sampled).TotalSeconds);
                double inst = Math.Max(0, (size - d.Bytes) / dt);
                _live[path] = d with { Bytes = size, Speed = d.Sampled == d.Started && d.Bytes == 0 ? inst : d.Speed * 0.6 + inst * 0.4, Sampled = now };
            }
            items = _live.Select(p => new DownloadItem(p.Key, p.Value.Name, p.Value.Bytes, p.Value.Speed, p.Value.Started)).OrderBy(i => i.StartedUtc).ToList();
            if (items.Count == 0) { _liveTimer?.Dispose(); _liveTimer = null; }
        }
        if (items.Count > 0 || _liveAny) _ctx.Bus.Publish(new DownloadsProgress(items));
        _liveAny = items.Count > 0;
    }

    private static bool CanOpen(string path)
    {
        try { using var f = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read); return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public void Dispose() { _timer?.Dispose(); _watch?.Dispose(); _liveTimer?.Dispose(); }
}
