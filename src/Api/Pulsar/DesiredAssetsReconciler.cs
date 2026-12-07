using Api.Data;
using DotPulsar;
using DotPulsar.Abstractions;
using DotPulsar.Extensions;
using Microsoft.EntityFrameworkCore;
using Shared;
using Shared.DesiredAssets;
using Shared.Pulsar;

namespace Api.Pulsar;

/// <summary>
/// Makes desired-assets match Postgres (the source of truth): publishes subscriptions the topic lacks and tombstones
/// the ones that no longer exist. Covers publishes lost while the broker was down and data from before this topic.
/// </summary>
public sealed class DesiredAssetsReconciler(
    IPulsarClient client,
    IServiceScopeFactory scopes,
    IDesiredAssetsPublisher publisher,
    ILogger<DesiredAssetsReconciler> logger)
{
    public async Task ReconcileAsync(CancellationToken ct)
    {
        // Topic first, database second. The endpoints commit before publishing, so with this order a concurrent
        // request can only cause a harmless duplicate publish, never a wrong tombstone.
        var topic = new DesiredAssetsState();
        await using (var reader = client.NewReader()
                         .Topic(Topics.DesiredAssets)
                         .StartMessageId(MessageId.Earliest)
                         .ReadCompacted(true)
                         .Create())
        {
            await TopicReplay.ReadToEndAsync(reader, message =>
            {
                try { topic.Apply(message.Key, message.Data); }
                catch (FormatException ex) { logger.LogWarning("Ignoring desired-assets message: {Reason}", ex.Message); }
            }, ct);
        }

        Dictionary<string, string> wanted;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var price = await db.PriceSubscriptions.AsNoTracking().Select(s => new { s.Id, s.Asset }).ToListAsync(ct);
            var pattern = await db.PatternSubscriptions.AsNoTracking().Select(s => new { s.Id, s.Asset }).ToListAsync(ct);
            wanted = price.Concat(pattern).ToDictionary(s => s.Id.ToString(), s => s.Asset);
        }

        var published = 0;
        foreach (var (id, asset) in wanted)
        {
            if (topic.AssetBySubscription.TryGetValue(id, out var current) && current == asset) continue;
            await publisher.PublishAsync(id, asset, ct);
            published++;
        }

        var removed = 0;
        foreach (var id in topic.AssetBySubscription.Keys.Where(id => !wanted.ContainsKey(id)).ToList())
        {
            await publisher.RemoveAsync(id, ct);
            removed++;
        }

        if (published + removed > 0)
            logger.LogInformation("desired-assets reconciled with Postgres: {Published} published, {Removed} removed", published, removed);
        else
            logger.LogInformation("desired-assets matches Postgres ({Count} subscriptions)", wanted.Count);
    }
}
