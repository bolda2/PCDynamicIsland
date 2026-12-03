using System;
using System.Collections.Generic;

namespace PCDynamicIsland.Core;

/// <summary>Minimal thread-safe publish/subscribe bus. Handlers run on the publisher's thread.</summary>
public sealed class EventBus
{
    private readonly object _gate = new();
    private readonly Dictionary<Type, List<Delegate>> _handlers = new();

    public IDisposable Subscribe<T>(Action<T> handler)
    {
        lock (_gate)
        {
            if (!_handlers.TryGetValue(typeof(T), out var list))
                _handlers[typeof(T)] = list = new List<Delegate>();
            list.Add(handler);
        }
        return new Sub(() => { lock (_gate) { if (_handlers.TryGetValue(typeof(T), out var l)) l.Remove(handler); } });
    }

    public void Publish<T>(T evt)
    {
        Delegate[] snapshot;
        lock (_gate)
        {
            if (!_handlers.TryGetValue(typeof(T), out var list) || list.Count == 0) return;
            snapshot = list.ToArray();
        }
        foreach (var d in snapshot)
        {
            try { ((Action<T>)d)(evt); }
            catch (Exception ex) { Logger.Error($"EventBus handler for {typeof(T).Name} failed", ex); }
        }
    }

    private sealed class Sub : IDisposable
    {
        private Action? _dispose;
        public Sub(Action dispose) => _dispose = dispose;
        public void Dispose() { _dispose?.Invoke(); _dispose = null; }
    }
}
