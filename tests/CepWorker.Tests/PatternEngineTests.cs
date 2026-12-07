using CepWorker.Patterns;
using Shared.Alerts;
using Shared.Contracts;

namespace CepWorker.Tests;

public class PatternEngineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 13, 0, 0, TimeSpan.Zero);
    private int _sequence;

    private Quote NextQuote(decimal price, string asset = "PETR4")
    {
        var i = _sequence++;
        return new Quote($"quote-{i}", asset, price, null, T0.AddSeconds(5 * i), QuoteSources.Simulated);
    }

    [Fact]
    public void Emits_an_alert_with_a_deterministic_id_when_the_pattern_completes()
    {
        var engine = new PatternEngine();
        var sub = PatternRulesTests.Subscription(CepPatterns.ConsecutiveDrops, count: 2);

        Assert.Empty(engine.Process(NextQuote(10m), [sub]));
        Assert.Empty(engine.Process(NextQuote(9.9m), [sub]));
        var third = NextQuote(9.8m);
        var alert = Assert.Single(engine.Process(third, [sub]));

        Assert.Equal(AlertIds.For(sub.SubscriptionId, third.QuoteId), alert.AlertId);
        Assert.Equal(sub.UserId, alert.UserId);
        Assert.Equal([10m, 9.9m, 9.8m], alert.Prices);
        Assert.Equal(9.8m, alert.Price);
        Assert.Equal(QuoteSources.Simulated, alert.Source);
    }

    [Fact]
    public void A_redelivered_quote_yields_the_same_alert_and_does_not_change_the_history()
    {
        var engine = new PatternEngine();
        var sub = PatternRulesTests.Subscription(CepPatterns.ConsecutiveDrops, count: 1);
        engine.Process(NextQuote(10m), [sub]);
        var drop = NextQuote(9m);
        var first = Assert.Single(engine.Process(drop, [sub]));

        var again = Assert.Single(engine.Process(drop, [sub]));
        Assert.Equal(first.AlertId, again.AlertId);

        // The run 10 -> 9 -> 8 goes on, so no new alert. Had the repeat been added as a new (unchanged) price 9,
        // it would have broken the run and 9 -> 8 would wrongly fire.
        Assert.Empty(engine.Process(NextQuote(8m), [sub]));
    }

    [Fact]
    public void Assets_have_separate_histories_and_subscriptions_of_other_assets_are_ignored()
    {
        var engine = new PatternEngine();
        var petr = PatternRulesTests.Subscription(CepPatterns.ConsecutiveDrops, count: 1, asset: "PETR4");
        var vale = PatternRulesTests.Subscription(CepPatterns.ConsecutiveDrops, count: 1, asset: "VALE3") with { SubscriptionId = Guid.NewGuid() };

        engine.Process(NextQuote(10m, "PETR4"), [petr, vale]);
        Assert.Empty(engine.Process(NextQuote(50m, "VALE3"), [petr, vale])); // no VALE3 history yet
        var alert = Assert.Single(engine.Process(NextQuote(9m, "PETR4"), [petr, vale]));
        Assert.Equal(petr.SubscriptionId, alert.SubscriptionId);
    }

    [Fact]
    public void Percent_drop_alert_reports_the_window_and_the_drop()
    {
        var engine = new PatternEngine();
        var sub = PatternRulesTests.Subscription(CepPatterns.PercentDrop, pct: 2m, windowSecs: 60);

        engine.Process(NextQuote(100m), [sub]);
        engine.Process(NextQuote(99m), [sub]);
        var alert = Assert.Single(engine.Process(NextQuote(97.5m), [sub]));

        Assert.Equal([100m, 97.5m], alert.Prices);
        Assert.Equal(2.5m, alert.DropPct);
        Assert.Equal(60, alert.WindowSecs);
    }
}
