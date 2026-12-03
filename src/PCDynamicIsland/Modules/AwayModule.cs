using System;
using System.Threading;
using Microsoft.Win32;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>You left (locked the screen or stepped away) or came back after <paramref name="Duration"/>.</summary>
public sealed record AwayChanged(bool Away, TimeSpan Duration);

/// <summary>Notices when you step away from the PC (screen locked, or no input for a few minutes) and when you're back.</summary>
public sealed class AwayModule : IIslandModule
{
    public string Name => "Away mode";
    private IslandContext _ctx = null!;
    private Timer? _timer;
    private readonly AwayTracker _tracker = new();
    private readonly object _gate = new();
    private volatile bool _locked;

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        ctx.Dispatcher.Invoke(() => SystemEvents.SessionSwitch += OnSwitch);   // needs the UI thread's message loop
        _timer = new Timer(_ => Check(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    private void OnSwitch(object? s, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect) _locked = true;
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect) _locked = false;
        Check();
    }

    private void Check()
    {
        if (!_ctx.Settings.AwayDigest) return;
        try
        {
            (AwayChange Change, TimeSpan Duration) r;
            lock (_gate) r = _tracker.Update(NativeMethods.IdleSeconds(), _locked, DateTime.UtcNow, _ctx.Settings.AwayMinutes);
            if (r.Change == AwayChange.Left) _ctx.Bus.Publish(new AwayChanged(true, TimeSpan.Zero));
            else if (r.Change == AwayChange.Back) _ctx.Bus.Publish(new AwayChanged(false, r.Duration));
        }
        catch (Exception ex) { Logger.Error("Away check failed", ex); }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        try { _ctx?.Dispatcher.Invoke(() => SystemEvents.SessionSwitch -= OnSwitch); } catch { }
    }
}
