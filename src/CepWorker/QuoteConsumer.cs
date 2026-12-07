using System.Text.Json;
using CepWorker.Patterns;
using DotPulsar;
using DotPulsar.Abstractions;
using DotPulsar.Extensions;
using Shared;
using Shared.Contracts;
using Shared.Pulsar;

namespace CepWorker;

/// <summary>
/// Consumes raw-opportunities with a Key_Shared subscription (key = asset): every quote of an asset reaches the same
/// instance, in order, so several cep-worker instances can run side by side. Fired patterns go to alerts-cep.
/// </summary>
public sealed class QuoteConsumer(IPulsarClient client, CepSubscriptionsFollower subscriptions, ILogger<QuoteConsumer> logger)
    : BackgroundService
{
    public const string SubscriptionName = "cep-worker";

    // Lives as long as the process; a reconnection keeps the history.
    private readonly PatternEngine _engine = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Without the subscriptions a quote could not be evaluated (and would be acknowledged anyway).
            await subscriptions.WaitReadyAsync(stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await ConsumeAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    // Unacknowledged quotes are delivered again to the new consumer.
                    logger.LogError(ex, "Consuming raw-opportunities failed; reconnecting in 5 s");
                    HealthFile.MarkUnhealthy();
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task ConsumeAsync(CancellationToken ct)
    {
        await using var producer = client.NewProducer().Topic(Topics.AlertsCep).Create();
        await using var consumer = client.NewConsumer()
            .Topic(Topics.RawOpportunities)
            .SubscriptionName(SubscriptionName)
            .SubscriptionType(SubscriptionType.KeyShared)
            .InitialPosition(SubscriptionInitialPosition.Latest)
            .StateChangedHandler(OnStateChanged)
            .Create();

        await foreach (var message in consumer.Messages(ct))
        {
            if (ReadQuote(message) is { } quote)
            {
                foreach (var alert in _engine.Process(quote, subscriptions.ForAsset(quote.Asset)))
                {
                    // The producer waits for the broker if it is down; the quote is acknowledged only afterwards.
                    await producer.NewMessage().Key(alert.SubscriptionId.ToString()).Send(MessageJson.Serialize(alert), ct);
                    logger.LogInformation("CEP alert {AlertId}: {Pattern} on {Asset} at {Price} for subscription {SubscriptionId} (quote {QuoteId})",
                        alert.AlertId, alert.Pattern, alert.Asset, alert.Price, alert.SubscriptionId, alert.QuoteId);
                }
            }
            await consumer.Acknowledge(message, ct);
        }
    }

    private Quote? ReadQuote(IMessage<System.Buffers.ReadOnlySequence<byte>> message)
    {
        try
        {
            var quote = MessageJson.Deserialize<Quote>(message.Data);
            if (quote is { QuoteId.Length: > 0, Asset.Length: > 0 }) return quote;
            logger.LogWarning("Skipping incomplete quote {MessageId}", message.MessageId);
        }
        catch (JsonException ex)
        {
            logger.LogWarning("Skipping unreadable quote {MessageId}: {Reason}", message.MessageId, ex.Message);
        }
        return null;
    }

    private void OnStateChanged(ConsumerStateChanged change)
    {
        if (change.ConsumerState == ConsumerState.Active)
        {
            logger.LogInformation("cep-worker connected to Pulsar (Key_Shared subscription '{Subscription}' on raw-opportunities)", SubscriptionName);
            HealthFile.MarkHealthy();
        }
        else
        {
            logger.LogWarning("raw-opportunities consumer state: {State}", change.ConsumerState);
            HealthFile.MarkUnhealthy();
        }
    }
}
