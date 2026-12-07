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
/// Forwards every quote of raw-opportunities to the hub group of its asset (the users who monitor it). A reader that
/// starts at the newest message: an old quote has no value as a live price, and the screen starts from
/// GET /api/quotes/latest instead.
/// </summary>
public sealed class LivePriceRelay(IPulsarClient client, IHubContext<MarketHub> hub, RecentQuotes recent, ILogger<LivePriceRelay> logger)
    : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        PulsarLoop.RunAsync("Live price relay (raw-opportunities)", RelayAsync, logger, stoppingToken);

    private async Task RelayAsync(CancellationToken ct)
    {
        await using var reader = client.NewReader()
            .Topic(Topics.RawOpportunities)
            .StartMessageId(MessageId.Latest)
            .Create();

        await foreach (var message in reader.Messages(ct))
        {
            Quote? quote;
            try
            {
                quote = MessageJson.Deserialize<Quote>(message.Data);
            }
            catch (JsonException ex)
            {
                logger.LogWarning("Skipping unreadable quote {MessageId}: {Reason}", message.MessageId, ex.Message);
                continue;
            }
            if (quote is not { Asset.Length: > 0 }) continue;

            recent.Observe(quote);
            await hub.Clients.Group(MarketConnections.AssetGroup(quote.Asset)).SendAsync(MarketEvents.Price, quote, ct);
        }
    }
}
