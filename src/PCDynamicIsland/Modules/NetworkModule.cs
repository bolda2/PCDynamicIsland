using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Network status (event driven: NetworkChange, debounced) and live up/down speed. Speed is sampled once per second
/// ONLY while the Network widget is on screen (the island publishes WidgetVisibility), so it costs nothing otherwise.
/// Uses System.Net.NetworkInformation byte counters; no packets are inspected.
/// </summary>
public sealed class NetworkModule : IIslandModule
{
    public string Name => "Network";
    private IslandContext _ctx = null!;
    private IDisposable? _sub;
    private Timer? _speedTimer, _debounce;
    private readonly NetworkSpeedCalculator _calc = new();
    private readonly SpeedSmoother _smooth = new(0.5);
    private bool _visible;
    private readonly object _gate = new();
    private bool _enabled, _disposed;
    private bool? _online;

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

    /// <summary>Sample once per second only while the network card is on screen or the live chip is enabled; otherwise no timer at all.</summary>
    private void Resample() { if (_ctx != null) SetSampling(_visible || _ctx.Settings.NetworkLiveChip); }

    private void OnNet(object? s, NetworkAvailabilityEventArgs e) => _debounce?.Change(1500, Timeout.Infinite);
    private void OnAddr(object? s, EventArgs e) => _debounce?.Change(1500, Timeout.Infinite);

    private static bool IsCounted(NetworkInterface ni) =>
        ni.OperationalStatus == OperationalStatus.Up
        && ni.NetworkInterfaceType != NetworkInterfaceType.Loopback && ni.NetworkInterfaceType != NetworkInterfaceType.Tunnel;

    private static (bool Online, string Name, string Kind) Probe()
    {
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (!IsCounted(ni)) continue;
            var gws = ni.GetIPProperties().GatewayAddresses;
            if (!gws.Any(g => !g.Address.Equals(IPAddress.Any) && !g.Address.Equals(IPAddress.IPv6Any))) continue;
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
            if (on && _enabled && _speedTimer == null)
            {
                _calc.Reset(); _smooth.Reset();
                _speedTimer = new Timer(_ => Sample(), null, 0, 1000);
            }
            else if ((!on || !_enabled) && _speedTimer != null) { _speedTimer.Dispose(); _speedTimer = null; }
        }
    }

    private void Sample()
    {
        try
        {
            long rx = 0, tx = 0;
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (!IsCounted(ni)) continue;
                try { var st = ni.GetIPv4Statistics(); rx += st.BytesReceived; tx += st.BytesSent; }
                catch { /* adapter without IPv4 statistics */ }
            }
            var (rd, ru) = _calc.Update(rx, tx, DateTime.UtcNow);
            var (d, u) = _smooth.Next(rd, ru);
            _ctx.Bus.Publish(new NetworkSpeed(d, u, Online, NetworkName, NetworkKind));
        }
        catch (Exception ex) { Logger.Error("Network sample failed", ex); }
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
