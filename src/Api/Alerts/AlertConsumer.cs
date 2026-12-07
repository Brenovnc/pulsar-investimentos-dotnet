using System.Buffers;
using System.Text.Json;
using Api.Data;
using Api.Realtime;
using DotPulsar;
using DotPulsar.Abstractions;
using DotPulsar.Extensions;
using Microsoft.AspNetCore.SignalR;
using Shared;
using Shared.Contracts;
using Shared.Pulsar;

namespace Api.Alerts;

/// <summary>
/// Consumes alerts-price and alerts-cep with the API's own durable subscription: stores each alert (once per alert id),
/// acknowledges it only after that, and pushes it over SignalR to its owner only. A redelivered alert is acknowledged
/// without a second push.
/// </summary>
public sealed class AlertConsumer(IPulsarClient client, AlertStore store, IHubContext<MarketHub> hub, ILogger<AlertConsumer> logger)
    : BackgroundService
{
    public const string SubscriptionName = "api";

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        PulsarLoop.RunAsync("alerts-price consumer", ct => ConsumeAsync(Topics.AlertsPrice, ReadPriceAlert, ct), logger, stoppingToken),
        PulsarLoop.RunAsync("alerts-cep consumer", ct => ConsumeAsync(Topics.AlertsCep, ReadCepAlert, ct), logger, stoppingToken));

    private async Task ConsumeAsync(string topic, Func<ReadOnlySequence<byte>, Alert?> read, CancellationToken ct)
    {
        var name = topic[(topic.LastIndexOf('/') + 1)..];
        await using var consumer = client.NewConsumer()
            .Topic(topic)
            .SubscriptionName(SubscriptionName)
            // One active consumer at a time; another API instance would wait as standby (see docs/REFERENCIA.md: one API instance).
            .SubscriptionType(SubscriptionType.Failover)
            // Durable and from the start: alerts sent while the API was down (within retention) are not lost.
            .InitialPosition(SubscriptionInitialPosition.Earliest)
            .StateChangedHandler(change => logger.LogInformation("{Topic} consumer: {State}", name, change.ConsumerState))
            .Create();

        await foreach (var message in consumer.Messages(ct))
        {
            Alert? alert = null;
            try
            {
                alert = read(message.Data);
                if (alert is null) logger.LogWarning("Skipping incomplete alert {MessageId} on {Topic}", message.MessageId, name);
            }
            catch (JsonException ex)
            {
                logger.LogWarning("Skipping unreadable alert {MessageId} on {Topic}: {Reason}", message.MessageId, name, ex.Message);
            }

            var saved = alert is null ? null : await store.SaveAsync(alert, ct);
            await consumer.Acknowledge(message, ct);

            if (saved is not null)
            {
                await hub.Clients.User(saved.UserId).SendAsync(MarketEvents.Alert, AlertResponse.From(saved), ct);
                logger.LogInformation("Alert {AlertId} ({Kind}, {Asset}) stored and sent to user {UserId}",
                    saved.AlertId, saved.Kind, saved.Asset, saved.UserId);
            }
        }
    }

    private static Alert? ReadPriceAlert(ReadOnlySequence<byte> data)
    {
        var a = MessageJson.Deserialize<PriceAlert>(data);
        if (a is null) return null;
        return Create(AlertKinds.Price, a.AlertId, a.UserId, a.SubscriptionId, a.Asset, a.Price, a.QuoteId, a.Timestamp, a.Source,
            new { rule = a.Rule, targetPrice = a.TargetPrice, previousPrice = a.PreviousPrice });
    }

    private static Alert? ReadCepAlert(ReadOnlySequence<byte> data)
    {
        var a = MessageJson.Deserialize<CepAlert>(data);
        if (a is null) return null;
        return Create(AlertKinds.Pattern, a.AlertId, a.UserId, a.SubscriptionId, a.Asset, a.Price, a.QuoteId, a.Timestamp, a.Source,
            new { pattern = a.Pattern, count = a.Count, pct = a.Pct, windowSecs = a.WindowSecs, prices = a.Prices, dropPct = a.DropPct });
    }

    // Fields are checked against the column sizes: a row Postgres would reject is dropped here, with a clear log line.
    private static Alert? Create(string kind, string? alertId, string? userId, Guid subscriptionId, string? asset, decimal price,
        string? quoteId, DateTimeOffset timestamp, string? source, object details)
    {
        if (alertId is not { Length: > 0 and <= 64 } || userId is not { Length: > 0 } || subscriptionId == Guid.Empty
            || asset is not { Length: > 0 and <= 12 } || quoteId is not { Length: > 0 and <= 64 } || source is not { Length: <= 20 })
            return null;

        return new Alert
        {
            AlertId = alertId,
            UserId = userId,
            SubscriptionId = subscriptionId,
            Kind = kind,
            Asset = asset,
            Price = price,
            QuoteId = quoteId,
            QuoteTimestamp = timestamp,
            Source = source,
            Details = JsonSerializer.Serialize(details),
        };
    }
}
