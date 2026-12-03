using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

public sealed record HistoryItem(DateTime At, string Title, string Message, string Source);

/// <summary>Small in-memory log of the most recent notifications shown by the island (never written to disk).</summary>
public sealed class NotificationHistory
{
    private readonly List<HistoryItem> _items = new();   // oldest first
    private readonly object _gate = new();
    private readonly int _max;

    public NotificationHistory(int max = 20) { _max = Math.Max(1, max); }

    public int Count { get { lock (_gate) return _items.Count; } }

    public void Add(string title, string message, string source, DateTime? at = null)
    {
        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(message)) return;
        lock (_gate)
        {
            if (_items.Count > 0)
            {
                var last = _items[^1];
                if (last.Title == title && last.Message == message && last.Source == source) return;   // consecutive duplicate
            }
            _items.Add(new HistoryItem(at ?? DateTime.Now, title ?? "", message ?? "", source ?? ""));
            while (_items.Count > _max) _items.RemoveAt(0);
        }
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<HistoryItem> Recent(int n)
    {
        lock (_gate) return _items.AsEnumerable().Reverse().Take(Math.Max(0, n)).ToList();
    }

    public void Clear() { lock (_gate) _items.Clear(); }
}
