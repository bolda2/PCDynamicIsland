using System;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

public sealed record DiskLow(string Drive, long Free, long Total, long OldDownloads);
public sealed record NetProblem(NetIssue Issue, double PingMs);
public sealed record NetBack(TimeSpan Down);

/// <summary>
/// Looks after the PC quietly: warns before a drive fills up (once a day per drive, with how much is sitting in old downloads)
/// and, when the internet drops, works out whether it's your router / Wi-Fi or the provider - then says when it's back.
/// One tiny ping every 20 s (to 1.1.1.1 / 8.8.8.8, then to your router only when those fail).
/// </summary>
public sealed class SystemCareModule : IIslandModule
{
    public string Name => "System care";
    private IslandContext _ctx = null!;
    private Timer? _disk, _net;
    private int _fails;
    private DateTime? _downSince;
    private bool _reported;
    private string _diskDay = "";

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        _disk = new Timer(_ => CheckDisks(), null, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(30));
        _net = new Timer(_ => _ = CheckNet(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(20));
    }

    private void CheckDisks()
    {
        if (!_ctx.Settings.DiskWatch) return;
        string day = UsageLog.DayKey(DateTime.Now);
        if (_diskDay == day) return;
        try
        {
            foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            {
                if (!DiskAdvice.Low(d.AvailableFreeSpace, d.TotalSize)) continue;
                _diskDay = day;
                _ctx.Bus.Publish(new DiskLow(d.Name.TrimEnd('\\'), d.AvailableFreeSpace, d.TotalSize, OldDownloads()));
                return;
            }
        }
        catch (Exception ex) { Logger.Info("Disk check: " + ex.GetType().Name); }
    }

    /// <summary>Bytes in Downloads not touched for 30+ days (top level only, quick).</summary>
    private static long OldDownloads()
    {
        try
        {
            var dir = new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
            var cut = DateTime.Now.AddDays(-30);
            return dir.Exists ? dir.EnumerateFiles().Where(f => f.LastAccessTime < cut && f.LastWriteTime < cut).Sum(f => f.Length) : 0;
        }
        catch { return 0; }
    }

    private async Task CheckNet()
    {
        if (!_ctx.Settings.NetDoctor) return;
        try
        {
            bool internet = await Ping("1.1.1.1") >= 0 || await Ping("8.8.8.8") >= 0;
            if (internet)
            {
                _fails = 0;
                if (_downSince is { } since && _reported) _ctx.Bus.Publish(new NetBack(DateTime.UtcNow - since));
                _downSince = null; _reported = false;
                return;
            }
            _downSince ??= DateTime.UtcNow;
            if (++_fails < 2 || _reported) return;            // two misses in a row (40 s) before saying anything
            var gw = Gateway();
            bool router = gw != null && await Ping(gw) >= 0;
            _reported = true;
            _ctx.Bus.Publish(new NetProblem(NetDoctor.Diagnose(router, false, 0), 0));
        }
        catch (Exception ex) { Logger.Info("Net check: " + ex.GetType().Name); }
    }

    private static async Task<double> Ping(string host)
    {
        try
        {
            using var p = new Ping();
            var r = await p.SendPingAsync(host, 1500);
            return r.Status == IPStatus.Success ? r.RoundtripTime : -1;
        }
        catch { return -1; }
    }

    private static string? Gateway() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().GatewayAddresses)
            .Select(g => g.Address)
            .FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !a.Equals(System.Net.IPAddress.Any))?.ToString();

    public void Dispose() { _disk?.Dispose(); _net?.Dispose(); }
}
