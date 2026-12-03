using System;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace PCDynamicIsland.Core;

public sealed record IslandContext(EventBus Bus, AppSettings Settings, Dispatcher Dispatcher);

/// <summary>Contract for every integration. Modules publish events on the bus; they never touch UI directly.</summary>
public interface IIslandModule : IDisposable
{
    string Name { get; }
    void Start(IslandContext context);
}

public interface IMediaControl
{
    Task PlayPauseAsync();
    Task NextAsync();
    Task PreviousAsync();
    Task SeekAsync(TimeSpan position);
}
