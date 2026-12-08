using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>Reads the PC when asked (never in the background): programs and what they use, memory, disks, start-up programs, how long it
/// has been on. Everything stays in memory on this PC.</summary>
public static class PcProbe
{
    public static Task<PcSnapshot> ReadAsync(ThermalReading? thermal) => Task.Run(async () =>
    {
        var clock = Stopwatch.StartNew();
        var before = Sample();
        bool haveCpu = NativeMethods.GetSystemTimes(out ulong i0, out ulong k0, out ulong u0);
        var ping = PingAsync();
        await Task.Delay(1100);
        var after = Sample();
        double seconds = clock.Elapsed.TotalSeconds, cpu = 0;
        if (haveCpu && NativeMethods.GetSystemTimes(out ulong i1, out ulong k1, out ulong u1))
        {
            double total = (k1 - k0) + (double)(u1 - u0);
            if (total > 0) cpu = Math.Clamp(100 * (total - (i1 - i0)) / total, 0, 100);
        }
        var apps = after.Values.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(g => new ProcUse(Friendly(g.Key), g.Sum(p => p.Bytes),
            g.Sum(p => before.TryGetValue(p.Id, out var b) && p.Cpu >= b.Cpu ? (p.Cpu - b.Cpu).TotalSeconds : 0) / Math.Max(0.1, seconds) / Environment.ProcessorCount * 100,
            g.Count())).ToList();
        var memory = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
        NativeMethods.GlobalMemoryStatusEx(ref memory);
        return new PcSnapshot(cpu, (long)(memory.ullTotalPhys - Math.Min(memory.ullAvailPhys, memory.ullTotalPhys)), (long)memory.ullTotalPhys,
            apps.OrderByDescending(a => a.Bytes).Take(6).ToList(), apps.OrderByDescending(a => a.Cpu).Take(6).ToList(), Drives(),
            TimeSpan.FromMilliseconds(Environment.TickCount64), Startup(), thermal?.CpuTemp, thermal?.GpuTemp, await ping,
            FolderBytes(Path.GetTempPath()), OldDownloads(), RestartPending());
    });

