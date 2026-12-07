using Microsoft.Extensions.Options;
using Polly;
using Polly.Retry;
using Shared;

namespace Api.Pulsar;

/// <summary>
/// Applies the topic policies once the broker answers (idempotent: the same values on every start), then reconciles
/// desired-assets, cep-subscriptions and the price Functions with Postgres right away and periodically. Runs in the
/// background: the API serves requests even while Pulsar is still starting.
/// </summary>
public sealed class PulsarStartup(
    PulsarAdminClient admin,
    DesiredAssetsReconciler desiredAssets,
    CepSubscriptionsReconciler cepSubscriptions,
    PriceFunctionsReconciler priceFunctions,
    IOptions<TopicSettings> settings,
    ILogger<PulsarStartup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var retry = new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<Exception>(e => e is not OperationCanceledException),
                MaxRetryAttempts = int.MaxValue,
                Delay = TimeSpan.FromSeconds(2),
                MaxDelay = TimeSpan.FromSeconds(30),
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                OnRetry = args =>
                {
                    logger.LogWarning("Pulsar setup attempt {Attempt} failed ({Error}); retrying in {Delay}",
                        args.AttemptNumber + 1, args.Outcome.Exception?.Message, args.RetryDelay);
                    return ValueTask.CompletedTask;
                },
            })
            .Build();

        try
        {
            await retry.ExecuteAsync(ConfigureTopicsAsync, stoppingToken);

            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(settings.Value.ReconcileIntervalMinutes));
            do
            {
                await retry.ExecuteAsync(async ct => await desiredAssets.ReconcileAsync(ct), stoppingToken);
                await retry.ExecuteAsync(async ct => await cepSubscriptions.ReconcileAsync(ct), stoppingToken);
                await retry.ExecuteAsync(async ct => await priceFunctions.ReconcileAsync(ct), stoppingToken);
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async ValueTask ConfigureTopicsAsync(CancellationToken ct)
    {
        var s = settings.Value;

        // Compacted topics are the durable state of the workers. Their readers are non-durable, so without unlimited
        // retention the broker could trim messages before compaction keeps the latest one per key.
        foreach (var topic in new[] { Topics.DesiredAssets, Topics.CepSubscriptions })
        {
            await EnsureAsync(topic, ct);
            await admin.SetRetentionAsync(topic, -1, -1, ct);
            await admin.SetCompactionThresholdAsync(topic, s.CompactionThresholdBytes, ct);
            Log(topic, $"compacted at {s.CompactionThresholdBytes} bytes, unlimited retention");
        }

        // Short-lived: stale quotes and statuses are useless. The TTL also drops what a stopped consumer left behind.
        foreach (var (topic, minutes) in new[]
                 {
                     (Topics.RawOpportunities, s.RawOpportunitiesRetentionMinutes),
                     (Topics.SystemStatus, s.SystemStatusRetentionMinutes),
                     (Topics.FunctionLogs, s.FunctionLogsRetentionMinutes),
                 })
        {
            await EnsureAsync(topic, ct);
            await admin.SetRetentionAsync(topic, minutes, -1, ct);
            await admin.SetMessageTtlAsync(topic, minutes * 60, ct);
            Log(topic, $"retention and TTL {minutes} min");
        }

        // raw-opportunities is also the "last quote per asset" store: compaction keeps the newest quote of each key for
        // the readers that replay it at startup (ReadCompacted). Subscriptions (Functions, cep-worker) still get every quote.
        await admin.SetCompactionThresholdAsync(Topics.RawOpportunities, s.RawOpportunitiesCompactionThresholdBytes, ct);
        Log(Topics.RawOpportunities, $"compacted at {s.RawOpportunitiesCompactionThresholdBytes} bytes");

        foreach (var topic in new[] { Topics.AlertsPrice, Topics.AlertsCep })
        {
            await EnsureAsync(topic, ct);
            await admin.SetRetentionAsync(topic, s.AlertsRetentionMinutes, -1, ct);
            Log(topic, $"retention {s.AlertsRetentionMinutes} min");
        }
    }

    // Also keeps the topic (and its policies) when it has no producer or subscription for a while.
    private async Task EnsureAsync(string topic, CancellationToken ct)
    {
        await admin.EnsureTopicAsync(topic, ct);
        await admin.DisableInactiveDeletionAsync(topic, ct);
    }

    private void Log(string topic, string policy) =>
        logger.LogInformation("Topic {Topic}: {Policy}", topic[(topic.LastIndexOf('/') + 1)..], policy);
}
