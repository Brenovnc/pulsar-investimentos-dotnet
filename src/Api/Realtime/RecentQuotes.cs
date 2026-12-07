using Shared.Contracts;

namespace Api.Realtime;

public sealed record RecentPrice(decimal Price, DateTimeOffset Timestamp);

/// <summary>
/// The last few quotes of each asset, in memory, for the small price charts of the interface. Fed by
/// <see cref="LivePriceRelay"/>, so it starts empty when the API starts and fills as quotes arrive.
/// </summary>
public sealed class RecentQuotes
{
    public const int PerAsset = 30;

    private readonly Dictionary<string, LinkedList<RecentPrice>> _byAsset = new();
    private readonly Lock _lock = new();

    public void Observe(Quote quote)
    {
        lock (_lock)
        {
            if (!_byAsset.TryGetValue(quote.Asset, out var prices))
                _byAsset[quote.Asset] = prices = new LinkedList<RecentPrice>();

            // Kept in timestamp order: a late quote goes before the newer ones instead of at the end.
            var after = prices.Last;
            while (after is not null && after.Value.Timestamp > quote.Timestamp) after = after.Previous;
            var price = new RecentPrice(quote.Price, quote.Timestamp);
            if (after is null) prices.AddFirst(price); else prices.AddAfter(after, price);

            while (prices.Count > PerAsset) prices.RemoveFirst();
        }
    }

    /// <summary>Oldest first; empty when the asset had no quote since the API started.</summary>
    public IReadOnlyList<RecentPrice> Get(string asset)
    {
        lock (_lock) return _byAsset.TryGetValue(asset, out var prices) ? prices.ToList() : [];
    }
}
