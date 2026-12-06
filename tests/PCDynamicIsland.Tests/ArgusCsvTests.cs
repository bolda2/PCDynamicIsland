using System;
using System.IO;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

public class ArgusCsvTests
{
    // the layout of Argus Monitor 5.2's measurement log: CPU, CPU, CPU (two temperatures, then the load), GPU1, GPU1 (temperature, load), fans...
    private const string Header = "Date,Time, CPU, CPU,CPU,GPU1,GPU1,SYSFAN,CPUFAN,AUXFAN0,,SYSTIN,";
    private const string Idle = "12/6/2026, 2:38:39 PM,45,45,8,50,6,0,1050,974,0,35,";
    private const string Busy = "12/6/2026, 2:41:30 PM,58,57,100,47,17,0,1174,974,0,35,";

    [Fact]
    public void TheLastColumnOfAPartIsItsLoadTheOnesBeforeItAreTemperatures()
    {
        var r = ArgusCsv.Parse(Header, Idle)!;
        Assert.Equal(45.0, r.CpuTemp); Assert.Equal(8.0, r.CpuLoad);
        Assert.Equal(50.0, r.GpuTemp); Assert.Equal(6.0, r.GpuLoad);
        var b = ArgusCsv.Parse(Header, Busy)!;
        Assert.Equal(58.0, b.CpuTemp);       // the hotter of the two temperature columns
        Assert.Equal(100.0, b.CpuLoad);
    }

    [Fact]
    public void ZeroIsNoSensorForATemperatureButARealLoad()
    {
        var r = ArgusCsv.Parse("Date,Time,CPU,CPU,GPU1,GPU1", "12/6/2026, 2:38:39 PM,40,10,0,0")!;
        Assert.Equal(40.0, r.CpuTemp);
        Assert.Null(r.GpuTemp);
        Assert.Equal(0.0, r.GpuLoad);
    }

    [Fact]
    public void SeveralGpusReportTheHottestAndTheBusiest()
    {
        var r = ArgusCsv.Parse("Date,Time,CPU,CPU,GPU1,GPU1,GPU2,GPU2", "12/6/2026, 2:38:39 PM,40,10,50,20,65,5")!;
        Assert.Equal(65.0, r.GpuTemp);
        Assert.Equal(20.0, r.GpuLoad);
    }

    [Fact]
    public void ARowStillBeingWrittenOrWithoutPartsReadsAsNothing()
    {
        Assert.Null(ArgusCsv.Parse(Header, "12/6/2026, 2:41:51 PM,5"));                 // cut short
        Assert.Null(ArgusCsv.Parse("Date,Time,SYSFAN", "12/6/2026, 2:38:39 PM,1000"));   // no CPU / GPU columns
        Assert.Null(ArgusCsv.Parse(Header, Header));                                     // the header row itself holds no figure
    }

    [Fact]
    public void TheNewestCompleteRowOfTheFileIsReadAndStaleOrMissingLogsAreNot()
    {
        string path = Path.Combine(Path.GetTempPath(), "argus-" + Guid.NewGuid().ToString("N") + ".csv");
        try
        {
            File.WriteAllText(path, Header + "\r\n" + Idle + "\r\n" + Busy + "\r\n" + "12/6/2026, 2:41:51 PM,5");   // the last row is still being written
            var r = ArgusCsv.ReadLatest(path, DateTime.UtcNow)!;
            Assert.Equal(100.0, r.CpuLoad);                                                   // falls back to the newest complete row
            Assert.Null(ArgusCsv.ReadLatest(path, DateTime.UtcNow.AddMinutes(10)));          // Argus closed: the log has gone stale
            Assert.Null(ArgusCsv.ReadLatest(path + ".missing", DateTime.UtcNow));

            // Argus keeps the file open while it writes: reading must not need it closed
            using var writer = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
            Assert.NotNull(ArgusCsv.ReadLatest(path, DateTime.UtcNow));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void OnlyTheEndOfALongLogIsRead()
    {
        string path = Path.Combine(Path.GetTempPath(), "argus-" + Guid.NewGuid().ToString("N") + ".csv");
        try
        {
            using (var w = new StreamWriter(path))
            {
                w.WriteLine(Header);
                for (int i = 0; i < 3000; i++) w.WriteLine(Idle);            // ~150 KB of rows
                w.WriteLine(Busy);
            }
            Assert.True(new FileInfo(path).Length > 100_000);
            var r = ArgusCsv.ReadLatest(path, DateTime.UtcNow)!;
            Assert.Equal(58.0, r.CpuTemp);                                    // the last row, with the header taken from the top
        }
        finally { File.Delete(path); }
    }
}
