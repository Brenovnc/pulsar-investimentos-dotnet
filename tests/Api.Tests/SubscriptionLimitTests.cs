using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Subscriptions;
using Microsoft.Extensions.Configuration;

namespace Api.Tests;

[Collection("postgres")]
public class SubscriptionLimitTests(PostgresFixture pg)
{
    private static async Task<ApiClient> NewUserAsync(ApiFactory factory)
    {
        var client = new ApiClient(factory);
        await client.RegisterAsync($"user{Guid.NewGuid():N}@example.com");
        return client;
    }

    private static Task<HttpResponseMessage> CreatePriceAsync(ApiClient client, string asset = "PETR4") =>
        client.PostAsync("/api/subscriptions/price", new { asset, rule = "gte", targetPrice = 100 });

    private static Task<HttpResponseMessage> CreatePatternAsync(ApiClient client, string asset = "VALE3") =>
        client.PostAsync("/api/subscriptions/pattern", new { asset, pattern = "consecutive_drops", count = 3 });

    [Fact]
    public void Defaults_are_10_price_targets_and_20_patterns_and_can_be_configured()
    {
        var defaults = SubscriptionLimits.From(new ConfigurationBuilder().Build());
        Assert.Equal(new SubscriptionLimits(10, 20), defaults);

        var configured = SubscriptionLimits.From(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["MAX_PRICE_SUBSCRIPTIONS"] = "3", ["MAX_PATTERN_SUBSCRIPTIONS"] = "4" }).Build());
        Assert.Equal(new SubscriptionLimits(3, 4), configured);
    }

    [Fact]
    public async Task Price_target_above_the_limit_is_a_409_with_a_clear_message_and_the_usage()
    {
        await using var factory = new ApiFactory(pg.ConnectionString, maxPriceSubscriptions: 2);
        var client = await NewUserAsync(factory);
        Assert.Equal(HttpStatusCode.Created, (await CreatePriceAsync(client)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await CreatePriceAsync(client)).StatusCode);

        var res = await CreatePriceAsync(client);

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Price target limit reached: 2 of 2. Delete one to create another.", body.GetProperty("title").GetString());
        Assert.Equal("price", body.GetProperty("kind").GetString());
        Assert.Equal(2, body.GetProperty("used").GetInt32());
        Assert.Equal(2, body.GetProperty("limit").GetInt32());
        // Nothing was created, deployed or published for the refused one.
        Assert.Equal(2, (await client.Http.GetFromJsonAsync<JsonElement>("/api/subscriptions/price")).GetArrayLength());
    }

    [Fact]
    public async Task Pattern_above_the_limit_is_a_409_and_the_two_limits_are_independent()
    {
        await using var factory = new ApiFactory(pg.ConnectionString, maxPriceSubscriptions: 1, maxPatternSubscriptions: 1);
        var client = await NewUserAsync(factory);
        Assert.Equal(HttpStatusCode.Created, (await CreatePatternAsync(client)).StatusCode);

        var refused = await CreatePatternAsync(client);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var body = await refused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Pattern limit reached: 1 of 1. Delete one to create another.", body.GetProperty("title").GetString());
        Assert.Equal("pattern", body.GetProperty("kind").GetString());

        // A full pattern quota does not block price targets.
        Assert.Equal(HttpStatusCode.Created, (await CreatePriceAsync(client)).StatusCode);
    }

    [Fact]
    public async Task The_limit_is_per_user_and_deleting_frees_a_place()
    {
        await using var factory = new ApiFactory(pg.ConnectionString, maxPriceSubscriptions: 1);
        var alice = await NewUserAsync(factory);
        var bob = await NewUserAsync(factory);

        var first = await CreatePriceAsync(alice);
        Assert.Equal(HttpStatusCode.Conflict, (await CreatePriceAsync(alice)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await CreatePriceAsync(bob)).StatusCode);

        var id = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await alice.DeleteAsync($"/api/subscriptions/price/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await CreatePriceAsync(alice)).StatusCode);
    }

    [Fact]
    public async Task Simultaneous_creations_cannot_get_past_the_limit()
    {
        await using var factory = new ApiFactory(pg.ConnectionString, maxPriceSubscriptions: 3, maxPatternSubscriptions: 3);
        var client = await NewUserAsync(factory);
        await client.RefreshCsrfAsync();

        var price = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => CreatePriceAsync(client)));
        var pattern = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => CreatePatternAsync(client)));

        foreach (var results in new[] { price, pattern })
        {
            Assert.Equal(3, results.Count(r => r.StatusCode == HttpStatusCode.Created));
            Assert.Equal(9, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        }
        Assert.Equal(3, (await client.Http.GetFromJsonAsync<JsonElement>("/api/subscriptions/price")).GetArrayLength());
        Assert.Equal(3, (await client.Http.GetFromJsonAsync<JsonElement>("/api/subscriptions/pattern")).GetArrayLength());
    }

    [Fact]
    public async Task Config_endpoint_exposes_the_limits()
    {
        await using var factory = new ApiFactory(pg.ConnectionString, maxPriceSubscriptions: 7, maxPatternSubscriptions: 9);
        var body = await new ApiClient(factory).Http.GetFromJsonAsync<JsonElement>("/api/config");
        Assert.Equal(7, body.GetProperty("limits").GetProperty("priceSubscriptions").GetInt32());
        Assert.Equal(9, body.GetProperty("limits").GetProperty("patternSubscriptions").GetInt32());
    }
}
