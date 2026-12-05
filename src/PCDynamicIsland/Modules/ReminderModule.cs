using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Quick reminders ("10m stretch", "14:30 stand-up"). Added via Settings, the tray-free CLI
/// (PCDynamicIsland.exe --remind 10m "stretch") or the ReminderRequested event. When one is due it is shown as an
/// island notification (NotificationPosted, source "reminder"). Reminders are stored in reminders.json next to settings.json.
/// </summary>
public sealed class ReminderModule : IIslandModule
{
    public string Name => "Reminders";
    private IslandContext _ctx = null!;
    private ReminderStore _store = null!;
    private Timer? _timer;
    private IDisposable? _sub;

    public IReadOnlyList<ReminderItem> Pending => _store.Items;

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        _store = new ReminderStore(Path.Combine(Logger.Dir, "reminders.json"));
        _sub = ctx.Bus.Subscribe<ReminderRequested>(r => Add(r.Input));
        _timer = new Timer(_ => Tick(), null, 1500, 1000);
    }

    /// <summary>Parses and schedules a reminder; shows a confirmation (or an error) notification. Returns true on success.</summary>
    public bool Add(string input)
    {
        if (!ReminderParser.TryParse(input, DateTime.Now, out var item) || item == null)
        {
            _ctx.Bus.Publish(new NotificationPosted("Couldn't set reminder", "Try: 10m stretch  \u00B7  1h30m call mum  \u00B7  14:30 stand-up", "reminder", 5));
            return false;
        }
        _store.Add(item);
        _ctx.Bus.Publish(new NotificationPosted("Reminder set", $"{item.Text} \u00B7 {Formatters.Time(item.Due)}", "reminder-set", 3));
        return true;
    }

    /// <summary>Schedules an already-known time (e.g. 15 minutes before an appointment found in a message).</summary>
    public void AddItem(ReminderItem item)
    {
        if (item.Due <= DateTime.Now) return;
        _store.Add(item);
        _ctx.Bus.Publish(new NotificationPosted("Reminder set", $"{item.Text} \u00B7 {Formatters.DayTime(item.Due)}", "reminder-set", 3));
    }

    private void Tick()
    {
        try
        {
            var now = DateTime.Now;
            foreach (var r in _store.TakeDue(now))
            {
                bool late = (now - r.Due).TotalMinutes >= 2;
                _ctx.Bus.Publish(new NotificationPosted("Reminder", late ? $"{r.Text} (was due {Formatters.Time(r.Due)})" : r.Text, "reminder", 10));
            }
        }
        catch (Exception ex) { Logger.Error("Reminder tick failed", ex); }
    }

    public void Dispose() { _timer?.Dispose(); _timer = null; _sub?.Dispose(); }
}
