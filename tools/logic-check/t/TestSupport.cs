using System;
using System.Collections.Generic;
using System.Threading;
using PCDynamicIsland.Core;
using PCDynamicIsland.Views;

namespace PCDynamicIsland.Tests;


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
