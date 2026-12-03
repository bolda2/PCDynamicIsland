using System;
using System.Collections.Generic;
using System.Threading;
using PCDynamicIsland.Core;
using PCDynamicIsland.Views;

namespace PCDynamicIsland.Tests;

internal static class TestEnv
{
    /// <summary>Before any test runs: the app's log and data files go to a temp folder, not the user's real %AppData%.</summary>
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Init() => Environment.SetEnvironmentVariable("PCDI_DATA_DIR", System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pcdi-tests"));
}

internal static class Sta
{
    /// <summary>Runs on a single-threaded-apartment thread (WPF types such as DispatcherTimer / BitmapSource).</summary>
    public static void Run(Action a)
    {
        Exception? error = null;
        var t = new Thread(() => { try { a(); } catch (Exception ex) { error = ex; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        if (error != null) throw new Exception("STA test failed: " + error.Message, error);
    }
}

internal sealed class FakePresenter : IIslandPresenter
{
    public IslandMode Mode { get; set; } = IslandMode.Compact;
    public List<IslandRequest> Presented { get; } = new();
    public int MediaCalls, CollapseCalls;
    public void Present(IslandRequest r) { Presented.Add(r); Mode = IslandMode.Notice; }
    public void PresentMedia() { MediaCalls++; Mode = IslandMode.Media; }
    public void Collapse() { CollapseCalls++; Mode = IslandMode.Compact; }
}

internal static class T
{
    public static AppSettings Settings() => new() { SmartExpansion = true, VolumeNotifications = true, DeviceNotifications = true };
    public static IslandRequest Req(IslandKind k, int pri, string key, double secs = 5) => new(k, pri, key, secs, key);
}
