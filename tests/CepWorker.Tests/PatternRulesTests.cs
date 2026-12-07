using CepWorker.Patterns;
using Shared.Contracts;

namespace CepWorker.Tests;

public class PatternRulesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 13, 0, 0, TimeSpan.Zero);

    /// <summary>One quote every 5 seconds.</summary>
    private static PricePoint[] Prices(params decimal[] prices) =>
        prices.Select((p, i) => new PricePoint($"q{i}", T0.AddSeconds(5 * i), p)).ToArray();

    [Theory]
    [InlineData(new[] { 10.0, 9.9, 9.8, 9.7 }, 3, true)]        // 3 drops need 4 prices
    [InlineData(new[] { 9.9, 9.8, 9.7 }, 3, false)]             // only 2 drops
    [InlineData(new[] { 10.0, 9.9, 9.9, 9.8 }, 3, false)]       // an unchanged price breaks the run
    [InlineData(new[] { 10.0, 9.9, 10.1, 9.8 }, 3, false)]      // a rise breaks the run
    [InlineData(new[] { 11.0, 12.0, 9.9, 9.8, 9.7, 9.6 }, 3, true)] // only the last moves matter
    [InlineData(new[] { 10.0, 9.0 }, 1, true)]
    public void Consecutive_drops(double[] prices, int count, bool expected) =>
        Assert.Equal(expected, PatternRules.HasConsecutiveMoves(Prices(prices.Select(p => (decimal)p).ToArray()), count, rising: false));

    [Theory]
    [InlineData(new[] { 9.7, 9.8, 9.9, 10.0 }, 3, true)]
    [InlineData(new[] { 9.7, 9.8, 9.8, 10.0 }, 3, false)]
    [InlineData(new[] { 10.0, 9.9, 9.8, 9.7 }, 3, false)]
    public void Consecutive_rises(double[] prices, int count, bool expected) =>
        Assert.Equal(expected, PatternRules.HasConsecutiveMoves(Prices(prices.Select(p => (decimal)p).ToArray()), count, rising: true));

    [Fact]
    public void Percent_drop_compares_the_oldest_price_in_the_window_with_the_current_one()
    {
        // t = 0, 5, 10, 15 s
        var history = Prices(100m, 99m, 98m, 97m);
        Assert.Equal(3m, PatternRules.PercentDropInWindow(history, TimeSpan.FromSeconds(15)));                    // 100 -> 97
        Assert.Equal(2.02m, Math.Round(PatternRules.PercentDropInWindow(history, TimeSpan.FromSeconds(10))!.Value, 2)); // 99 -> 97
        Assert.Equal(-3.09m, Math.Round(PatternRules.PercentDropInWindow(Prices(97m, 100m), TimeSpan.FromSeconds(60))!.Value, 2)); // a rise
    }

    [Fact]
    public void Percent_drop_needs_two_quotes_in_the_window()
    {
        Assert.Null(PatternRules.PercentDropInWindow(Prices(100m), TimeSpan.FromSeconds(60)));
        Assert.Null(PatternRules.PercentDropInWindow(Prices(100m, 90m), TimeSpan.FromSeconds(4))); // quotes are 5 s apart
    }

    [Fact]
    public void Percent_drop_pattern_uses_the_threshold()
    {
        var sub = Subscription(CepPatterns.PercentDrop, pct: 2.5m, windowSecs: 60);
        Assert.True(PatternRules.Matches(sub, Prices(100m, 99m, 97.5m)));   // exactly 2.5 %
        Assert.False(PatternRules.Matches(sub, Prices(100m, 99m, 97.6m)));
    }

    [Fact]
    public void A_run_of_drops_fires_once_and_again_only_after_it_is_interrupted()
    {
        var sub = Subscription(CepPatterns.ConsecutiveDrops, count: 3);
        // fires at 9.7 (3rd drop); 9.6 and 9.5 continue the run; 9.6 (a rise) breaks it; 3 new drops fire at 9.3
        var prices = new[] { 10m, 9.9m, 9.8m, 9.7m, 9.6m, 9.5m, 9.6m, 9.5m, 9.4m, 9.3m };
        Assert.Equal([3, 9], FiringIndexes(sub, prices));
    }

    [Fact]
    public void A_run_of_rises_follows_the_same_rule()
    {
        var sub = Subscription(CepPatterns.ConsecutiveRises, count: 2);
        // fires at 12 (2 rises); 13 continues the run; the repeated 13 breaks it; fires again at 15
        Assert.Equal([2, 6], FiringIndexes(sub, [10m, 11m, 12m, 13m, 13m, 14m, 15m]));
    }

    [Fact]
    public void A_percent_drop_fires_once_while_the_price_stays_down()
    {
        var sub = Subscription(CepPatterns.PercentDrop, pct: 2m, windowSecs: 3600);
        // 100 -> 98 (2 %: fire) -> 97 (still down) -> 99.5 (0.5 %: interrupted) -> 97.9 (2.1 %: fire again)
        Assert.Equal([1, 4], FiringIndexes(sub, [100m, 98m, 97m, 99.5m, 97.9m]));
    }

    private static List<int> FiringIndexes(CepSubscriptionMessage sub, decimal[] prices)
    {
        var history = Prices(prices);
        return Enumerable.Range(0, history.Length).Where(i => PatternRules.Fires(sub, history.AsSpan(0, i + 1))).ToList();
    }

    internal static CepSubscriptionMessage Subscription(string pattern, int? count = null, decimal? pct = null, int? windowSecs = null,
        string asset = "PETR4") =>
        new(Guid.Parse("0193a5b0-7c1e-7000-8000-000000000001"), "user-1", asset, pattern, count, pct, windowSecs);
}
