using System;
using System.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // CLI: PCDynamicIsland.exe --notify "Title" "Message"  (posts to the running instance)
        // CLI: PCDynamicIsland.exe --remind 10m "stretch"  /  --remind 14:30 stand-up
        if (args.Length >= 2 && args[0].Equals("--remind", StringComparison.OrdinalIgnoreCase))
            return ControlPipe.Send("REMIND", string.Join(" ", args, 1, args.Length - 1)) ? 0 : 2;
        if (args.Length >= 2 && args[0].Equals("--timer", StringComparison.OrdinalIgnoreCase))
            return ControlPipe.Send("TIMER", string.Join(" ", args, 1, args.Length - 1)) ? 0 : 2;
        if (args.Length >= 2 && args[0].Equals("--launch", StringComparison.OrdinalIgnoreCase))
            return ControlPipe.Send("LAUNCH", string.Join(" ", args, 1, args.Length - 1)) ? 0 : 2;
        if (args.Length >= 2 && args[0].Equals("--profile", StringComparison.OrdinalIgnoreCase))
            return ControlPipe.Send("PROFILE", string.Join(" ", args, 1, args.Length - 1)) ? 0 : 2;
        if (args.Length >= 2 && args[0].Equals("--widget", StringComparison.OrdinalIgnoreCase))
            return ControlPipe.Send("WIDGET", args[1]) ? 0 : 2;
        if (args.Length >= 1 && args[0].Equals("--perf", StringComparison.OrdinalIgnoreCase))
            return ControlPipe.Send("PERF") ? 0 : 2;
        if (args.Length >= 1 && args[0].Equals("--check-update", StringComparison.OrdinalIgnoreCase))
            return ControlPipe.Send("UPDATE") ? 0 : 2;
        if (args.Length >= 2 && args[0].Equals("--notify", StringComparison.OrdinalIgnoreCase))
            return ControlPipe.Send("NOTIFY", args[1], args.Length > 2 ? args[2] : "") ? 0 : 2;

        using var mutex = new Mutex(true, @"Local\PCDynamicIsland.Singleton", out bool isFirst);
        if (!isFirst)
        {
            ControlPipe.Send("SETTINGS");   // already running: open its settings window
            return 0;
        }

        var app = new App();
        app.Run();
        return 0;
    }
}
