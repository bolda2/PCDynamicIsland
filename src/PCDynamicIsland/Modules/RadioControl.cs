using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Wi-Fi and Bluetooth on / off through Windows' own radio switches (the same ones as the quick settings), and the name of the
/// network you're on. A PC without the radio reports null. Never throws.
/// </summary>
public static class RadioControl
{
    private static bool _asked;

    private static async Task<Radio?> FindAsync(RadioKind kind)
    {
        try
        {
            if (!_asked) { _asked = true; await Radio.RequestAccessAsync(); }
            var all = await Radio.GetRadiosAsync();
            return all.FirstOrDefault(r => r.Kind == kind);
        }
        catch (Exception ex) { Logger.Info($"Radios ({kind}) unavailable: " + ex.GetType().Name); return null; }
    }

    /// <summary>(Wi-Fi on, Bluetooth on); null = this PC has no such radio.</summary>
    public static async Task<(bool? Wifi, bool? Bluetooth)> StatesAsync()
    {
        var w = await FindAsync(RadioKind.WiFi);
        var b = await FindAsync(RadioKind.Bluetooth);
        return (w == null ? null : w.State == RadioState.On, b == null ? null : b.State == RadioState.On);
    }

    /// <summary>Turns a radio on or off; true when Windows accepted it.</summary>
    public static async Task<bool> SetAsync(bool wifi, bool on)
    {
        var r = await FindAsync(wifi ? RadioKind.WiFi : RadioKind.Bluetooth);
        if (r == null) return false;
        try
        {
            var res = await r.SetStateAsync(on ? RadioState.On : RadioState.Off);
            if (res != RadioAccessStatus.Allowed) Logger.Info($"Radio switch refused: {res}");
            return res == RadioAccessStatus.Allowed;
        }
        catch (Exception ex) { Logger.Error("Radio switch failed", ex); return false; }
    }

    /// <summary>"MyWifi" for Wi-Fi, "Ethernet" for a cable, "" when offline.</summary>
    public static string NetworkName()
    {
        try
        {
            var p = NetworkInformation.GetInternetConnectionProfile();
            if (p == null) return "";
            if (p.IsWlanConnectionProfile) return p.WlanConnectionProfileDetails?.GetConnectedSsid() ?? p.ProfileName;
            return p.IsWwanConnectionProfile ? "Mobile" : "Ethernet";
        }
        catch { return ""; }
    }
}
