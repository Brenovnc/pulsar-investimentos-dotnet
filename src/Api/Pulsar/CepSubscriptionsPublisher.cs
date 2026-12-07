using System.Buffers;
using Api.Data;
using DotPulsar.Abstractions;
using DotPulsar.Extensions;
using Shared;
using Shared.Contracts;

namespace Api.Pulsar;

/// <summary>Writes the compacted cep-subscriptions topic: key = subscription id, value = pattern, empty value = removal.</summary>
public interface ICepSubscriptionsPublisher
{
    Task PublishAsync(CepSubscriptionMessage subscription, CancellationToken ct);

    Task RemoveAsync(string subscriptionId, CancellationToken ct);
}

public sealed class PulsarCepSubscriptionsPublisher(IPulsarClient client) : ICepSubscriptionsPublisher, IAsyncDisposable
{
    private readonly IProducer<ReadOnlySequence<byte>> _producer = client.NewProducer().Topic(Topics.CepSubscriptions).Create();

    public async Task PublishAsync(CepSubscriptionMessage subscription, CancellationToken ct) =>
        await _producer.NewMessage().Key(subscription.SubscriptionId.ToString()).Send(MessageJson.Serialize(subscription), ct);

    public async Task RemoveAsync(string subscriptionId, CancellationToken ct) =>
        await _producer.NewMessage().Key(subscriptionId).Send(Array.Empty<byte>(), ct);

    public ValueTask DisposeAsync() => _producer.DisposeAsync();
}

public static class CepSubscriptionMessages
{
    public static CepSubscriptionMessage From(PatternSubscription s) =>
        new(s.Id, s.UserId, s.Asset, s.Pattern, s.Count, s.Pct, s.WindowSecs);
}
