using System;
using System.Buffers.Binary;

namespace PCDynamicIsland.Core;

/// <summary>CPU / GPU temperatures (°C) and loads (%) read from Argus Monitor. null = not reported.</summary>
public sealed record ThermalReading(double? CpuTemp, double? GpuTemp, double? CpuLoad, double? GpuLoad, uint Cycle);

/// <summary>
/// Reader for Argus Monitor's shared-memory data API (layout version 3, see github.com/argotronic/argus_data_api,
/// argus_monitor_data_api.h). Packed layout: header 344 bytes, then up to 512 sensors of 209 bytes each
/// (type 1 byte, label 64 UTF-16 chars, unit 32 UTF-16 chars, value double, data index uint, sensor index uint). Pure logic.
/// </summary>
public static class ArgusData
{
    public const string MappingName = @"Global\ARGUSMONITOR_DATA_INTERFACE";
    public const string MutexName = @"Global\ARGUSMONITOR_DATA_INTERFACE_MUTEX";
    public const uint Signature = 0x4D677241;   // "ArgM"
    public const int HeaderSize = 344, SensorSize = 209, MaxSensors = 512, MaxTypes = 32, ApiVersion = 3;
    public const int Size = HeaderSize + MaxSensors * SensorSize;
    public const byte CpuTemperature = 6, GpuTemperature = 10, GpuLoad = 12, CpuLoad = 23;

    private const int OffVersion = 12, OffCycle = 16, OffTypeOffsets = 20, OffTypeCounts = 20 + MaxTypes * 4, OffTotal = 20 + MaxTypes * 8;
    private const int SensorValue = 1 + 64 * 2 + 32 * 2;

    /// <summary>Parses a snapshot; null if Argus is not providing data or the layout is not compatible.</summary>
    public static ThermalReading? Parse(ReadOnlySpan<byte> d)
    {
        if (d.Length < HeaderSize) return null;
        if (U(d, 0) != Signature || U(d, OffVersion) < ApiVersion) return null;
        uint total = U(d, OffTotal);
        if (total > MaxSensors || d.Length < HeaderSize + total * SensorSize) return null;
        for (int t = 0; t < MaxTypes; t++)
        {
            uint off = U(d, OffTypeOffsets + t * 4), cnt = U(d, OffTypeCounts + t * 4);
            if (off > total || cnt > total - off) return null;
        }
        return new ThermalReading(Values(d, CpuTemperature).Max, Values(d, GpuTemperature).Max, Values(d, CpuLoad).Avg, Values(d, GpuLoad).Max, U(d, OffCycle));
    }

    private static uint U(ReadOnlySpan<byte> d, int off) => BinaryPrimitives.ReadUInt32LittleEndian(d.Slice(off, 4));

    private static (double? Max, double? Avg) Values(ReadOnlySpan<byte> d, byte type)
    {
        uint off = U(d, OffTypeOffsets + type * 4), cnt = U(d, OffTypeCounts + type * 4);
        double max = double.MinValue, sum = 0; int n = 0;
        for (uint i = 0; i < cnt; i++)
        {
            int b = HeaderSize + (int)(off + i) * SensorSize;
            if (d[b] != type) continue;
            double v = BinaryPrimitives.ReadDoubleLittleEndian(d.Slice(b + SensorValue, 8));
            if (double.IsNaN(v) || double.IsInfinity(v)) continue;
            max = Math.Max(max, v); sum += v; n++;
        }
        return n == 0 ? (null, null) : (max, sum / n);
    }
}
