using Api.Realtime;
using Shared.Contracts;

namespace Api.Tests;

public class RecentQuotesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 13, 0, 0, TimeSpan.Zero);

    private static Quote At(int seconds, decimal price) =>
        new(Guid.NewGuid().ToString("N"), "PETR4", price, null, T0.AddSeconds(seconds), QuoteSources.Simulated);

    [Fact]
    public void Keeps_the_newest_quotes_in_timestamp_order()
    {
        var recent = new RecentQuotes();
        for (var i = 0; i < RecentQuotes.PerAsset + 5; i++) recent.Observe(At(i * 5, i));
        recent.Observe(At(-1, 999m)); // older than everything kept: dropped right away

        var prices = recent.Get("PETR4");
        Assert.Equal(RecentQuotes.PerAsset, prices.Count);
        Assert.Equal(5m, prices[0].Price);
        Assert.Equal(RecentQuotes.PerAsset + 4, prices[^1].Price);
    }

    [Fact]
    public void A_late_quote_is_placed_by_its_timestamp()
    {
        var recent = new RecentQuotes();
        recent.Observe(At(0, 1));
        recent.Observe(At(10, 3));
        recent.Observe(At(5, 2));

        Assert.Equal([1m, 2m, 3m], recent.Get("PETR4").Select(p => p.Price));
        Assert.Empty(recent.Get("VALE3"));
    }
}
