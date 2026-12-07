using System.Buffers;
using Shared.Alerts;
using Shared.CepSubscriptions;
using Shared.Contracts;

namespace CepWorker.Tests;

public class AlertIdsTests
{
    private static readonly Guid SubscriptionId = Guid.Parse("0193a5b0-7c1e-7000-8000-000000000001");

    [Fact]
    public void Is_deterministic_and_matches_the_python_function()
    {
        // Same vector as test_alert_function.py: both languages must agree.
        const string expected = "a0ca9b5ccc6a56b0d47c4ea49e4bfc6a821df26a85ca6d9fa80cedc05b74cf60";
        Assert.Equal(expected, AlertIds.For(SubscriptionId, "0193a5b07c1e70008000000000000abc"));
        Assert.Equal(expected, AlertIds.For(SubscriptionId, "0193a5b07c1e70008000000000000abc"));
    }

    [Fact]
    public void Differs_per_subscription_and_per_quote()
    {
        var id = AlertIds.For(SubscriptionId, "q1");
        Assert.NotEqual(id, AlertIds.For(SubscriptionId, "q2"));
        Assert.NotEqual(id, AlertIds.For(Guid.NewGuid(), "q1"));
    }
}

public class CepSubscriptionsStateTests
{
    private static ReadOnlySequence<byte> Json(CepSubscriptionMessage m) => new(MessageJson.Serialize(m));

    [Fact]
    public void Rebuilds_the_latest_value_per_key_and_applies_tombstones()
    {
        var state = new CepSubscriptionsState();
        var a = PatternRulesTests.Subscription(CepPatterns.ConsecutiveDrops, count: 3) with { SubscriptionId = Guid.NewGuid() };
        var b = PatternRulesTests.Subscription(CepPatterns.PercentDrop, pct: 2m, windowSecs: 300) with { SubscriptionId = Guid.NewGuid() };

        Assert.True(state.Apply(a.SubscriptionId.ToString(), Json(a)));
        Assert.True(state.Apply(b.SubscriptionId.ToString(), Json(b)));
        Assert.False(state.Apply(a.SubscriptionId.ToString(), Json(a))); // same value again
        Assert.True(state.Apply(a.SubscriptionId.ToString(), ReadOnlySequence<byte>.Empty));

        Assert.Equal([b.SubscriptionId.ToString()], state.Subscriptions.Keys);
    }

    [Fact]
    public void Rejects_messages_that_cannot_be_evaluated()
    {
        var state = new CepSubscriptionsState();
        var noCount = PatternRulesTests.Subscription(CepPatterns.ConsecutiveRises);
        var key = noCount.SubscriptionId.ToString();

        Assert.Throws<FormatException>(() => state.Apply(key, Json(noCount)));
        Assert.Throws<FormatException>(() => state.Apply("other-key", Json(noCount with { Count = 3 })));
        Assert.Throws<FormatException>(() => state.Apply(key, new ReadOnlySequence<byte>("{"u8.ToArray())));
        Assert.Throws<FormatException>(() => state.Apply(null, Json(noCount)));
    }
}
