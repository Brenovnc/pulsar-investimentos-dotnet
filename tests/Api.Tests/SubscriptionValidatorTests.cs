using Api.Subscriptions;
using Shared.Contracts;

namespace Api.Tests;

public class SubscriptionValidatorTests
{
    [Theory]
    [InlineData("PETR4", "gte", 30.5, true)]
    [InlineData(" bova11 ", "LTE", 100, true)]
    [InlineData("PETR", "gte", 30, false)]       // not a ticker
    [InlineData("PETR4", "eq", 30, false)]       // unknown rule
    [InlineData("PETR4", "gte", 0, false)]       // target must be positive
    [InlineData("PETR4", "gte", 2_000_000, false)]
    [InlineData(null, "gte", 30, false)]
    public void Price_subscription(string? asset, string? rule, double target, bool valid)
    {
        var errors = SubscriptionValidator.Validate(new CreatePriceSubscriptionRequest(asset, rule, (decimal)target));
        Assert.Equal(valid, errors.Count == 0);
    }

    [Fact]
    public void Price_subscription_requires_target()
    {
        var errors = SubscriptionValidator.Validate(new CreatePriceSubscriptionRequest("PETR4", "gte", null));
        Assert.Contains("targetPrice", errors.Keys);
    }

    [Theory]
    [InlineData(CepPatterns.ConsecutiveDrops, 3, null, null, true)]
    [InlineData(CepPatterns.ConsecutiveRises, 2, null, null, true)]
    [InlineData(CepPatterns.ConsecutiveDrops, 1, null, null, false)]   // count too small
    [InlineData(CepPatterns.ConsecutiveDrops, null, null, null, false) ]
    [InlineData(CepPatterns.ConsecutiveDrops, 3, 5, 60, false)]        // params of another pattern
    [InlineData(CepPatterns.PercentDrop, null, 5, 300, true)]
    [InlineData(CepPatterns.PercentDrop, null, 0, 300, false)]
    [InlineData(CepPatterns.PercentDrop, null, 5, 5, false)]           // window too short
    [InlineData(CepPatterns.PercentDrop, 3, 5, 300, false)]
    [InlineData("nope", 3, null, null, false)]
    public void Pattern_subscription(string pattern, int? count, int? pct, int? window, bool valid)
    {
        var errors = SubscriptionValidator.Validate(
            new CreatePatternSubscriptionRequest("PETR4", pattern, count, pct, window));
        Assert.Equal(valid, errors.Count == 0);
    }

    [Theory]
    [InlineData("  petr4 ", "PETR4")]
    [InlineData("PETR4.SA", "PETR4")]
    [InlineData("bova11.sa", "BOVA11")]
    public void Asset_is_normalized(string input, string expected)
    {
        Assert.Equal(expected, SubscriptionValidator.NormalizeAsset(input));
        Assert.Empty(SubscriptionValidator.Validate(new CreatePriceSubscriptionRequest(input, "gte", 10)));
    }
}
