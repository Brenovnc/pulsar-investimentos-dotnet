using Api.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Polly;
using Polly.Retry;
using Shared.Contracts;

namespace Api.Alerts;

/// <summary>Writes alerts consumed from Pulsar, once per alert id.</summary>
public sealed class AlertStore(IServiceScopeFactory scopes, ILogger<AlertStore> logger)
{
    // While Postgres is unreachable the consumer waits here, so the message stays unacknowledged.
    private readonly ResiliencePipeline _retry = new ResiliencePipelineBuilder()
        .AddRetry(new RetryStrategyOptions
        {
            // A non-transient Postgres error is a rejected row: retrying would block the topic forever.
            ShouldHandle = new PredicateBuilder().Handle<Exception>(e =>
                e is not OperationCanceledException and not PostgresException { IsTransient: false }),
            MaxRetryAttempts = int.MaxValue,
            Delay = TimeSpan.FromSeconds(1),
            MaxDelay = TimeSpan.FromSeconds(30),
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true,
            OnRetry = args =>
            {
                logger.LogWarning("Saving an alert failed ({Error}); attempt {Attempt} in {Delay}",
                    args.Outcome.Exception?.Message, args.AttemptNumber + 2, args.RetryDelay);
                return ValueTask.CompletedTask;
            },
        })
        .Build();

    /// <summary>
    /// Stores the alert and returns it, or null when there is nothing to deliver: the alert id was already stored
    /// (a redelivery), or the subscription no longer exists for that user (removed, or a stale Function).
    /// </summary>
    public async Task<Alert?> SaveAsync(Alert alert, CancellationToken ct)
    {
        try
        {
            return await _retry.ExecuteAsync(async t => await TrySaveAsync(alert, t), ct);
        }
        catch (PostgresException ex)
        {
            logger.LogError(ex, "Dropping alert {AlertId}: Postgres rejected it", alert.AlertId);
            return null;
        }
    }

    private async Task<Alert?> TrySaveAsync(Alert a, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var owned = a.Kind == AlertKinds.Price
            ? await db.PriceSubscriptions.AnyAsync(s => s.Id == a.SubscriptionId && s.UserId == a.UserId, ct)
            : await db.PatternSubscriptions.AnyAsync(s => s.Id == a.SubscriptionId && s.UserId == a.UserId, ct);
        if (!owned)
        {
            logger.LogInformation("Dropping alert {AlertId}: {Kind} subscription {SubscriptionId} of user {UserId} not found",
                a.AlertId, a.Kind, a.SubscriptionId, a.UserId);
            return null;
        }

        a.ReceivedAt = DateTimeOffset.UtcNow;
        // ON CONFLICT DO NOTHING: a repeated alert id is skipped atomically, without an error.
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Alerts" ("AlertId", "UserId", "SubscriptionId", "Kind", "Asset", "Price", "QuoteId",
                                  "QuoteTimestamp", "Source", "Details", "ReceivedAt")
            VALUES ({a.AlertId}, {a.UserId}, {a.SubscriptionId}, {a.Kind}, {a.Asset}, {a.Price}, {a.QuoteId},
                    {a.QuoteTimestamp.ToUniversalTime()}, {a.Source}, CAST({a.Details} AS jsonb), {a.ReceivedAt})
            ON CONFLICT ("AlertId") DO NOTHING
            """, ct);
        if (inserted == 0)
        {
            logger.LogInformation("Alert {AlertId} already stored; skipping the repeat", a.AlertId);
            return null;
        }
        return a;
    }
}
