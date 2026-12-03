using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>Pending reminders, persisted to a small JSON file so they survive a restart.</summary>
public sealed class ReminderStore
{
    private readonly string _path;
    private readonly List<ReminderItem> _items = new();
    private readonly object _gate = new();
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public ReminderStore(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
                _items.AddRange(JsonSerializer.Deserialize<List<ReminderItem>>(File.ReadAllText(path)) ?? new List<ReminderItem>());
        }
        catch (Exception ex) { Logger.Error("Failed to load reminders", ex); }
    }

    public IReadOnlyList<ReminderItem> Items { get { lock (_gate) return _items.OrderBy(i => i.Due).ToList(); } }

    public void Add(ReminderItem item) { lock (_gate) { _items.Add(item); Save(); } }

    public bool Remove(ReminderItem item) { lock (_gate) { bool r = _items.Remove(item); if (r) Save(); return r; } }

    /// <summary>Removes and returns every reminder that is due at <paramref name="now"/> (oldest first).</summary>
    public List<ReminderItem> TakeDue(DateTime now)
    {
        lock (_gate)
        {
            var due = _items.Where(i => i.Due <= now).OrderBy(i => i.Due).ToList();
            if (due.Count == 0) return due;
            _items.RemoveAll(i => i.Due <= now);
            Save();
            return due;
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_items, Json));
            File.Move(tmp, _path, true);
        }
        catch (Exception ex) { Logger.Error("Failed to save reminders", ex); }
    }
}
