using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Enumeration.Pnp;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Reads the battery Windows itself exposes for PAIRED, CONNECTED Bluetooth mice and headsets (Battery Service / HFP indicator ->
/// device property {104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2). Shared by the mouse and headset modules; one full scan is cached for 5 s.
/// Windows gives ONE value per device, so left/right/case and charging are never reported from here. A device that exposes no value
/// shows as "not reported". Failures return an empty list (never throws). NEVER compiled with the Windows SDK or run on a real device:
/// the property key, the PnpObject query and the Class-of-Device / Appearance classification are from memory of the documentation.
/// </summary>
internal sealed class BluetoothBatteryScanner
{
    /// <summary>Devices already reported as unreadable (logged once, not on every scan).</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> SkippedIds = new();

    private const string BatteryKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private const string PnpContainer = "System.Devices.ContainerId";
    private const string AepContainer = "System.Devices.Aep.ContainerId";
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(5), Overall = TimeSpan.FromSeconds(8);

    /// <summary>One scanner shared by the mouse and headset modules so a single Windows query serves both.</summary>
    public static readonly BluetoothBatteryScanner Shared = new();

    private static readonly TimeSpan KeepOnFailure = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private List<DeviceBatteryReading> _cache = new();
    private DateTime _cacheUtc = DateTime.MinValue, _goodUtc = DateTime.MinValue;

    public async Task<List<DeviceBatteryReading>> ScanAsync(DeviceKind kind)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (DateTime.UtcNow - _cacheUtc > CacheFor)
            {
                var fresh = await ScanAllAsync().ConfigureAwait(false);
                _cacheUtc = DateTime.UtcNow;
                if (fresh != null) { _cache = fresh; _goodUtc = _cacheUtc; }
                else if (_cacheUtc - _goodUtc > KeepOnFailure) _cache = new List<DeviceBatteryReading>();   // a failed query must not look like a disconnect for the first 30 s
            }
            return _cache.FindAll(r => r.Kind == kind);
        }
        finally { _gate.Release(); }
    }

    /// <summary>null = the query itself failed (not the same as "no devices").</summary>
    private static async Task<List<DeviceBatteryReading>?> ScanAllAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(Overall);
            var paired = new List<BtPaired>();
            await ReadClassicAsync(paired, cts.Token).ConfigureAwait(false);
            await ReadLeAsync(paired, cts.Token).ConfigureAwait(false);
            if (paired.TrueForAll(p => p.Kind == null || !p.Connected)) return new List<DeviceBatteryReading>();
            var batteries = await ReadBatteriesAsync(cts.Token).ConfigureAwait(false);
            return BluetoothScanLogic.Build(paired, batteries);
        }
        catch (Exception ex)
        {
            Logger.Info("Bluetooth battery scan failed: " + ex.GetType().Name);
            return null;
        }
    }

    private static async Task ReadClassicAsync(List<BtPaired> into, CancellationToken ct)
    {
        try
        {
            var infos = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true), new[] { AepContainer })
                .AsTask(ct).ConfigureAwait(false);
            foreach (var di in infos)
            {
                try
                {
                    using var dev = await BluetoothDevice.FromIdAsync(di.Id).AsTask(ct).ConfigureAwait(false);
                    if (dev == null) continue;
                    var kind = BluetoothClassifier.FromClassOfDevice(dev.ClassOfDevice.RawValue);
                    into.Add(new BtPaired(dev.BluetoothAddress.ToString("X12"), dev.Name ?? di.Name ?? "", Container(di), kind,
                        dev.ConnectionStatus == BluetoothConnectionStatus.Connected, false));
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { if (SkippedIds.TryAdd(di.Id, 0)) Logger.Info("Bluetooth classic device skipped: " + ex.GetType().Name); }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Logger.Info("Bluetooth classic enumeration failed: " + ex.GetType().Name); }
    }

    private static async Task ReadLeAsync(List<BtPaired> into, CancellationToken ct)
    {
        try
        {
            var infos = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), new[] { AepContainer })
                .AsTask(ct).ConfigureAwait(false);
            foreach (var di in infos)
            {
                try
                {
                    using var dev = await BluetoothLEDevice.FromIdAsync(di.Id).AsTask(ct).ConfigureAwait(false);
                    if (dev == null) continue;
                    var kind = BluetoothClassifier.FromAppearance(dev.Appearance.RawValue);
                    into.Add(new BtPaired(dev.BluetoothAddress.ToString("X12"), dev.Name ?? di.Name ?? "", Container(di), kind,
                        dev.ConnectionStatus == BluetoothConnectionStatus.Connected, true));
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { Logger.Info("Bluetooth LE device skipped: " + ex.GetType().Name); }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Logger.Info("Bluetooth LE enumeration failed: " + ex.GetType().Name); }
    }

    private static async Task<Dictionary<Guid, object?>> ReadBatteriesAsync(CancellationToken ct)
    {
        var map = new Dictionary<Guid, object?>();
        var all = await PnpObject.FindAllAsync(PnpObjectType.Device, new[] { PnpContainer, BatteryKey }).AsTask(ct).ConfigureAwait(false);
        foreach (var o in all)
        {
            if (!o.Properties.TryGetValue(BatteryKey, out var value) || value == null) continue;
            if (!o.Properties.TryGetValue(PnpContainer, out var c) || c is not Guid g || g == Guid.Empty) continue;
            map[g] = value;
        }
        return map;
    }

    private static Guid Container(DeviceInformation di) =>
        di.Properties.TryGetValue(AepContainer, out var v) && v is Guid g ? g : Guid.Empty;
}
