using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.Win32;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// "Microphone / camera in use" indicator. Reads the usage records Windows itself keeps for the privacy indicator
/// (HKCU\...\CapabilityAccessManager\ConsentStore\microphone|webcam, per-app LastUsedTimeStart/Stop). Polls every 3 s
/// while enabled; never opens, records or captures any device. Publishes PrivacyChanged only when the state changes.
/// A stale record (an app that crashed while recording) can keep showing "in use" until Windows clears it.
/// </summary>
public sealed class PrivacyModule : IIslandModule
{
    public string Name => "Privacy indicator";
    private const string Root = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
    private IslandContext _ctx = null!;
    private Timer? _timer;
    private readonly object _gate = new();
    private bool _mic, _cam, _disposed;
    private string _micApp = "", _camApp = "";

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        ctx.Settings.Changed += Apply;
        Apply();
    }

    private void Apply()
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (_ctx.Settings.PrivacyIndicator && _timer == null) _timer = new Timer(_ => Poll(), null, 1000, 3000);
            else if (!_ctx.Settings.PrivacyIndicator && _timer != null)
            {
                _timer.Dispose(); _timer = null;
                _mic = _cam = false; _micApp = _camApp = "";
            }
        }
    }

    private void Poll()
    {
        if (_disposed) return;
        try
        {
            var (mic, micApp) = Probe("microphone");
            var (cam, camApp) = Probe("webcam");
            bool changed;
            lock (_gate)
            {
                changed = mic != _mic || cam != _cam || micApp != _micApp || camApp != _camApp;
                _mic = mic; _cam = cam; _micApp = micApp; _camApp = camApp;
            }
            if (changed) _ctx.Bus.Publish(new PrivacyChanged(mic, cam, micApp, camApp));
        }
        catch (Exception ex) { Logger.Error("Privacy poll failed", ex); }
    }

    private static (bool InUse, string Apps) Probe(string capability)
    {
        using var root = Registry.CurrentUser.OpenSubKey($@"{Root}\{capability}");
        if (root == null) return (false, "");
        var apps = new List<string>();
        foreach (var name in root.GetSubKeyNames())
        {
            if (name == "NonPackaged")
            {
                using var np = root.OpenSubKey(name);
                if (np == null) continue;
                foreach (var sub in np.GetSubKeyNames()) Check(np, sub, apps);
            }
            else Check(root, name, apps);
        }
        return (apps.Count > 0, string.Join(" \u00B7 ", apps.Distinct()));
    }

    private static void Check(RegistryKey parent, string name, List<string> apps)
    {
        using var k = parent.OpenSubKey(name);
        if (k == null) return;
        long start = k.GetValue("LastUsedTimeStart") is long a ? a : 0;
        long stop = k.GetValue("LastUsedTimeStop") is long b ? b : 0;
        if (PrivacyLogic.IsInUse(start, stop)) apps.Add(PrivacyLogic.AppName(name));
    }

    public void Dispose()
    {
        lock (_gate) { _disposed = true; _timer?.Dispose(); _timer = null; }
        if (_ctx != null) _ctx.Settings.Changed -= Apply;
    }
}
