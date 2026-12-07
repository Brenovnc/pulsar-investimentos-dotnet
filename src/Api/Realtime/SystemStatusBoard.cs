using System.Collections.Concurrent;
using Shared.Contracts;

namespace Api.Realtime;

/// <summary>Latest price-source status per asset, sent to each connection when it joins the asset's group.</summary>
public sealed class SystemStatusBoard
{
    private readonly ConcurrentDictionary<string, SystemStatusMessage> _byAsset = new();

    /// <summary>Keeps the newest status of the asset; false when <paramref name="status"/> is older than the one kept.</summary>
    public bool Update(SystemStatusMessage status)
    {
        var kept = _byAsset.AddOrUpdate(status.Asset, status,
            (_, current) => status.Timestamp >= current.Timestamp ? status : current);
        return ReferenceEquals(kept, status);
    }

    /// <summary>Status of the asset, or null if unknown or no longer polled (a stopped asset is kept only to ignore older messages).</summary>
    public SystemStatusMessage? Current(string asset) =>
        _byAsset.TryGetValue(asset, out var status) && status.Status != AssetStatuses.Stopped ? status : null;
}
