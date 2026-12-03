using PCDynamicIsland.Views;

namespace PCDynamicIsland.Core;

/// <summary>What SmartExpansionManager needs from the island window (also lets the logic be unit-tested with a fake).</summary>
public interface IIslandPresenter
{
    IslandMode Mode { get; }
    void Present(IslandRequest r);
    void PresentMedia();
    void Collapse();
}
