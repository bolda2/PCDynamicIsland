using System;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.Threading;

namespace PCDynamicIsland.Core;

/// <summary>
/// How much the island itself downloads and uploads. .NET counts every byte its sockets move (scores, weather, lyrics, updates...); this keeps
/// those two totals so the island's own network use can be checked: one line in the log every half hour. Traffic to a model running on this
/// PC is counted too. Nothing is sent anywhere.
/// </summary>
internal sealed class NetUsage : EventListener
{
    private static NetUsage? _it;
    private long _rx, _tx;

    public static void Start()
    {
        try { _it ??= new NetUsage(); }
        catch (Exception ex) { Logger.Error("Network counter failed", ex); }
    }

    /// <summary>Bytes received and sent since the island started (0, 0 before the first reading, about ten seconds in).</summary>
    public static (long Down, long Up) Total => _it == null ? (0, 0) : (Interlocked.Read(ref _it._rx), Interlocked.Read(ref _it._tx));

    protected override void OnEventSourceCreated(EventSource source)
    {
        if (source.Name != "System.Net.Sockets") return;
        EnableEvents(source, EventLevel.Informational, EventKeywords.None, new Dictionary<string, string?> { ["EventCounterIntervalSec"] = "10" });
    }

    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        if (e.EventName != "EventCounters" || e.Payload == null) return;
        foreach (var item in e.Payload)
        {
            if (item is not IDictionary<string, object> d || !d.TryGetValue("Name", out var n) || n is not string name) continue;
            bool received = name == "bytes-received";
            if (!received && name != "bytes-sent") continue;
            bool sum = d.TryGetValue("CounterType", out var ct) && ct as string == "Sum";
            if (!d.TryGetValue(sum ? "Increment" : "Mean", out var raw) || raw is not IConvertible c) continue;
            long v = (long)Math.Max(0, c.ToDouble(null));
            ref long slot = ref (received ? ref _rx : ref _tx);
            if (sum) Interlocked.Add(ref slot, v); else Interlocked.Exchange(ref slot, v);
        }
    }

    /// <summary>"4.1 MB" / "820 KB".</summary>
    public static string Size(long bytes) => bytes >= 10L << 20 ? $"{bytes / 1048576.0:0} MB" : bytes >= 1L << 20 ? $"{bytes / 1048576.0:0.0} MB" : $"{bytes / 1024.0:0} KB";
}
