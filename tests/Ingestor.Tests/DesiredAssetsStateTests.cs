using System.Buffers;
using System.Text;
using Shared.Contracts;
using Shared.DesiredAssets;

namespace Ingestor.Tests;

public class DesiredAssetsStateTests
{
    internal static ReadOnlySequence<byte> Value(string asset) => new(MessageJson.Serialize(new DesiredAsset(asset)));

    internal static readonly ReadOnlySequence<byte> Tombstone = ReadOnlySequence<byte>.Empty;

    private static DesiredAssetsState Replay(params (string Key, string? Asset)[] messages)
    {
        var state = new DesiredAssetsState();
        foreach (var (key, asset) in messages)
            state.Apply(key, asset is null ? Tombstone : Value(asset));
        return state;
    }

    [Fact]
    public void Rebuilds_subscriptions_and_assets_from_the_messages_including_removals()
    {
        var state = Replay(
            ("s1", "PETR4"),
            ("s2", "VALE3"),
            ("s3", "PETR4"),
            ("s2", null),      // VALE3's only subscription removed
            ("s4", "ITUB4"),
            ("s4", null),      // created and removed
            ("s5", "MGLU3"),
            ("s1", null));     // PETR4 still has s3

        Assert.Equal(new Dictionary<string, string> { ["s3"] = "PETR4", ["s5"] = "MGLU3" }, state.AssetBySubscription);
        Assert.Equal(new HashSet<string> { "PETR4", "MGLU3" }, state.Assets);
    }

    [Fact]
    public void An_asset_is_wanted_until_its_last_subscription_leaves()
    {
        var state = Replay(("a", "PETR4"), ("b", "PETR4"));

        state.Apply("a", Tombstone);
        Assert.Contains("PETR4", state.Assets);

        state.Apply("b", Tombstone);
        Assert.Empty(state.Assets);
    }

    [Fact]
    public void A_new_value_for_a_key_replaces_the_old_one()
    {
        var state = Replay(("s1", "PETR4"), ("s1", "VALE3"));
        Assert.Equal(new HashSet<string> { "VALE3" }, state.Assets);
    }

    [Fact]
    public void Apply_reports_whether_the_state_changed()
    {
        var state = new DesiredAssetsState();
        Assert.True(state.Apply("s1", Value("PETR4")));
        Assert.False(state.Apply("s1", Value("PETR4")));    // at-least-once delivery: duplicates are harmless
        Assert.False(state.Apply("unknown", Tombstone));
        Assert.True(state.Apply("s1", Tombstone));
        Assert.False(state.Apply("s1", Tombstone));
    }

    [Fact]
    public void Yahoo_style_tickers_are_normalized()
    {
        var state = Replay(("s1", "petr4.sa"));
        Assert.Equal("PETR4", state.AssetBySubscription["s1"]);
    }

    [Theory]
    [InlineData(null, "{\"asset\":\"PETR4\"}")]
    [InlineData("", "{\"asset\":\"PETR4\"}")]
    [InlineData("s1", "not json")]
    [InlineData("s1", "{\"asset\":\"NOT A TICKER\"}")]
    [InlineData("s1", "{}")]
    public void Malformed_messages_are_rejected_without_changing_the_state(string? key, string payload)
    {
        var state = Replay(("ok", "PETR4"));
        Assert.Throws<FormatException>(() => state.Apply(key, new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(payload))));
        Assert.Equal(new Dictionary<string, string> { ["ok"] = "PETR4" }, state.AssetBySubscription);
    }
}
