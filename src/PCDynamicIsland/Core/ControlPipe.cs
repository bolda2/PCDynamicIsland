using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PCDynamicIsland.Core;

/// <summary>Local named pipe so a 2nd launch / CLI call can talk to the running instance.</summary>
public sealed class ControlPipe : IDisposable
{
    /// <summary>An instance started with its own data folder (PCDI_DATA_DIR: a test or a recording) is a separate island: it gets its own
    /// single-instance lock and its own pipe, so it never talks to, or takes over from, the one installed on this PC. Empty otherwise.</summary>
    public static string InstanceSuffix { get; } = Environment.GetEnvironmentVariable("PCDI_DATA_DIR") is { Length: > 0 } d
        ? "." + (Math.Abs(d.TrimEnd((char)92, '/').ToLowerInvariant().Aggregate(17, (h, c) => unchecked(h * 31 + c)) % 100000)).ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
    public static string PipeName { get; } = "PCDynamicIsland.Control.v1" + InstanceSuffix;
    public event Action<string[]>? Received;
    private readonly CancellationTokenSource _cts = new();

    public void Start() => Task.Run(LoopAsync);

    private async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(_cts.Token);
                using var reader = new StreamReader(server, Encoding.UTF8);
                var line = await reader.ReadLineAsync();
                if (!string.IsNullOrEmpty(line)) Received?.Invoke(line.Split('\t'));
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Logger.Error("Control pipe error", ex); await Task.Delay(500); }
        }
    }

    public static bool Send(params string[] parts)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            c.Connect(1500);
            using var w = new StreamWriter(c, new UTF8Encoding(false));
            w.WriteLine(string.Join("\t", parts.Select(p => p.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '))));
            w.Flush();
            return true;
        }
        catch { return false; }
    }

    public void Dispose() => _cts.Cancel();
}
