using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Wireless mouse battery. Providers (each switchable in settings): Logitech G HUB websocket, direct HID++ to the LIGHTSPEED receiver
/// (G305), Windows Bluetooth battery property. HID++ is skipped in a scan when G HUB already delivered a real level (avoids two programs
/// talking to the receiver at once). Nothing is estimated. Not run on Windows / real hardware yet.
/// </summary>
internal sealed class MouseBatteryModule : DeviceBatteryModuleBase
{
    public override string Name => "Mouse battery";
    protected override DeviceKind Kind => DeviceKind.Mouse;
    protected override bool WidgetOn(AppSettings s) => s.MouseBatteryWidget;
    protected override bool NotificationsOn(AppSettings s) => s.MouseBatteryNotifications;
    protected override int LowPercent(AppSettings s) => s.MouseLowPercent;

    private readonly HidppMouseProvider _hidpp = new();
    private readonly GHubClient _ghub = new();

    protected override async Task<List<DeviceBatteryReading>> ScanProvidersAsync(AppSettings s)
    {
        var all = new List<DeviceBatteryReading>();
        Task<List<DeviceBatteryReading>>? bt = s.MouseUseBluetooth ? Safe(() => BluetoothBatteryScanner.Shared.ScanAsync(DeviceKind.Mouse)) : null;

        var gh = new List<DeviceBatteryReading>();
        if (s.MouseUseGHub) gh = await Safe(_ghub.ScanAsync).ConfigureAwait(false);
        all.AddRange(gh);

        if (s.MouseUseHidpp && !gh.Any(r => r.HasLevel))
            all.AddRange(await Safe(_hidpp.ScanAsync).ConfigureAwait(false));
        if (bt != null) all.AddRange(await bt.ConfigureAwait(false));
        return all;
    }

    private static async Task<List<DeviceBatteryReading>> Safe(System.Func<Task<List<DeviceBatteryReading>>> f)
    {
        try { return await f().ConfigureAwait(false); }
        catch (System.Exception ex) { Logger.Error("Mouse battery provider failed", ex); return new List<DeviceBatteryReading>(); }
    }
}
