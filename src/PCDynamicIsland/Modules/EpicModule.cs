using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>This week's free games on the Epic Games Store (announced once per new set).</summary>
public sealed record EpicFreeChanged(System.Collections.Generic.IReadOnlyList<EpicGame> Now, System.Collections.Generic.IReadOnlyList<EpicGame> Next);

/// <summary>
/// Epic gives a game away every week (new ones on Thursdays, 6 PM in Egypt). This reads Epic's public free-games list a minute after
/// the island starts and then every six hours, and says so once when the free games change. No account, nothing claimed for you.
/// </summary>
public sealed class EpicModule : IIslandModule
{
    public string Name => "Epic free games";
    private const string Feed = "https://store-site-backend-static-ipv4.ak.epicgames.com/freeGamesPromotions?locale=en-US&country=EG&allowCountries=EG";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private IslandContext _ctx = null!;
    private Timer? _timer;
    private int _busy;

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        _timer = new Timer(_ => _ = CheckAsync(), null, TimeSpan.FromSeconds(60), TimeSpan.FromHours(6));
    }

    private async Task CheckAsync()
    {
        if (!_ctx.Settings.EpicFreeGames || Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var (now, next) = EpicFree.Parse(await Http.GetStringAsync(Feed), DateTime.UtcNow);
            if (now.Count == 0) return;
            string key = EpicFree.Key(now);
            if (key == _ctx.Settings.EpicFreeSeen) return;
            Logger.Info("Epic free games: " + key);
            _ctx.Dispatcher.Invoke(() => { _ctx.Settings.EpicFreeSeen = key; _ctx.Settings.Commit(); });
            _ctx.Bus.Publish(new EpicFreeChanged(now, next));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { Logger.Info("Epic free games: unreachable"); }
        catch (Exception ex) { Logger.Error("Epic free games failed", ex); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    public void Dispose() => _timer?.Dispose();
}