    private static Dictionary<int, (int Id, string Name, long Bytes, TimeSpan Cpu)> Sample()
    {
        var res = new Dictionary<int, (int, string, long, TimeSpan)>();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id == 0) continue;
                TimeSpan cpu;
                try { cpu = p.TotalProcessorTime; } catch { cpu = TimeSpan.Zero; }           // protected processes
                res[p.Id] = (p.Id, p.ProcessName, p.WorkingSet64, cpu);
            }
            catch { }
            finally { p.Dispose(); }
        }
        return res;
    }

    private static string Friendly(string process) => process.ToLowerInvariant() switch
    {
        "chrome" => "Chrome", "msedge" => "Edge", "msedgewebview2" => "Edge WebView", "brave" => "Brave", "firefox" => "Firefox", "opera" => "Opera",
        "discord" => "Discord", "steam" => "Steam", "steamwebhelper" => "Steam", "spotify" => "Spotify", "code" => "VS Code", "devenv" => "Visual Studio",
        "explorer" => "Windows Explorer", "dwm" => "Desktop Window Manager", "msmpeng" => "Windows Defender", "searchhost" => "Windows Search",
        "ollama" => "Ollama", "ollama_llama_server" => "Ollama", "whatsapp" => "WhatsApp", "telegram" => "Telegram", "obs64" => "OBS", "claude" => "Claude",
        "epicgameslauncher" => "Epic Games", "riotclientservices" => "Riot Client", "pcdynamicisland" => "Dynamic Island", "memory compression" => "Memory Compression",
        _ => process.Length > 0 ? char.ToUpperInvariant(process[0]) + process[1..] : process,
    };

    private static List<DriveUse> Drives()
    {
        var res = new List<DriveUse>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try { if (d.DriveType == DriveType.Fixed && d.IsReady && d.TotalSize > 8L << 30) res.Add(new DriveUse(d.Name.TrimEnd('\\'), d.AvailableFreeSpace, d.TotalSize)); }
            catch { }
        }
        return res;
    }

    /// <summary>What starts with Windows (the Run keys and the Start-up folders), and whether Task Manager has it switched off.</summary>
    private static List<StartupApp> Startup()
    {
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run", approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";
        var res = new List<StartupApp>();
        void Keys(RegistryKey hive, string path, RegistryKey approvedHive, string approvedPath)
        {
            try
            {
                using var k = hive.OpenSubKey(path);
                if (k == null) return;
                using var a = approvedHive.OpenSubKey(approvedPath);
                foreach (var name in k.GetValueNames())
                    if (name.Length > 0) res.Add(new StartupApp(Clean(name), !(a?.GetValue(name) is byte[] { Length: > 0 } b && (b[0] & 1) == 1)));
            }
            catch { }
        }
        Keys(Registry.CurrentUser, run, Registry.CurrentUser, approved + @"\Run");
        Keys(Registry.LocalMachine, run, Registry.LocalMachine, approved + @"\Run");
        Keys(Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", Registry.LocalMachine, approved + @"\Run32");
        foreach (var folder in new[] { Environment.SpecialFolder.Startup, Environment.SpecialFolder.CommonStartup })
        {
            try
            {
                var dir = Environment.GetFolderPath(folder);
                if (dir.Length == 0 || !Directory.Exists(dir)) continue;
                using var a = (folder == Environment.SpecialFolder.Startup ? Registry.CurrentUser : Registry.LocalMachine).OpenSubKey(approved + @"\StartupFolder");
                foreach (var f in Directory.EnumerateFiles(dir).Where(f => !f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                    res.Add(new StartupApp(Clean(Path.GetFileNameWithoutExtension(f)), !(a?.GetValue(Path.GetFileName(f)) is byte[] { Length: > 0 } b && (b[0] & 1) == 1)));
            }
            catch { }
        }
        return res.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(g => new StartupApp(g.Key, g.Any(x => x.Enabled))).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>A start-up entry's name as a person would know it.</summary>
    private static string Clean(string name)
    {
        if (name.StartsWith("electron.app.", StringComparison.OrdinalIgnoreCase)) name = name["electron.app.".Length..];
        foreach (var (starts, known) in new[]
        {
            ("MicrosoftEdgeAutoLaunch", "Microsoft Edge"), ("GoogleUpdater", "Google Updater"), ("GoogleChromeAutoLaunch", "Chrome"), ("BraveSoftware", "Brave"),
            ("RtkAudUService", "Realtek Audio"), ("AMDNoiseSuppression", "AMD Noise Suppression"), ("SecurityHealth", "Windows Security"), ("Discord", "Discord"),
        })
            if (name.StartsWith(starts, StringComparison.OrdinalIgnoreCase)) return known;
        int i = name.IndexOf('_');
        return i > 3 && name.Length - i > 8 ? name[..i] : name;
    }

    /// <summary>Bytes in a folder, looking for two seconds at most.</summary>
    private static long FolderBytes(string path)
    {
        long total = 0;
        var clock = Stopwatch.StartNew();
        try
        {
            foreach (var f in new DirectoryInfo(path).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                try { total += f.Length; } catch { }
                if (clock.Elapsed.TotalSeconds > 2) break;
            }
        }
        catch { }
        return total;
    }

    private static long OldDownloads()
    {
        try
        {
            var dir = new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
            var cut = DateTime.Now.AddDays(-30);
            return dir.Exists ? dir.EnumerateFiles().Where(f => f.LastAccessTime < cut && f.LastWriteTime < cut).Sum(f => f.Length) : 0;
        }
        catch { return 0; }
    }

    private static bool RestartPending()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
            return k != null;
        }
        catch { return false; }
    }

    private static async Task<double?> PingAsync()
    {
        try
        {
            using var p = new Ping();
            var r = await p.SendPingAsync("1.1.1.1", 1200);
            return r.Status == IPStatus.Success ? r.RoundtripTime : null;
        }
        catch { return null; }
    }
}
