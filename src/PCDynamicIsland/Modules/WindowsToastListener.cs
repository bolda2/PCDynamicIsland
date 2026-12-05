using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace PCDynamicIsland.Modules;

/// <summary>
/// EXPERIMENTAL. Mirrors Windows toast notifications via UserNotificationListener.
/// Windows grants this API reliably only to apps with package identity (MSIX); an unpackaged .exe may be
/// denied. If access is denied this module logs it and does nothing - it never fakes notifications.
/// </summary>
public sealed class WindowsToastListener : IIslandModule
{
    public string Name => "Windows toast listener (experimental)";
    private IslandContext _ctx = null!;
    private Timer? _timer;
    private readonly HashSet<uint> _seen = new();
    private int _busy, _starting;
    private UserNotificationListener? _listener;

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        ctx.Settings.Changed += Evaluate;
        Evaluate();
    }

    private void Evaluate()
    {
        if (_ctx.Settings.WindowsNotifications && _timer == null && Interlocked.Exchange(ref _starting, 1) == 0)
            _ = EnableAsync();
        else if (!_ctx.Settings.WindowsNotifications && _timer != null)
        {
            _timer.Dispose(); _timer = null; Interlocked.Exchange(ref _starting, 0);
        }
    }

    private async Task EnableAsync()
    {
        try
        {
            _listener = UserNotificationListener.Current;
            var access = await _listener.RequestAccessAsync();
            if (access != UserNotificationListenerAccessStatus.Allowed)
            {
                Logger.Info($"Toast listener access = {access}. Unpackaged apps usually need MSIX package identity; feature inactive.");
                Interlocked.Exchange(ref _starting, 0);
                return;
            }
            foreach (var n in await _listener.GetNotificationsAsync(NotificationKinds.Toast)) _seen.Add(n.Id);   // baseline
            _timer = new Timer(state => { _ = PollAsync(); }, null, 2000, 2000);
            Logger.Info("Toast listener active");
        }
        catch (Exception ex) { Logger.Error("Toast listener unavailable", ex); Interlocked.Exchange(ref _starting, 0); }
    }

    private async Task PollAsync()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var list = await _listener!.GetNotificationsAsync(NotificationKinds.Toast);
            foreach (var n in list)
            {
                if (!_seen.Add(n.Id)) continue;
                var binding = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric);
                var texts = binding?.GetTextElements().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).ToList() ?? new();
                string app = n.AppInfo?.DisplayInfo?.DisplayName ?? "Notification";
                string appId = "";
                try { appId = n.AppInfo?.AppUserModelId ?? ""; } catch { }
                if (appId.Length == 0) try { appId = n.AppInfo?.Id ?? ""; } catch { }
                if (appId.Length > 0 && _ctx.Settings.AppIconsInNotices) await AppIcons.EnsureAsync(appId, n.AppInfo);
                _ctx.Bus.Publish(new NotificationPosted(texts.Count > 0 ? texts[0] : app,
                    texts.Count > 1 ? string.Join(" ", texts.Skip(1)) : "", app, _ctx.Settings.NotificationSeconds, appId));
            }
            var live = list.Select(n => n.Id).ToHashSet();
            _seen.RemoveWhere(id => !live.Contains(id));
        }
        catch (Exception ex) { Logger.Error("Toast poll failed", ex); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    public void Dispose() { if (_ctx != null) _ctx.Settings.Changed -= Evaluate; _timer?.Dispose(); }
}
