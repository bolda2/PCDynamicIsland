using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Linq;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>Reads Windows' own event logs (no administrator rights needed) for crashes, freezes, graphics driver resets and sudden
/// restarts since a time. Only ever read when a game closes, for the weekly doctor, or when you ask.</summary>
public static class CrashWatch
{
    public static List<CrashInfo> Since(DateTime sinceUtc)
    {
        var res = new List<CrashInfo>();
        string after = sinceUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        string When = $"TimeCreated[@SystemTime>='{after}']";
        Read("Application", $"*[System[(EventID=1000 or EventID=1002) and {When}]]", (e, p) =>
        {
            if (e.ProviderName == "Application Error" && p.Count > 6) res.Add(new CrashInfo(At(e), CrashKind.Crash, p[0], p[3], p[6]));
            else if (e.ProviderName == "Application Hang" && p.Count > 0) res.Add(new CrashInfo(At(e), CrashKind.Hang, p[0]));
        });
        Read("System", $"*[System[(EventID=4101 or EventID=41) and {When}]]", (e, p) =>
        {
            if (e.Id == 4101 && e.ProviderName == "Display") res.Add(new CrashInfo(At(e), CrashKind.GpuReset, "", p.FirstOrDefault() ?? ""));
            else if (e.Id == 41 && e.ProviderName == "Microsoft-Windows-Kernel-Power") res.Add(new CrashInfo(At(e), CrashKind.PowerLoss, ""));
        });
        Read("Application", $"*[System[Provider[@Name='Windows Error Reporting'] and EventID=1001 and {When}]]", (e, p) =>
        {
            // the graphics card hanging is filed as a "live kernel event" 141 or 117
            if (p.Count > 5 && p[2] == "LiveKernelEvent" && p[5] is "141" or "117") res.Add(new CrashInfo(At(e), CrashKind.GpuReset, "", "", p[5]));
        });
        return res.OrderByDescending(c => c.At).ToList();
    }

    private static DateTime At(EventRecord e) => e.TimeCreated?.ToUniversalTime() ?? DateTime.UtcNow;

    private static void Read(string log, string query, Action<EventRecord, List<string>> each)
    {
        try
        {
            using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, query));
            for (int i = 0; i < 400; i++)
            {
                using var e = reader.ReadEvent();
                if (e == null) break;
                each(e, e.Properties.Select(x => x.Value?.ToString() ?? "").ToList());
            }
        }
        catch (Exception ex) { Logger.Info($"Event log {log}: {ex.GetType().Name}"); }
    }
}
