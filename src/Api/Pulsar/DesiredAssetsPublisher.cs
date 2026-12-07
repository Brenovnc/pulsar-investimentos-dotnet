using System.Buffers;
using DotPulsar.Abstractions;
using DotPulsar.Extensions;
using Shared;
using Shared.Contracts;

namespace Api.Pulsar;

/// <summary>Writes the compacted desired-assets topic: key = subscription id, value = asset, empty value = removal.</summary>
public interface IDesiredAssetsPublisher
{
    Task PublishAsync(string subscriptionId, string asset, CancellationToken ct);

    Task RemoveAsync(string subscriptionId, CancellationToken ct);
}

public sealed class PulsarDesiredAssetsPublisher(IPulsarClient client) : IDesiredAssetsPublisher, IAsyncDisposable
{
    private readonly IProducer<ReadOnlySequence<byte>> _producer = client.NewProducer().Topic(Topics.DesiredAssets).Create();

    public async Task PublishAsync(string subscriptionId, string asset, CancellationToken ct) =>
        await _producer.NewMessage().Key(subscriptionId).Send(MessageJson.Serialize(new DesiredAsset(asset)), ct);

    // Compaction drops a key whose latest message has an empty payload (tombstone).
    public async Task RemoveAsync(string subscriptionId, CancellationToken ct) =>
        await _producer.NewMessage().Key(subscriptionId).Send(Array.Empty<byte>(), ct);

    public ValueTask DisposeAsync() => _producer.DisposeAsync();
}
