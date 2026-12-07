using DotPulsar;
using DotPulsar.Abstractions;
using DotPulsar.Extensions;
using Ingestor.Polling;
using Shared;
using Shared.DesiredAssets;
using Shared.Pulsar;

namespace Ingestor;

/// <summary>
/// Rebuilds "subscription -> asset" from the compacted desired-assets topic (read from the start, so a restart
/// loses nothing), then keeps following it and keeps exactly one polling routine per wanted asset.
/// </summary>
public sealed class DesiredAssetsWorker(IPulsarClient client, AssetPollers pollers, ILogger<DesiredAssetsWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await FollowAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    // Running routines keep going; the state is rebuilt from scratch and reconciled again.
                    logger.LogError(ex, "Reading desired-assets failed; rebuilding the state in 5 s");
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        // AssetPollers is a singleton: the host disposes it (stopping the routines) on shutdown.
    }

    private async Task FollowAsync(CancellationToken ct)
    {
        var state = new DesiredAssetsState();
        var caughtUp = false;
        var read = 0;

        await using var reader = client.NewReader()
            .Topic(Topics.DesiredAssets)
            .StartMessageId(MessageId.Earliest)
            .ReadCompacted(true)
            .StateChangedHandler(OnStateChanged)
            .Create();

        await TopicReplay.FollowAsync(reader,
            message =>
            {
                read++;
                bool changed;
                try
                {
                    changed = state.Apply(message.Key, message.Data);
                }
                catch (FormatException ex)
                {
                    logger.LogWarning("Skipping desired-assets message {MessageId}: {Reason}", message.MessageId, ex.Message);
                    return;
                }
                // During the replay routines wait for the final state, so removed subscriptions never start one.
                if (caughtUp && changed) pollers.Reconcile(state.Assets);
            },
            () =>
            {
                caughtUp = true;
                logger.LogInformation(
                    "Desired assets rebuilt from {Messages} messages: {Subscriptions} subscriptions, assets [{Assets}]",
                    read, state.AssetBySubscription.Count, string.Join(", ", state.Assets.Order()));
                pollers.Reconcile(state.Assets);
            },
            ct);
    }

    private void OnStateChanged(ReaderStateChanged change)
    {
        if (change.ReaderState == ReaderState.Connected)
        {
            logger.LogInformation("Ingestor connected to Pulsar (desired-assets reader)");
            HealthFile.MarkHealthy();
        }
        else
        {
            logger.LogWarning("desired-assets reader state: {State}", change.ReaderState);
            HealthFile.MarkUnhealthy();
        }
    }
}
