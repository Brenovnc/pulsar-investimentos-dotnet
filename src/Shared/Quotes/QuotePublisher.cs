using System.Buffers;
using DotPulsar.Abstractions;
using DotPulsar.Extensions;
using Shared.Contracts;

namespace Shared.Quotes;

public interface IQuotePublisher
{
    /// <summary>Publishes a quote on <c>raw-opportunities</c> (key = asset) with the previous price filled in.</summary>
    Task<Quote> PublishAsync(string asset, decimal price, string source, CancellationToken ct);
}

public sealed class PulsarQuotePublisher(IPulsarClient client, LastQuoteTracker tracker, TimeProvider time)
    : IQuotePublisher, IAsyncDisposable
{
    private readonly IProducer<ReadOnlySequence<byte>> _producer =
        client.NewProducer().Topic(Topics.RawOpportunities).Create();

    public async Task<Quote> PublishAsync(string asset, decimal price, string source, CancellationToken ct)
    {
        // Without the replayed history the previous price would wrongly be null after a restart.
        await tracker.WaitReadyAsync(ct);

        var quote = new Quote(
            QuoteId: Guid.CreateVersion7().ToString("N"),
            Asset: asset,
            Price: price,
            PreviousPrice: tracker.Get(asset)?.Price,
            Timestamp: time.GetUtcNow(),
            Source: source);

        await _producer.NewMessage().Key(asset).EventTime(quote.Timestamp).Send(MessageJson.Serialize(quote), ct);
        tracker.Observe(quote);
        return quote;
    }

    public ValueTask DisposeAsync() => _producer.DisposeAsync();
}
