using System.Buffers;
using System.Text.Json;
using DotPulsar;
using DotPulsar.Abstractions;
using DotPulsar.Extensions;
using Notifier.Notifications;
using Shared;
using Shared.Contracts;
using Shared.Pulsar;

namespace Notifier.Alerts;

/// <summary>
/// Consumes alerts-price and alerts-cep with the notifier's own durable subscription (independent of the API's, which
/// starts from the beginning to fill the history) and
/// hands each alert to <see cref="NotificationIntake"/>. A message is acknowledged only after its notification is
/// stored (or deliberately skipped), so an alert is not lost while Postgres is down.
/// </summary>
public sealed class AlertConsumer(IPulsarClient client, NotificationIntake intake, ILogger<AlertConsumer> logger) : BackgroundService
{
    public const string SubscriptionName = "notifier";

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        PulsarLoop.RunAsync("alerts-price consumer",
            ct => ConsumeAsync(Topics.AlertsPrice, data => IncomingAlert.From(MessageJson.Deserialize<PriceAlert>(data)), ct), logger, stoppingToken),
        PulsarLoop.RunAsync("alerts-cep consumer",
            ct => ConsumeAsync(Topics.AlertsCep, data => IncomingAlert.From(MessageJson.Deserialize<CepAlert>(data)), ct), logger, stoppingToken));

    private async Task ConsumeAsync(string topic, Func<ReadOnlySequence<byte>, IncomingAlert?> read, CancellationToken ct)
    {
        var name = topic[(topic.LastIndexOf('/') + 1)..];
        await using var consumer = client.NewConsumer()
            .Topic(topic)
            .SubscriptionName(SubscriptionName)
            // One active consumer; another notifier instance waits as standby.
            .SubscriptionType(SubscriptionType.Failover)
            // Latest only applies when the subscription is first created, so the first start does not e-mail the
            // topic's old alerts. Being durable, it then keeps what arrives while the notifier is stopped.
            .InitialPosition(SubscriptionInitialPosition.Latest)
            .StateChangedHandler(change => OnStateChanged(name, change))
            .Create();

        await foreach (var message in consumer.Messages(ct))
        {
            IncomingAlert? alert = null;
            try
            {
                alert = read(message.Data);
                if (alert is null) logger.LogWarning("Skipping incomplete alert {MessageId} on {Topic}", message.MessageId, name);
            }
            catch (JsonException ex)
            {
                logger.LogWarning("Skipping unreadable alert {MessageId} on {Topic}: {Reason}", message.MessageId, name, ex.Message);
            }

            if (alert is not null) await intake.AcceptAsync(alert, ct);
            await consumer.Acknowledge(message, ct);
        }
    }

    private void OnStateChanged(string topic, ConsumerStateChanged change)
    {
        // Inactive = standby behind another notifier instance: still a healthy process.
        if (change.ConsumerState is ConsumerState.Active or ConsumerState.Inactive)
        {
            logger.LogInformation("Notifier connected to Pulsar ({Topic}, subscription '{Subscription}': {State})",
                topic, SubscriptionName, change.ConsumerState);
            HealthFile.MarkHealthy();
        }
        else
        {
            logger.LogWarning("{Topic} consumer state: {State}", topic, change.ConsumerState);
            HealthFile.MarkUnhealthy();
        }
    }
}
