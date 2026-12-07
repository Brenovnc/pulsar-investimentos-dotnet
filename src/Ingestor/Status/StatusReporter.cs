using System.Buffers;
using DotPulsar.Abstractions;
using DotPulsar.Extensions;
using Shared;
using Shared.Contracts;

namespace Ingestor.Status;

/// <summary>Publishes each asset's status on <c>system-status</c> (key = asset) when it changes and every minute.</summary>
public sealed class StatusReporter(IPulsarClient client, AssetStatusBoard board, TimeProvider time, ILogger<StatusReporter> logger)
    : BackgroundService
{
    public static readonly TimeSpan SnapshotInterval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var producer = client.NewProducer().Topic(Topics.SystemStatus).Create();
        try
        {
            await Task.WhenAll(PublishChangesAsync(producer, stoppingToken), PublishSnapshotsAsync(producer, stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task PublishChangesAsync(IProducer<ReadOnlySequence<byte>> producer, CancellationToken ct)
    {
        await foreach (var status in board.Changes.ReadAllAsync(ct))
        {
            if (status.Status == AssetStatuses.Failing)
                logger.LogWarning("{Asset} status: {Status} since {Since:O} ({Error})", status.Asset, status.Status, status.FailingSince, status.LastError);
            else
                logger.LogInformation("{Asset} status: {Status}", status.Asset, status.Status);
            await PublishAsync(producer, status, ct);
        }
    }

    private async Task PublishSnapshotsAsync(IProducer<ReadOnlySequence<byte>> producer, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(SnapshotInterval, time);
        while (await timer.WaitForNextTickAsync(ct))
            foreach (var status in board.Snapshot())
                await PublishAsync(producer, status, ct);
    }

    private async Task PublishAsync(IProducer<ReadOnlySequence<byte>> producer, SystemStatusMessage status, CancellationToken ct)
    {
        try
        {
            await producer.NewMessage().Key(status.Asset).Send(MessageJson.Serialize(status), ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Could not publish the status of {Asset}", status.Asset);
        }
    }
}
