using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>Found who is eating the connection. <paramref name="AutoPaused"/>: it was paused right away (setting).</summary>
public sealed record NetHogFound(HogVerdict Verdict, bool InGame, bool AutoPaused);
/// <summary>Paused apps were resumed (game over, your click, or the time ran out).</summary>
public sealed record NetHogResumed(IReadOnlyList<string> Names);

/// <summary>
/// "Who's eating the internet": during a game, every 5 s it watches the ping (from the gaming center) and the network card's traffic.
/// When the ping spikes or something downloads hard, it looks at which process is moving data (I/O rates over 1.5 s; Windows only gives
/// exact per-app network numbers to administrators, so data moved + the card's total are combined), asks the router how fast it answers,
/// and publishes a verdict. Launchers / sync / torrent apps can be paused (frozen, then resumed exactly where they were) until the game
/// ends; paused processes are written down and resumed on the next start if the island ever closes while they're frozen.
/// </summary>
public sealed class NetHogModule : IIslandModule
{
    public string Name => "Who's using the internet";
    private IslandContext _ctx = null!;
    private readonly GameCenterModule _games;
    private readonly PingSpikeDetector _spike = new();
    private readonly object _gate = new();
    private readonly List<(int Pid, string Name)> _paused = new();
    private DateTime? _resumeAt;
    private Timer? _resumeTimer;
    private long _nicLast; private DateTime _nicAt;
    private int _heavyTicks, _busy;
    private string? _lastKey; private DateTime _lastAt = DateTime.MinValue;
    private IDisposable? _s1, _s2, _s3;
    private readonly UsageRateTracker _usage = new();
    private readonly DateTimeOffset _usageStart = DateTimeOffset.Now.AddMinutes(-1);
    private Timer? _usageTimer;
    private int _polling;

    public HogVerdict? Last { get; private set; }
    public IReadOnlyList<string> PausedNames { get { lock (_gate) return _paused.Select(p => p.Name).Distinct().ToList(); } }
    private static string PausedFile => Path.Combine(Logger.Dir, "paused.json");

