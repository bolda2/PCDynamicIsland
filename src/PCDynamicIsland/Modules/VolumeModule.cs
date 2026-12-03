using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// System volume / mute / default-device tracking through Core Audio (NAudio), plus the master peak meter
/// used by the visualizer. Reads levels only - audio is never captured, recorded or transmitted.
/// </summary>
public sealed class VolumeModule : IIslandModule, IMMNotificationClient
{
    public string Name => "Volume (Core Audio)";

    private IslandContext _ctx = null!;
    private MMDeviceEnumerator? _enum;
    private MMDevice? _dev;
    private readonly object _lock = new();
    private double _lastLevel = -1;
    private bool _lastMuted;
    private string _deviceName = "";
    private DateTime _startedUtc;
    private bool _disposed;

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        _startedUtc = DateTime.UtcNow;
        try
        {
            _enum = new MMDeviceEnumerator();
            Attach();
            _enum.RegisterEndpointNotificationCallback(this);
        }
        catch (Exception ex) { Logger.Error("Volume module failed to start", ex); }
    }

    private void Attach()
    {
        lock (_lock)
        {
            Detach();
            try
            {
                _dev = _enum!.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                _deviceName = _dev.FriendlyName;
                var ep = _dev.AudioEndpointVolume;
                _lastLevel = ep.MasterVolumeLevelScalar;
                _lastMuted = ep.Mute;
                ep.OnVolumeNotification += OnVolume;
            }
            catch (Exception ex) { Logger.Error("No default render device", ex); _dev = null; _deviceName = ""; }
        }
    }

    private void Detach()
    {
        try { if (_dev != null) _dev.AudioEndpointVolume.OnVolumeNotification -= OnVolume; } catch { }
        _dev = null;
    }

    /// <summary>Test hook: attach a context without touching any audio device.</summary>
    internal void InitForTest(IslandContext ctx, string deviceName, double level, bool muted)
    { _ctx = ctx; _deviceName = deviceName; _lastLevel = level; _lastMuted = muted; }

    private void OnVolume(AudioVolumeNotificationData d)
    {
        ProcessVolume(d.MasterVolume, d.Muted);
    }

    /// <summary>Filters duplicate/no-op volume notifications and publishes VolumeChanged (internal: unit-tested).</summary>
    internal void ProcessVolume(double level, bool muted)
    {
        if (_disposed) return;
        if (Math.Abs(level - _lastLevel) < 0.0005 && muted == _lastMuted) return;   // not a real change
        _lastLevel = level; _lastMuted = muted;
        _ctx.Bus.Publish(new VolumeChanged(level, muted, _deviceName));
    }

    /// <summary>Master peak (0..1) of the default output, or -1 if unavailable.</summary>
    private readonly object _sessGate = new();
    private DateTime _sessRefreshUtc = DateTime.MinValue;
    private MMDevice? _sessDevice;
    private List<(string Process, AudioSessionControl Control)> _sessions = new();

    /// <summary>Peak level (0..1) of the audio session(s) belonging to <paramref name="src"/>'s process; falls back to the
    /// master level when the source is unknown or its session is not found; -1 when there is no output device.</summary>
    public float GetPeakFor(MediaSource src)
    {
        var names = MediaSourceCatalog.ProcessNames(src);
        if (names.Length == 0) return GetPeak();
        try
        {
            var d = _dev;
            if (d == null) return -1f;
            List<(string Process, AudioSessionControl Control)> sessions;
            lock (_sessGate)
            {
                if (!ReferenceEquals(_sessDevice, d) || (DateTime.UtcNow - _sessRefreshUtc).TotalSeconds >= 2)
                {
                    _sessDevice = d; _sessRefreshUtc = DateTime.UtcNow;
                    var list = new List<(string, AudioSessionControl)>();
                    var mgr = d.AudioSessionManager;
                    mgr.RefreshSessions();
                    var col = mgr.Sessions;
                    for (int i = 0; i < col.Count; i++)
                    {
                        try
                        {
                            var c = col[i];
                            int pid = (int)c.GetProcessID;
                            if (pid <= 0) continue;
                            list.Add((Process.GetProcessById(pid).ProcessName, c));
                        }
                        catch { /* process ended or access denied */ }
                    }
                    _sessions = list;
                }
                sessions = _sessions;
            }
            float max = -1f;
            foreach (var (proc, ctl) in sessions)
                if (names.Any(n => string.Equals(n, proc, StringComparison.OrdinalIgnoreCase)))
                    max = Math.Max(max, ctl.AudioMeterInformation.MasterPeakValue);
            return max >= 0 ? max : GetPeak();
        }
        catch { return GetPeak(); }
    }

    // ------------------------------------------------------------------ call ducking
    private static readonly HashSet<string> MediaApps = new(StringComparer.OrdinalIgnoreCase)
    { "spotify", "chrome", "brave", "msedge", "firefox", "opera", "vlc", "wmplayer", "music.ui", "iptvsmarterspro", "potplayermini64", "mpc-hc64", "netflix" };
    private readonly Dictionary<int, (float Original, float Ducked)> _ducked = new();

    /// <summary>Calls: music / video apps go down to a quarter of their volume (never the app the call is in) and come back
    /// afterwards - unless the user changed that app's volume meanwhile, which then stays as they set it.</summary>
    public void Duck(bool on, string callApp)
    {
        try
        {
            var d = _dev; if (d == null) return;
            string except = AppThemes.Normalize(callApp);
            var mgr = d.AudioSessionManager; mgr.RefreshSessions();
            var col = mgr.Sessions;
            lock (_ducked)
            {
                for (int i = 0; i < col.Count; i++)
                {
                    try
                    {
                        var c = col[i];
                        int pid = (int)c.GetProcessID;
                        if (pid <= 0) continue;
                        string proc = AppThemes.Normalize(Process.GetProcessById(pid).ProcessName);
                        if (!MediaApps.Contains(proc) || proc == except) continue;
                        var vol = c.SimpleAudioVolume;
                        if (on && !_ducked.ContainsKey(pid))
                        {
                            float orig = vol.Volume, low = orig * 0.25f;
                            _ducked[pid] = (orig, low); vol.Volume = low;
                        }
                        else if (!on && _ducked.TryGetValue(pid, out var st))
                        {
                            if (Math.Abs(vol.Volume - st.Ducked) < 0.03f) vol.Volume = st.Original;
                            _ducked.Remove(pid);
                        }
                    }
                    catch { /* process gone / access denied */ }
                }
                if (!on) _ducked.Clear();
            }
        }
        catch (Exception ex) { Logger.Error("Ducking failed", ex); }
    }

    /// <summary>Current master volume (0..1) and mute of the default output.</summary>
    public (double Level, bool Muted, string Device) Current
    {
        get { try { var d = _dev; return d == null ? (0, false, "") : (d.AudioEndpointVolume.MasterVolumeLevelScalar, d.AudioEndpointVolume.Mute, _deviceName); } catch { return (0, false, ""); } }
    }

    /// <summary>Sets the master volume (0..1); un-mutes when raised above zero.</summary>
    public void SetLevel(double level)
    {
        try
        {
            var d = _dev; if (d == null) return;
            d.AudioEndpointVolume.MasterVolumeLevelScalar = (float)Math.Clamp(level, 0, 1);
            if (level > 0.001 && d.AudioEndpointVolume.Mute) d.AudioEndpointVolume.Mute = false;
        }
        catch (Exception ex) { Logger.Error("Set volume failed", ex); }
    }

    public void ToggleMute() { try { var d = _dev; if (d != null) d.AudioEndpointVolume.Mute = !d.AudioEndpointVolume.Mute; } catch (Exception ex) { Logger.Error("Mute failed", ex); } }

    public float GetPeak()
    {
        try { var d = _dev; return d == null ? -1f : d.AudioMeterInformation.MasterPeakValue; }
        catch { return -1f; }
    }

    // ---- IMMNotificationClient (callbacks arrive on COM threads: do real work on the thread pool) ----
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (_disposed || flow != DataFlow.Render || role != Role.Multimedia) return;
        Task.Run(() =>
        {
            Attach();
            if ((DateTime.UtcNow - _startedUtc).TotalSeconds > 3)
                _ctx.Bus.Publish(new DeviceChanged(_deviceName, "default"));
        });
    }

    public void OnDeviceStateChanged(string deviceId, DeviceState newState)
    {
        if (_disposed || (DateTime.UtcNow - _startedUtc).TotalSeconds < 3) return;
        Task.Run(() =>
        {
            try
            {
                using var d = _enum!.GetDevice(deviceId);
                if (d.DataFlow != DataFlow.Render) return;
                if (newState == DeviceState.Active) _ctx.Bus.Publish(new DeviceChanged(d.FriendlyName, "connected", DeviceCards.LooksLikeHeadphones(d.FriendlyName, FormFactor(d))));
                else if (newState is DeviceState.Unplugged or DeviceState.NotPresent)
                    _ctx.Bus.Publish(new DeviceChanged(d.FriendlyName, "disconnected"));
            }
            catch { /* device vanished between callback and lookup */ }
        });
    }

    /// <summary>Windows' endpoint form factor (3 = headphones, 5 = headset); -1 when not available.</summary>
    private static int FormFactor(MMDevice d)
    {
        try
        {
            var v = d.Properties[PropertyKeys.PKEY_AudioEndpoint_FormFactor]?.Value;
            return v is uint u ? (int)u : v is int i ? i : -1;
        }
        catch { return -1; }
    }

    public void OnDeviceAdded(string pwstrDeviceId) { }
    public void OnDeviceRemoved(string deviceId) { }
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    public void Dispose()
    {
        _disposed = true;
        try { _enum?.UnregisterEndpointNotificationCallback(this); } catch { }
        lock (_lock) Detach();
        _enum?.Dispose();
    }
}
