using System.Collections.Concurrent;
using Shared.Contracts;

namespace Shared.Quotes;

/// <summary>
/// Last quote published on <c>raw-opportunities</c> for each asset, whatever its source, so that the next quote's
/// <c>previous_price</c> is coherent. Fed by <see cref="LastQuoteFollower"/> and by the local publisher.
/// </summary>
public sealed class LastQuoteTracker
{
    private readonly ConcurrentDictionary<string, Quote> _last = new();
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes once the topic history was replayed (until then previous prices are unknown).</summary>
    public Task WaitReadyAsync(CancellationToken ct) => _ready.Task.WaitAsync(ct);

    public void MarkReady() => _ready.TrySetResult();

    public int Count => _last.Count;

    public Quote? Get(string asset) => _last.GetValueOrDefault(asset);

    /// <summary>Keeps the newest quote: the reader may deliver an older one after we published a newer one.</summary>
    public void Observe(Quote quote) =>
        _last.AddOrUpdate(quote.Asset, quote, (_, current) => quote.Timestamp >= current.Timestamp ? quote : current);
}