    public NetHogModule(GameCenterModule games) { _games = games; }

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        ResumeLeftovers();
        // Windows' per-app data usage, read every 10 s: who pulls the most right now (no administrator rights needed)
        _usageTimer = new Timer(_ => _ = PollUsageAsync(), null, 2000, 10_000);
        _s1 = ctx.Bus.Subscribe<GameStarted>(_ => { _spike.Reset(); _heavyTicks = 0; _lastKey = null; _nicLast = 0; });
        _s2 = ctx.Bus.Subscribe<GameTick>(t => _ = OnTickAsync(t.Stats));
        _s3 = ctx.Bus.Subscribe<GameEnded>(_ => ResumeAll());
    }

    private async Task OnTickAsync(GameStats stats)
    {
        if (!_ctx.Settings.NetHogAlerts || Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            bool spike = _spike.Add(stats.LastPing);
            double nic = NicRate();
            _heavyTicks = nic >= 3_000_000 ? _heavyTicks + 1 : 0;
            if (!spike && _heavyTicks < 2) return;
            var v = await AnalyzeAsync(stats.LastPing, _spike.Usual);
            // a big download alone (no lag yet) is only worth telling when it's on this PC
            if (!spike && v.Kind is HogKind.HomeNetwork or HogKind.Internet) return;
            var now = DateTime.UtcNow;
            if (!NetHog.ShouldAlert(v, _lastKey, _lastAt, now)) return;
            _lastKey = NetHog.Key(v); _lastAt = now;
            bool auto = v.CanPause && _ctx.Settings.AutoPauseDownloads;
            if (auto) Pause(v, null);
            Logger.Info($"Net hog: {v.Kind} {v.Name} {NetHog.Speed(v.BytesPerSec)} ping {v.Ping} usual {v.Usual} router {v.Router}{(auto ? " (paused)" : "")}");
            _ctx.Bus.Publish(new NetHogFound(v, true, auto));
        }
        catch (Exception ex) { Logger.Error("Net hog check failed", ex); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    /// <summary>Looks right now: who used the connection lately (Windows' own per-app data usage, last 3 minutes), the card's traffic
    /// over 1.5 s and the router's answer time. Windows writes its per-app numbers every 15-20 s, so a download that only just started
    /// is found from disk activity instead, among apps known to download.</summary>
    public async Task<HogVerdict> AnalyzeAsync(double? ping = null, double? usual = null)
    {
        var a = SnapshotIo(); long nic0 = NicTotal(); var t0 = DateTime.UtcNow;
        var router = RouterPingAsync();
        var poll = PollUsageAsync();
        await Task.Delay(1500);
        await poll;
        var b = SnapshotIo(); long nic1 = NicTotal(); double secs = Math.Max(0.5, (DateTime.UtcNow - t0).TotalSeconds);
        List<(int, string, double)> rates; lock (_gate) rates = _usage.Rates(DateTime.UtcNow).Select(u => (0, u.App, u.Rate)).ToList();
        if (!rates.Any(r => r.Item3 >= 300_000))
            foreach (var (pid, (name, bytes)) in b)
                if (a.TryGetValue(pid, out var before) && before.Name == name && bytes >= before.Bytes && NetHog.KnownNetworkApp(name))
                    rates.Add((pid, name, (bytes - before.Bytes) / secs));
        string game = _games.CurrentProcess;
        string path = game.Length > 0 ? ImagePath(game) : "";
        var v = NetHog.Decide(rates, WindowsUpdatePids(), game, path, (nic1 - nic0) / secs, await router, ping, usual);
        Last = v;
        Logger.Info($"Net look: {v.Kind} {v.Name} {NetHog.Speed(v.BytesPerSec)} pausable={v.CanPause} router={v.Router}");
        return v;
    }

    private async Task PollUsageAsync()
    {
        if (!_ctx.Settings.NetHogAlerts || Interlocked.Exchange(ref _polling, 1) == 1) return;
        try { var totals = await AttributedAsync(_usageStart); lock (_gate) _usage.Add(totals.Select(t => (t.Process, t.Bytes)), DateTime.UtcNow); }
        finally { Interlocked.Exchange(ref _polling, 0); }
    }

    /// <summary>Bytes each app received + sent since <paramref name="from"/>, from Windows' data usage monitor (no administrator rights needed).</summary>
    private static async Task<List<(string Process, double Bytes)>> AttributedAsync(DateTimeOffset from)
    {
        var res = new List<(string, double)>();
        try
        {
            var prof = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
            if (prof == null) return res;
            var end = DateTimeOffset.Now;
            var list = await prof.GetAttributedNetworkUsageAsync(from, end, new Windows.Networking.Connectivity.NetworkUsageStates()).AsTask();
            foreach (var u in list)
                res.Add((NetHog.ProcessFromAttribution(u.AttributionId ?? "", u.AttributionName ?? ""), u.BytesReceived + u.BytesSent));
        }
        catch (Exception ex) { Logger.Info("Data usage unavailable: " + ex.GetType().Name); }
        return res;
    }

    // ------------------------------------------------------------------ pause / resume
    /// <summary>Freezes the app (all its processes) until <paramref name="until"/>, or until the game ends when null.</summary>
    public int Pause(HogVerdict v, DateTime? until)
    {
        if (!v.CanPause) return 0;
        int n = 0;
        foreach (var p in Process.GetProcessesByName(v.Process))
        {
            try
            {
                lock (_gate) { if (_paused.Any(x => x.Pid == p.Id)) continue; }
                if (Suspend(p.Id, true)) { lock (_gate) _paused.Add((p.Id, v.Process)); n++; }
            }
            finally { p.Dispose(); }
        }
        Save();
        if (until is { } u)
        {
            _resumeAt = u;
            _resumeTimer?.Dispose();
            _resumeTimer = new Timer(_ => ResumeAll(), null, Math.Max(1000, (long)(u - DateTime.UtcNow).TotalMilliseconds), Timeout.Infinite);
        }
        Logger.Info($"Paused {v.Name} ({n} process{(n == 1 ? "" : "es")})");
        return n;
    }

    /// <summary>Resumes everything this island paused.</summary>
    public void ResumeAll()
    {
        List<(int Pid, string Name)> list;
        lock (_gate) { list = _paused.ToList(); _paused.Clear(); }
        _resumeTimer?.Dispose(); _resumeTimer = null; _resumeAt = null;
        if (list.Count == 0) return;
        foreach (var (pid, name) in list)
        {
            try { using var p = Process.GetProcessById(pid); if (string.Equals(p.ProcessName, name, StringComparison.OrdinalIgnoreCase)) Suspend(pid, false); }
            catch { /* it's gone */ }
        }
        Save();
        var names = list.Select(x => NetHog.Friendly(x.Name)).Distinct().ToList();
        Logger.Info("Resumed " + string.Join(", ", names));
        _ctx?.Bus.Publish(new NetHogResumed(names));
    }

    private void Save()
    {
        try
        {
            List<(int, string)> list; lock (_gate) list = _paused.ToList();
            if (list.Count == 0) { if (File.Exists(PausedFile)) File.Delete(PausedFile); return; }
            File.WriteAllText(PausedFile, JsonSerializer.Serialize(list.Select(x => new[] { x.Item1.ToString(), x.Item2 })));
        }
        catch (Exception ex) { Logger.Error("Saving paused apps failed", ex); }
    }

    /// <summary>The island closed while apps were frozen: wake them up.</summary>
    private void ResumeLeftovers()
    {
        try
        {
            if (!File.Exists(PausedFile)) return;
            var items = JsonSerializer.Deserialize<List<string[]>>(File.ReadAllText(PausedFile)) ?? new();
            foreach (var it in items)
                if (it.Length == 2 && int.TryParse(it[0], out int pid))
                    try { using var p = Process.GetProcessById(pid); if (string.Equals(p.ProcessName, it[1], StringComparison.OrdinalIgnoreCase)) Suspend(pid, false); } catch { }
            File.Delete(PausedFile);
            Logger.Info($"Resumed {items.Count} app process(es) left paused by the last run");
        }
        catch (Exception ex) { Logger.Error("Resuming leftovers failed", ex); }
    }

    // ------------------------------------------------------------------ measuring
    private static Dictionary<int, (string Name, ulong Bytes)> SnapshotIo()
    {
        var d = new Dictionary<int, (string, ulong)>();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id <= 4) continue;
                var h = OpenProcess(0x1000, false, p.Id);     // PROCESS_QUERY_LIMITED_INFORMATION
                if (h == IntPtr.Zero) continue;
                try { if (GetProcessIoCounters(h, out var io)) d[p.Id] = (p.ProcessName, io.ReadTransferCount + io.WriteTransferCount + io.OtherTransferCount); }
                finally { CloseHandle(h); }
            }
            catch { }
            finally { p.Dispose(); }
        }
        return d;
    }

    private double NicRate()
    {
        long now = NicTotal(); var t = DateTime.UtcNow;
        double r = _nicLast > 0 && now >= _nicLast ? (now - _nicLast) / Math.Max(0.5, (t - _nicAt).TotalSeconds) : 0;
        _nicLast = now; _nicAt = t;
        return r;
    }

    private static long NicTotal()
    {
        long sum = 0;
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var s = n.GetIPStatistics(); sum += s.BytesReceived + s.BytesSent;
            }
        }
        catch { }
        return sum;
    }

    private static async Task<double?> RouterPingAsync()
    {
        try
        {
            var gw = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().GatewayAddresses).Select(g => g.Address)
                .FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !a.Equals(System.Net.IPAddress.Any));
            if (gw == null) return null;
            using var ping = new Ping();
            var r = await ping.SendPingAsync(gw, 1000);
            return r.Status == IPStatus.Success ? r.RoundtripTime : null;
        }
        catch { return null; }
    }

    /// <summary>Process ids of Windows Update's services (Windows Update, Delivery Optimization, BITS, Update Orchestrator).</summary>
    private static HashSet<int> WindowsUpdatePids()
    {
        var set = new HashSet<int>();
        IntPtr scm = OpenSCManager(null, null, 0x0001);
        if (scm == IntPtr.Zero) return set;
        try
        {
            foreach (var name in new[] { "wuauserv", "DoSvc", "BITS", "UsoSvc" })
            {
                IntPtr svc = OpenService(scm, name, 0x0004);
                if (svc == IntPtr.Zero) continue;
                try
                {
                    var buf = new byte[36];
                    if (QueryServiceStatusEx(svc, 0, buf, buf.Length, out _)) { int pid = BitConverter.ToInt32(buf, 28); if (pid > 0) set.Add(pid); }
                }
                finally { CloseServiceHandle(svc); }
            }
        }
        finally { CloseServiceHandle(scm); }
        return set;
    }

    private static string ImagePath(string processName)
    {
        foreach (var p in Process.GetProcessesByName(processName))
        {
            try
            {
                var h = OpenProcess(0x1000, false, p.Id);
                if (h == IntPtr.Zero) continue;
                try { var sb = new StringBuilder(1024); int len = sb.Capacity; if (QueryFullProcessImageName(h, 0, sb, ref len)) return sb.ToString(); }
                finally { CloseHandle(h); }
            }
            catch { }
            finally { p.Dispose(); }
        }
        return "";
    }

    private static bool Suspend(int pid, bool suspend)
    {
        var h = OpenProcess(0x0800, false, pid);          // PROCESS_SUSPEND_RESUME
        if (h == IntPtr.Zero) return false;
        try { return (suspend ? NtSuspendProcess(h) : NtResumeProcess(h)) == 0; }
        finally { CloseHandle(h); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS { public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount; }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool GetProcessIoCounters(IntPtr h, out IO_COUNTERS io);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
    [DllImport("ntdll.dll")] private static extern int NtSuspendProcess(IntPtr h);
    [DllImport("ntdll.dll")] private static extern int NtResumeProcess(IntPtr h);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenSCManager(string? machine, string? db, int access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenService(IntPtr scm, string name, int access);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool QueryServiceStatusEx(IntPtr svc, int level, byte[] buf, int size, out int needed);
    [DllImport("advapi32.dll")] private static extern bool CloseServiceHandle(IntPtr h);

    public void Dispose()
    {
        _s1?.Dispose(); _s2?.Dispose(); _s3?.Dispose(); _usageTimer?.Dispose();
        ResumeAll();            // never leave an app frozen
    }
}
