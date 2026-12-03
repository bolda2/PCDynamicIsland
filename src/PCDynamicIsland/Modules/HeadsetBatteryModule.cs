using System.Collections.Generic;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Bluetooth headphone / earbud battery from the single value Windows exposes per paired, connected device. Left/right/case levels and
/// charging are NOT available from Windows' generic property and are never invented (the card/model supports them for a future
/// vendor-specific source). Not run on a real headset yet.
/// </summary>
internal sealed class HeadsetBatteryModule : DeviceBatteryModuleBase
{
    public override string Name => "Headset battery";
    protected override DeviceKind Kind => DeviceKind.Headset;
    protected override bool WidgetOn(AppSettings s) => s.HeadsetBatteryWidget;
    protected override bool NotificationsOn(AppSettings s) => s.HeadsetBatteryNotifications;
    protected override int LowPercent(AppSettings s) => s.HeadsetLowPercent;

    protected override async Task<List<DeviceBatteryReading>> ScanProvidersAsync(AppSettings s)
    {
        try { return await BluetoothBatteryScanner.Shared.ScanAsync(DeviceKind.Headset).ConfigureAwait(false); }
        catch (System.Exception ex) { Logger.Error("Headset battery scan failed", ex); return new List<DeviceBatteryReading>(); }
    }
}
