using System.Text.Json;
using DotPulsar;
using DotPulsar.Abstractions;
using DotPulsar.Extensions;
using Microsoft.AspNetCore.SignalR;
using Shared;
using Shared.Contracts;
using Shared.Pulsar;

namespace Api.Realtime;

/// <summary>
/// Follows system-status from the start of its short retention (the ingestor republishes every minute), keeps the
/// latest status per asset for connections that join later and forwards each newer one to the hub group of its asset.
/// Never to everyone: that would reveal which assets other users monitor.
/// </summary>
public sealed class SystemStatusRelay(
    IPulsarClient client, SystemStatusBoard board, IHubContext<MarketHub> hub, ILogger<SystemStatusRelay> logger)
    : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        PulsarLoop.RunAsync("System status relay (system-status)", RelayAsync, logger, stoppingToken);

    private async Task RelayAsync(CancellationToken ct)
    {
        await using var reader = client.NewReader()
            .Topic(Topics.SystemStatus)
            .StartMessageId(MessageId.Earliest)
            .Create();

        await foreach (var message in reader.Messages(ct))
        {
            SystemStatusMessage? status;
            try
            {
                status = MessageJson.Deserialize<SystemStatusMessage>(message.Data);
            }
            catch (JsonException ex)
            {
                logger.LogWarning("Skipping unreadable status {MessageId}: {Reason}", message.MessageId, ex.Message);
                continue;
            }
            if (status is not { Asset.Length: > 0, Status.Length: > 0 }) continue;

            // Replayed statuses are forwarded too: clients keep the newest per asset, so order is all that matters.
            if (board.Update(status))
                await hub.Clients.Group(MarketConnections.AssetGroup(status.Asset)).SendAsync(MarketEvents.SystemStatus, status, ct);
        }
    }
}
