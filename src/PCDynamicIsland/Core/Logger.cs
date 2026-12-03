using System;
using System.IO;

namespace PCDynamicIsland.Core;

public static class Logger
{
    private static readonly object Gate = new();
    /// <summary>App data folder; PCDI_DATA_DIR overrides it (the tests use a temp folder so they never write into your real log).</summary>
    public static string Dir { get; } = Environment.GetEnvironmentVariable("PCDI_DATA_DIR") is { Length: > 0 } d ? d : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCDynamicIsland");
    private static string FilePath => Path.Combine(Dir, "app.log");

    public static void Info(string msg) => Write("INFO", msg);
    public static void Error(string msg, Exception? ex = null) => Write("ERROR", ex == null ? msg : $"{msg}: {ex}");

    private static void Write(string level, string msg)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Dir);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 1_000_000)
                    File.Move(FilePath, FilePath + ".old", true);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {msg}{Environment.NewLine}");
            }
        }
        catch { /* logging must never crash the app */ }
    }
}
