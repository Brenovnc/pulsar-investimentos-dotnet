using Api.Data;
using DotPulsar;
using DotPulsar.Abstractions;
using DotPulsar.Extensions;
using Microsoft.EntityFrameworkCore;
using Shared;
using Shared.CepSubscriptions;
using Shared.Pulsar;

namespace Api.Pulsar;

/// <summary>
/// Makes cep-subscriptions match the pattern subscriptions in Postgres: publishes missing or changed ones and
/// tombstones the ones that no longer exist (same approach as <see cref="DesiredAssetsReconciler"/>).
/// </summary>
public sealed class CepSubscriptionsReconciler(
    IPulsarClient client,
    IServiceScopeFactory scopes,
    ICepSubscriptionsPublisher publisher,
    ILogger<CepSubscriptionsReconciler> logger)
{
    public async Task ReconcileAsync(CancellationToken ct)
    {
        // Topic first, database second (see DesiredAssetsReconciler).
        var topic = new CepSubscriptionsState();
        await using (var reader = client.NewReader()
                         .Topic(Topics.CepSubscriptions)
                         .StartMessageId(MessageId.Earliest)
                         .ReadCompacted(true)
                         .Create())
        {
            await TopicReplay.ReadToEndAsync(reader, message =>
            {
                try { topic.Apply(message.Key, message.Data); }
                catch (FormatException ex) { logger.LogWarning("Ignoring cep-subscriptions message: {Reason}", ex.Message); }
            }, ct);
        }

        List<PatternSubscription> wanted;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            wanted = await db.PatternSubscriptions.AsNoTracking().ToListAsync(ct);
        }

        var published = 0;
        foreach (var message in wanted.Select(CepSubscriptionMessages.From))
        {
            if (topic.Subscriptions.TryGetValue(message.SubscriptionId.ToString(), out var current) && current == message) continue;
            await publisher.PublishAsync(message, ct);
            published++;
        }

        var wantedIds = wanted.Select(s => s.Id.ToString()).ToHashSet();
        var removed = 0;
        foreach (var id in topic.Subscriptions.Keys.Where(id => !wantedIds.Contains(id)).ToList())
        {
            await publisher.RemoveAsync(id, ct);
            removed++;
        }

        if (published + removed > 0)
            logger.LogInformation("cep-subscriptions reconciled with Postgres: {Published} published, {Removed} removed", published, removed);
        else
            logger.LogInformation("cep-subscriptions matches Postgres ({Count} subscriptions)", wanted.Count);
    }
}
