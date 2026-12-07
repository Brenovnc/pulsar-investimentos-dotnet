using DotPulsar.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Notifier.Alerts;
using Shared;
using Shared.Contracts;

namespace Notifier.Tests;

/// <summary>The notifier's Pulsar subscription against a real broker.</summary>
[Collection("pulsar")]
public class AlertConsumerTests(PulsarFixture fx)
{
    [Fact]
    public async Task The_notifier_subscription_starts_at_the_end_of_the_topic_and_then_keeps_what_arrives_while_stopped()
    {
        var h = new NotifierHarness(fx.Postgres);
        var (userId, _, sub) = await h.NewUserAsync();
        CepAlert Alert(string quoteId) => new(Guid.NewGuid().ToString("N"), userId, sub, "PETR4", 37.1m, quoteId,
            DateTimeOffset.UtcNow, QuoteSources.Simulated, CepPatterns.ConsecutiveDrops, 3, null, null, [38m, 37.8m, 37.5m, 37.1m], null);
        var old = Alert("q-old");
        var live = Alert("q-live");
        var whileStopped = Alert("q-stopped");

        await using var producer = fx.Client.NewProducer().Topic(Topics.AlertsCep).Create();
        async Task Send(CepAlert a) => await producer.NewMessage().Key(a.SubscriptionId.ToString()).Send(MessageJson.Serialize(a));
        async Task<List<string>> Stored() => (await h.NotificationsOfAsync(userId)).Select(n => n.AlertId).ToList();

        // Already in the topic before the notifier ever subscribed: an old alert, no e-mail.
        await Send(old);

        using (var first = new AlertConsumer(fx.Client, h.Intake, NullLogger<AlertConsumer>.Instance))
        {
            await first.StartAsync(default);
            await Eventually.HoldsAsync(() => fx.HasSubscriptionAsync(Topics.AlertsCep, AlertConsumer.SubscriptionName), "the notifier subscription");
            await Send(live);
            // Messages are handled in order: had the old one been read, it would be stored before the live one.
            await Eventually.HoldsAsync(async () => (await Stored()).Count >= 1, "the live alert");
            await first.StopAsync(default);
        }

        // The subscription is durable: what arrives with the notifier stopped waits for it.
        await Send(whileStopped);
        using (var restarted = new AlertConsumer(fx.Client, h.Intake, NullLogger<AlertConsumer>.Instance))
        {
            await restarted.StartAsync(default);
            await Eventually.HoldsAsync(async () => (await Stored()).Count >= 2, "the alert sent while stopped");
            await restarted.StopAsync(default);
        }

        Assert.Equal([live.AlertId, whileStopped.AlertId], await Stored());
    }
}
