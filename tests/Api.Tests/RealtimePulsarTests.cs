using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Data;
using DotPulsar;
using DotPulsar.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shared;
using Shared.Alerts;
using Shared.Contracts;
using static Api.Tests.TestData;

namespace Api.Tests;

/// <summary>End to end through a real broker: topic → API consumer → Postgres → SignalR.</summary>
[Collection("pulsar")]
public class RealtimePulsarTests(PulsarApiFixture fx)
{
    [Fact]
    public async Task Two_users_on_the_same_asset_get_only_their_own_alerts_and_repeats_are_not_duplicated()
    {
        var asset = UniqueTicker();
        var alice = await NewUserAsync(fx.Factory);
        var bob = await NewUserAsync(fx.Factory);
        var aliceSub = await CreatePatternAsync(alice, new { asset, pattern = "consecutive_drops", count = 3 });
        var bobSub = await CreatePatternAsync(bob, new { asset, pattern = "percent_drop", pct = 2, windowSecs = 60 });
        string aliceId = await alice.UserIdAsync(), bobId = await bob.UserIdAsync();

        await using var aliceHub = await MarketHubClient.ConnectAsync(fx.Factory, alice);
        await using var bobHub = await MarketHubClient.ConnectAsync(fx.Factory, bob);

        // The same quote fires both patterns: different subscriptions, so different alert ids.
        var a1 = DropsAlert(aliceSub, aliceId, asset, "q1");
        var b1 = PercentDropAlert(bobSub, bobId, asset, "q1");
        var a2 = DropsAlert(aliceSub, aliceId, asset, "q2");

        await using var producer = fx.Client.NewProducer().Topic(Topics.AlertsCep).Create();
        // At-least-once delivery: a1 and b1 arrive twice. a2 goes last, as a marker that everything before it was handled.
        foreach (var alert in new[] { a1, b1, a1, b1, a2 })
            await producer.NewMessage().Key(alert.SubscriptionId.ToString()).Send(MessageJson.Serialize(alert));

        await Eventually.HoldsAsync(() => aliceHub.Alerts.Count >= 2, because: "alice's alerts");
        await Eventually.HoldsAsync(() => bobHub.Alerts.Count >= 1, because: "bob's alert");
        await Task.Delay(1000); // let a (wrong) repeated push arrive, if there were one

        Assert.Equal([a1.AlertId, a2.AlertId], MarketHubClient.Ids(aliceHub.Alerts));
        Assert.Equal([b1.AlertId], MarketHubClient.Ids(bobHub.Alerts));

        var pushed = bobHub.Alerts.Single();
        Assert.Equal("pattern", pushed.GetProperty("kind").GetString());
        Assert.Equal(bobSub, pushed.GetProperty("subscriptionId").GetGuid());
        Assert.Equal("percent_drop", pushed.GetProperty("details").GetProperty("pattern").GetString());
        Assert.Equal(2.37m, pushed.GetProperty("details").GetProperty("dropPct").GetDecimal());

        using (var scope = fx.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.Alerts.CountAsync(a => a.AlertId == a1.AlertId));
            Assert.Equal(1, await db.Alerts.CountAsync(a => a.AlertId == b1.AlertId));
        }

