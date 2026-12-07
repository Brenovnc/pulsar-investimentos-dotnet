using Api.Data;
using Api.Subscriptions;
using Microsoft.AspNetCore.SignalR;

namespace Api.Realtime;

/// <summary>
/// Keeps each hub connection in the groups of the assets its user monitors. SignalR cannot list a user's connections,
/// so they are tracked here, which lets a subscription change move all of them at once.
/// </summary>
public sealed class MarketConnections(IHubContext<MarketHub> hub, IServiceScopeFactory scopes, SystemStatusBoard statuses)
{
    private sealed record Connection(string UserId, HashSet<string> Assets);

    private readonly Dictionary<string, Connection> _byId = new();
    // One lock for everything, held while the user's assets are read: a connection and a subscription change of the
    // same user cannot interleave and leave the groups out of date. Fine for the traffic of this app.
    private readonly SemaphoreSlim _lock = new(1, 1);

    public static string AssetGroup(string asset) => "asset:" + asset;

    /// <summary>Registers a new connection and joins it to its user's asset groups; returns those assets.</summary>
    public async Task<IReadOnlyList<string>> AddAsync(string connectionId, string userId, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var connection = new Connection(userId, []);
            _byId[connectionId] = connection;
            var assets = await LoadAssetsAsync(userId, ct);
            await SyncAsync(connectionId, connection, assets, ct);
            return assets;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>SignalR already drops a closed connection from its groups; this only forgets it.</summary>
    public async Task RemoveAsync(string connectionId)
    {
        await _lock.WaitAsync();
        try { _byId.Remove(connectionId); }
        finally { _lock.Release(); }
    }

    /// <summary>Call after the user's subscriptions changed: joins new asset groups and leaves the ones no longer monitored.</summary>
    public async Task SyncUserAsync(string userId, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var mine = _byId.Where(c => c.Value.UserId == userId).ToList();
            if (mine.Count == 0) return;
            var assets = await LoadAssetsAsync(userId, ct);
            foreach (var (id, connection) in mine) await SyncAsync(id, connection, assets, ct);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<List<string>> LoadAssetsAsync(string userId, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        return await MonitoredAssets.ForUserAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), userId, ct);
    }

    private async Task SyncAsync(string connectionId, Connection connection, List<string> assets, CancellationToken ct)
    {
        foreach (var asset in assets.Where(a => !connection.Assets.Contains(a)))
        {
            await hub.Groups.AddToGroupAsync(connectionId, AssetGroup(asset), ct);
            connection.Assets.Add(asset);
            // The group only gets status changes from now on; the current one comes here (the ingestor republishes
            // only once a minute).
            if (statuses.Current(asset) is { } status)
                await hub.Clients.Client(connectionId).SendAsync(MarketEvents.SystemStatus, status, ct);
        }
        foreach (var asset in connection.Assets.Where(a => !assets.Contains(a)).ToList())
        {
            await hub.Groups.RemoveFromGroupAsync(connectionId, AssetGroup(asset), ct);
            connection.Assets.Remove(asset);
        }
    }
}
