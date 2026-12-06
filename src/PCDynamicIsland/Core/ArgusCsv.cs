using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace PCDynamicIsland.Core;

/// <summary>
/// CPU / GPU temperatures and loads from Argus Monitor's CSV measurement log (Settings > Logging > Log measurements to CSV file), for the
/// Argus versions that have no Data API (5.x). The header names are not unique ("Date,Time, CPU, CPU,CPU,GPU1,GPU1,SYSFAN,..."): the last
/// column of a part is its load, the ones before it are its temperatures. Pure logic; the file is only read, never written.
/// </summary>
public static class ArgusCsv
{
    /// <summary>Argus Monitor's default name for the measurement log (in Documents).</summary>
    public const string FileName = "ArgusMonitor_CSVLog.csv";
    /// <summary>A log that has not grown for this long means Argus is closed or its logging was switched off.</summary>
    public const double StaleSeconds = 150;

    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), FileName);

    /// <summary>One row as a reading; null when the header has no CPU / GPU columns, the row is cut short (still being written) or holds no figure.</summary>
    public static ThermalReading? Parse(string header, string row, uint cycle = 0)
    {
        var names = header.Split(',');
        var cells = row.Split(',');
        var cpu = new List<int>();
        var gpus = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 2; i < names.Length; i++)                      // 0 = Date, 1 = Time
        {
            string n = names[i].Trim();
            if (n.Equals("CPU", StringComparison.OrdinalIgnoreCase)) cpu.Add(i);
            else if (n.StartsWith("GPU", StringComparison.OrdinalIgnoreCase) && n.Skip(3).All(char.IsDigit))
            {
                if (!gpus.TryGetValue(n, out var list)) gpus[n] = list = new List<int>();
                list.Add(i);
            }
        }
        int last = Math.Max(cpu.DefaultIfEmpty(-1).Max(), gpus.Values.SelectMany(l => l).DefaultIfEmpty(-1).Max());
        if (last < 0 || cells.Length <= last) return null;

        double? Cell(int i) => double.TryParse(cells[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

        (double? Temp, double? Load) Part(List<int> cols)
        {
            if (cols.Count == 0) return (null, null);
            double? t = null;
            foreach (int c in cols.Count >= 2 ? cols.Take(cols.Count - 1) : cols)
                if (Cell(c) is { } v && v > 0 && v < 150) t = Math.Max(t ?? double.MinValue, v);   // 0 = no sensor
            double? load = cols.Count >= 2 && Cell(cols[^1]) is { } l && l >= 0 && l <= 100 ? l : null;
            return (t, load);
        }

        var c0 = Part(cpu);
        double? gt = null, gl = null;
        foreach (var g in gpus.Values)
        {
            var p = Part(g);
            if (p.Temp is { } t) gt = Math.Max(gt ?? double.MinValue, t);
            if (p.Load is { } l) gl = Math.Max(gl ?? double.MinValue, l);
        }
        if (c0.Temp == null && gt == null && c0.Load == null && gl == null) return null;
        return new ThermalReading(c0.Temp, gt, c0.Load, gl, cycle);
    }

    /// <summary>The newest complete row of the log at <paramref name="path"/>; null when there is no log, it has gone stale or nothing in it reads.
    /// Only the head and the tail of the file are read (it grows all day), and Argus may keep it open while writing.</summary>
    public static ThermalReading? ReadLatest(string path, DateTime nowUtc)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length < 32 || nowUtc - fi.LastWriteTimeUtc > TimeSpan.FromSeconds(StaleSeconds)) return null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            string head = Chunk(fs, 0), tail = Chunk(fs, Math.Max(0, fs.Length - 4096));
            string header = head.Split('\n')[0].TrimEnd('\r');
            var rows = tail.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
            // the newest row may still be being written: the last few are tried, newest first
            for (int i = rows.Count - 1; i >= 0 && i >= rows.Count - 3; i--)
                if (Parse(header, rows[i], (uint)(fi.Length & 0x7FFFFFFF)) is { } r) return r;
            return null;
        }
        catch { return null; }
    }

    private static string Chunk(FileStream fs, long from)
    {
        fs.Seek(from, SeekOrigin.Begin);
        var buf = new byte[(int)Math.Min(4096, fs.Length - from)];
        int n = 0;
        while (n < buf.Length) { int r = fs.Read(buf, n, buf.Length - n); if (r <= 0) break; n += r; }
        return Encoding.UTF8.GetString(buf, 0, n);
    }
}
