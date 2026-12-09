using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Network status (event driven: NetworkChange, debounced) and live up/down speed. The speed is read four times a second while the
/// Network card is on screen and twice a second for the live chip (the island publishes WidgetVisibility), and not at all otherwise.
/// It comes from the 64-bit interface counters of the real, internet-facing adapters (the ones the task manager shows), averaged over a
/// short window by <see cref="LiveSpeedMeter"/>; no packets are inspected.
/// </summary>
public sealed class NetworkModule : IIslandModule
{
    public string Name => "Network";
    private IslandContext _ctx = null!;
    private IDisposable? _sub;
    private Timer? _speedTimer, _debounce;
    private readonly LiveSpeedMeter _meter = new();
    private bool _visible;
    private readonly object _gate = new();
    private bool _enabled, _disposed;
    private bool? _online;
    private int _sampling;                       // 1 while a sample is being taken: a slow one never overlaps the next
    private int _periodMs;
    private volatile NetworkInterface[] _adapters = Array.Empty<NetworkInterface>();
    private long _adaptersAt;

    public bool Online => _online ?? false;
    public string NetworkName { get; private set; } = "";
    public string NetworkKind { get; private set; } = "";

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        _debounce = new Timer(_ => Evaluate(false), null, Timeout.Infinite, Timeout.Infinite);
        _sub = ctx.Bus.Subscribe<WidgetVisibility>(v => { _visible = v.Kind == IslandKind.Network; Resample(); });
        ctx.Settings.Changed += Apply;
        Apply();
    }

    private void Apply()
    {
        if (_disposed) return;
        bool want = _ctx.Settings.NetworkWidget || _ctx.Settings.NetworkLiveChip;
        if (want && !_enabled)
        {
            _enabled = true;
            NetworkChange.NetworkAvailabilityChanged += OnNet;
            NetworkChange.NetworkAddressChanged += OnAddr;
            Evaluate(true);
        }
        else if (!want && _enabled)
        {
            _enabled = false;
            NetworkChange.NetworkAvailabilityChanged -= OnNet;
            NetworkChange.NetworkAddressChanged -= OnAddr;
            SetSampling(false);
        }
        Resample();
    }

    /// <summary>Sample only while the network card is on screen or the live chip is enabled; otherwise no timer at all.</summary>
    private void Resample() { if (_ctx != null) SetSampling(_visible || _ctx.Settings.NetworkLiveChip); }

    private void OnNet(object? s, NetworkAvailabilityEventArgs e) => _debounce?.Change(1500, Timeout.Infinite);
    private void OnAddr(object? s, EventArgs e) => _debounce?.Change(1500, Timeout.Infinite);

    private static bool IsCounted(NetworkInterface ni) =>
        ni.OperationalStatus == OperationalStatus.Up
        && ni.NetworkInterfaceType != NetworkInterfaceType.Loopback && ni.NetworkInterfaceType != NetworkInterfaceType.Tunnel;

    /// <summary>Adapters that only carry other adapters' traffic or a software network: counting them as well would count the same bytes twice.</summary>
    private static readonly string[] VirtualWords =
    {
        "virtual", "vmware", "virtualbox", "hyper-v", "vethernet", "vmnet", "wsl", "tap-windows", "tap-", "wintun", "wireguard", "openvpn", "tailscale",
        "zerotier", "nordlynx", "npcap", "loopback", "bluetooth", "pseudo", "teredo", "6to4", "isatap", "multiplexor", "mac bridge", "docker", "sandbox",
        "anyconnect", "forticlient", "fortinet", "hamachi", "radmin", "globalprotect", "pangp", "vpn",
    };

    /// <summary>True for a software adapter (a virtual switch, a VPN, a tunnel, Bluetooth), judged by its name and description.</summary>
    public static bool LooksVirtual(string name, string description)
    {
        string d = (name + " " + description).ToLowerInvariant();
        return VirtualWords.Any(w => d.Contains(w, StringComparison.Ordinal));
    }

    private static bool HasGateway(NetworkInterface ni)
    {
        try { return ni.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any) && !g.Address.Equals(IPAddress.IPv6Any)); }
        catch { return false; }
    }

    /// <summary>The adapters whose traffic is the internet's: up, real (not a virtual switch or a VPN, whose bytes also cross the real one) and
    /// with a gateway; when nothing passes the stricter tests, the looser ones.</summary>
    private static NetworkInterface[] PickAdapters()
    {
        var up = NetworkInterface.GetAllNetworkInterfaces().Where(IsCounted).ToList();
        var real = up.Where(ni => !LooksVirtual(ni.Name, ni.Description)).ToList();
        var pool = real.Count > 0 ? real : up;
        var routed = pool.Where(HasGateway).ToList();
        return (routed.Count > 0 ? routed : pool).ToArray();
    }

    private (bool Online, string Name, string Kind) Probe()
    {
        var picked = PickAdapters();
        _adapters = picked; _adaptersAt = Stopwatch.GetTimestamp();
        foreach (var ni in picked)
        {
            if (!HasGateway(ni)) continue;
            string kind = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi"
                : ni.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx ? "Ethernet"
                : "Network";
            return (true, ni.Name, kind);
        }
        return (false, "", "");
    }

    private void Evaluate(bool initial)
    {
        if (_disposed || !_enabled) return;
        try
        {
            var (online, name, kind) = Probe();
            bool first = _online == null;
            bool changed = _online != online || (online && name != NetworkName);
            _online = online; NetworkName = name; NetworkKind = kind;
            if (changed && !first && !initial) _ctx.Bus.Publish(new NetworkStatusChanged(online, name, kind));
        }
        catch (Exception ex) { Logger.Error("Network probe failed", ex); }
    }

    private void SetSampling(bool on)
    {
        lock (_gate)
        {
            int period = _visible ? 250 : 500;
            if (on && _enabled && _speedTimer == null)
            {
                _meter.Reset(); _periodMs = period;
                _speedTimer = new Timer(_ => Sample(), null, 0, period);
            }
            else if (on && _enabled && _speedTimer != null && period != _periodMs) { _periodMs = period; _speedTimer.Change(0, period); }
            else if ((!on || !_enabled) && _speedTimer != null) { _speedTimer.Dispose(); _speedTimer = null; }
        }
    }

    private void Sample()
    {
        if (Interlocked.Exchange(ref _sampling, 1) == 1) return;
        try
        {
            if (_disposed) return;
            double now = (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
            // the adapters are looked up again every few seconds (they come and go), not on every sample
            if (_adapters.Length == 0 || (Stopwatch.GetTimestamp() - _adaptersAt) / (double)Stopwatch.Frequency > 8) _adapters = PickAdapters();
            _adaptersAt = _adaptersAt == 0 ? Stopwatch.GetTimestamp() : _adaptersAt;
            var counters = new System.Collections.Generic.List<(string, long, long)>(_adapters.Length);
            foreach (var ni in _adapters)
            {
                try { var st = ni.GetIPStatistics(); counters.Add((ni.Id, st.BytesReceived, st.BytesSent)); }     // 64-bit, every protocol
                catch { /* an adapter that went away since the list was made */ }
            }
            var (down, up) = _meter.Update(counters, now);
            _ctx.Bus.Publish(new NetworkSpeed(down, up, Online, NetworkName, NetworkKind));
        }
        catch (Exception ex) { Logger.Error("Network sample failed", ex); }
        finally { Volatile.Write(ref _sampling, 0); }
    }

    public void Dispose()
    {
        _disposed = true;
        if (_ctx != null) _ctx.Settings.Changed -= Apply;
        NetworkChange.NetworkAvailabilityChanged -= OnNet;
        NetworkChange.NetworkAddressChanged -= OnAddr;
        _sub?.Dispose(); _debounce?.Dispose(); _speedTimer?.Dispose();
    }
}
