using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Asks a RUNNING Logitech G HUB for the battery of its mice over G HUB's local websocket (ws://localhost:9010, subprotocol "json").
/// Does nothing when G HUB is not running. Every failure (G HUB not installed, newer G HUB without this endpoint, timeout, bad JSON)
/// returns an empty list and never throws. No level is ever estimated. The endpoint and message shapes are from memory of public
/// tools and have NOT been checked against a real G HUB / G305; newer G HUB versions may use something else.
/// </summary>
internal sealed class GHubClient
{
    private static readonly Uri Endpoint = new("ws://127.0.0.1:9010");
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2), ReplyTimeout = TimeSpan.FromSeconds(2);

    public static bool IsGHubRunning()
    {
        try
        {
            foreach (var name in new[] { "lghub_agent", "lghub" })
            {
                var procs = Process.GetProcessesByName(name);
                bool any = procs.Length > 0;
                foreach (var p in procs) p.Dispose();
                if (any) return true;
            }
        }
        catch { }
        return false;
    }

    public async Task<List<DeviceBatteryReading>> ScanAsync()
    {
        var result = new List<DeviceBatteryReading>();
        if (!IsGHubRunning()) return result;
        try
        {
            using var overall = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var ws = new ClientWebSocket();
            ws.Options.AddSubProtocol("json");
            using (var c = CancellationTokenSource.CreateLinkedTokenSource(overall.Token))
            {
                c.CancelAfter(ConnectTimeout);
                await ws.ConnectAsync(Endpoint, c.Token).ConfigureAwait(false);
            }

            string? list = await RequestAsync(ws, "devices", "/devices/list", overall.Token).ConfigureAwait(false);
            if (list == null) return result;
            foreach (var d in GHubParser.ParseDeviceList(list))
            {
                if (!GHubParser.IsMouse(d)) continue;
                string? raw = await RequestAsync(ws, "bat-" + d.Id, $"/battery/{d.Id}/state", overall.Token).ConfigureAwait(false);
                var b = raw == null ? null : GHubParser.ParseBattery(raw);
                result.Add(new DeviceBatteryReading("ghub:" + d.Id, d.Name, DeviceKind.Mouse, Connected: true,
                    b?.Percent, b?.Charging, Source: "G HUB",
                    Detail: b?.Percent == null ? "G HUB gave no battery level" : ""));
            }
            try { await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).ConfigureAwait(false); } catch { }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or System.Net.Sockets.SocketException or InvalidOperationException)
        {
            Logger.Info("G HUB battery query not available: " + ex.GetType().Name);
            return new List<DeviceBatteryReading>();
        }
        catch (Exception ex)
        {
            Logger.Error("G HUB battery query failed", ex);
            return new List<DeviceBatteryReading>();
        }
        return result;
    }

    /// <summary>Send one GET frame and wait (max 2 s) for the frame answering it; unrelated frames are skipped.</summary>
    private static async Task<string?> RequestAsync(ClientWebSocket ws, string msgId, string path, CancellationToken outer)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(outer);
        cts.CancelAfter(ReplyTimeout);
        try
        {
            var bytes = Encoding.UTF8.GetBytes(GHubParser.BuildRequest(msgId, path));
            await ws.SendAsync(bytes, WebSocketMessageType.Text, true, cts.Token).ConfigureAwait(false);
            while (!cts.IsCancellationRequested)
            {
                string? msg = await ReceiveTextAsync(ws, cts.Token).ConfigureAwait(false);
                if (msg == null) return null;
                if (GHubParser.IsResponseTo(msg, msgId, path)) return msg;
            }
        }
        catch (OperationCanceledException) { }
        return null;
    }

    private static async Task<string?> ReceiveTextAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[8192];
        using var ms = new System.IO.MemoryStream();
        while (true)
        {
            var r = await ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buffer, 0, r.Count);
            if (ms.Length > 256 * 1024) return null;       // refuse absurdly large frames
            if (r.EndOfMessage) break;
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