        // The history has the same view: each user sees only their own alerts, once.
        var aliceHistory = await alice.Http.GetFromJsonAsync<JsonElement>("/api/alerts");
        Assert.Equal(2, aliceHistory.GetProperty("total").GetInt32());
        Assert.Equal([a2.AlertId, a1.AlertId], MarketHubClient.Ids(aliceHistory.GetProperty("items").EnumerateArray())); // newest first
        var bobHistory = await bob.Http.GetFromJsonAsync<JsonElement>("/api/alerts");
        Assert.Equal([b1.AlertId], MarketHubClient.Ids(bobHistory.GetProperty("items").EnumerateArray()));
    }

    [Fact]
    public async Task Price_alerts_reach_the_owner_and_an_alert_naming_someone_elses_subscription_is_dropped()
    {
        var asset = UniqueTicker();
        var alice = await NewUserAsync(fx.Factory);
        var bob = await NewUserAsync(fx.Factory);
        var aliceSub = await CreatePriceAsync(alice, asset);
        string aliceId = await alice.UserIdAsync(), bobId = await bob.UserIdAsync();

        await using var aliceHub = await MarketHubClient.ConnectAsync(fx.Factory, alice);
        await using var bobHub = await MarketHubClient.ConnectAsync(fx.Factory, bob);

        var forged = GteAlert(aliceSub, bobId, asset, "forged"); // bob's user id on alice's subscription
        var real = GteAlert(aliceSub, aliceId, asset, "q1");
        // Compressed like the Python Functions' output (their default is LZ4).
        await using var producer = fx.Client.NewProducer().Topic(Topics.AlertsPrice).CompressionType(CompressionType.Lz4).Create();
        foreach (var alert in new[] { forged, real })
            await producer.NewMessage().Key(alert.SubscriptionId.ToString()).Send(MessageJson.Serialize(alert));

        await Eventually.HoldsAsync(() => aliceHub.Alerts.Count >= 1, because: "alice's price alert");
        await Task.Delay(1000);

        var pushed = Assert.Single(aliceHub.Alerts);
        Assert.Equal(real.AlertId, pushed.GetProperty("id").GetString());
        Assert.Equal("price", pushed.GetProperty("kind").GetString());
        Assert.Equal("gte", pushed.GetProperty("details").GetProperty("rule").GetString());
        Assert.Empty(bobHub.Alerts);

        using var scope = fx.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Alerts.AnyAsync(a => a.AlertId == forged.AlertId));
    }

    [Fact]
    public async Task Live_prices_go_to_the_users_monitoring_the_asset_and_follow_subscription_changes()
    {
        var asset = UniqueTicker();
        var alice = await NewUserAsync(fx.Factory);
        var bob = await NewUserAsync(fx.Factory);
        await CreatePatternAsync(alice, new { asset, pattern = "consecutive_rises", count = 2 });

        await using var aliceHub = await MarketHubClient.ConnectAsync(fx.Factory, alice);
        await using var bobHub = await MarketHubClient.ConnectAsync(fx.Factory, bob);
        Assert.Equal([asset], aliceHub.ReadyAssets);
        Assert.Empty(bobHub.ReadyAssets);

        await using var producer = fx.Client.NewProducer().Topic(Topics.RawOpportunities).Create();
        var price = 10m;
        Task Publish() => producer.NewMessage().Key(asset)
            .Send(MessageJson.Serialize(new Quote(Guid.NewGuid().ToString("N"), asset, price += 0.01m, price - 0.01m, DateTimeOffset.UtcNow, QuoteSources.Simulated)))
            .AsTask();

        await Eventually.RepeatUntilAsync(Publish, () => !aliceHub.Prices.IsEmpty, because: "alice's live price");
        var quote = aliceHub.Prices.First();
        Assert.Equal(asset, quote.GetProperty("asset").GetString());
        Assert.True(quote.TryGetProperty("previousPrice", out _));
        Assert.Empty(bobHub.Prices);

        // Bob subscribes while connected: his connection joins the asset group right away.
        var bobSub = await CreatePatternAsync(bob, new { asset, pattern = "consecutive_drops", count = 2 });
        await Eventually.RepeatUntilAsync(Publish, () => !bobHub.Prices.IsEmpty, because: "bob's live price after subscribing");

        // And leaves it when he no longer monitors the asset.
        (await bob.DeleteAsync($"/api/subscriptions/pattern/{bobSub}")).EnsureSuccessStatusCode();
        await Task.Delay(500);
        var bobCount = bobHub.Prices.Count;
        var aliceCount = aliceHub.Prices.Count;
        await Eventually.RepeatUntilAsync(Publish, () => aliceHub.Prices.Count > aliceCount + 1, because: "alice's next prices");
        await Task.Delay(500);
        Assert.Equal(bobCount, bobHub.Prices.Count);
    }

    [Fact]
    public async Task Price_source_status_goes_only_to_users_monitoring_the_asset()
    {
        string aliceAsset = UniqueTicker(), bobAsset = UniqueTicker();
        var alice = await NewUserAsync(fx.Factory);
        var bob = await NewUserAsync(fx.Factory);
        await CreatePatternAsync(alice, new { asset = aliceAsset, pattern = "consecutive_rises", count = 2 });
        await CreatePatternAsync(bob, new { asset = bobAsset, pattern = "consecutive_rises", count = 2 });

        await using var aliceHub = await MarketHubClient.ConnectAsync(fx.Factory, alice);
        await using var bobHub = await MarketHubClient.ConnectAsync(fx.Factory, bob);

        static SystemStatusMessage Failing(string asset) => new(asset, QuoteSources.Brapi, AssetStatuses.Failing,
            DateTimeOffset.UtcNow.AddMinutes(-3), DateTimeOffset.UtcNow.AddMinutes(-1), "HTTP 503", DateTimeOffset.UtcNow);
        await using var producer = fx.Client.NewProducer().Topic(Topics.SystemStatus).Create();
        await producer.NewMessage().Key(aliceAsset).Send(MessageJson.Serialize(Failing(aliceAsset)));
        await producer.NewMessage().Key(bobAsset).Send(MessageJson.Serialize(Failing(bobAsset)));

        static bool Got(MarketHubClient hub, string asset) => hub.Statuses.Any(s => s.GetProperty("asset").GetString() == asset
                                                                                   && s.GetProperty("status").GetString() == "failing");
        // Bob's status was published last: once it arrived, alice's would have reached him already, if it were sent to him.
        await Eventually.HoldsAsync(() => Got(aliceHub, aliceAsset) && Got(bobHub, bobAsset), because: "each user's own status");
        await Task.Delay(500);
        Assert.False(Got(bobHub, aliceAsset), "bob must not learn about an asset he does not monitor");
        Assert.False(Got(aliceHub, bobAsset), "alice must not learn about an asset she does not monitor");

        // A new connection gets the current status of its user's assets only.
        var carol = await NewUserAsync(fx.Factory);
        await CreatePatternAsync(carol, new { asset = aliceAsset, pattern = "consecutive_drops", count = 2 });
        await using var carolHub = await MarketHubClient.ConnectAsync(fx.Factory, carol);
        Assert.True(Got(carolHub, aliceAsset));
        Assert.False(Got(carolHub, bobAsset));

        // Subscribing while connected brings the asset's current status right away.
        await CreatePatternAsync(carol, new { asset = bobAsset, pattern = "consecutive_drops", count = 2 });
        await Eventually.HoldsAsync(() => Got(carolHub, bobAsset), because: "status of the newly monitored asset");
    }
}
