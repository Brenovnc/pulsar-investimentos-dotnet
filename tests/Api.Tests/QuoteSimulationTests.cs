using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Realtime;
using Microsoft.Extensions.DependencyInjection;
using Shared.Contracts;

namespace Api.Tests;

[Collection("postgres")]
public class QuoteSimulationTests(PostgresFixture pg)
{
    private static async Task<ApiClient> NewUserAsync(ApiFactory factory, params string[] monitoredAssets)
    {
        var client = new ApiClient(factory);
        await client.RegisterAsync($"user{Guid.NewGuid():N}@example.com");
        foreach (var asset in monitoredAssets)
            (await client.PostAsync("/api/subscriptions/price", new { asset, rule = "gte", targetPrice = 1000 })).EnsureSuccessStatusCode();
        return client;
    }

    [Fact]
    public async Task Requires_authentication()
    {
        var client = new ApiClient(pg.Factory);
        var res = await client.PostAsync("/api/quotes/simulate", new { asset = "PETR4", price = 10 });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Publishes_a_manual_quote_with_coherent_previous_price()
    {
        var asset = UniqueTicker();
        var client = await NewUserAsync(pg.Factory, asset);

        var first = await client.PostAsync("/api/quotes/simulate", new { asset = asset.ToLowerInvariant() + ".sa", price = 12.345 });
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        var second = await client.PostAsync("/api/quotes/simulate", new { asset, price = 13 });
        var body = await second.Content.ReadFromJsonAsync<JsonElement>();

        var quotes = pg.Factory.Quotes.Quotes.Where(q => q.Asset == asset).ToList();
        Assert.Equal(2, quotes.Count);
        Assert.All(quotes, q => Assert.Equal(QuoteSources.Manual, q.Source));
        Assert.Equal(12.35m, quotes[0].Price); // rounded to cents
        Assert.Null(quotes[0].PreviousPrice);
        Assert.Equal(12.35m, quotes[1].PreviousPrice);
        Assert.Equal(13m, body.GetProperty("price").GetDecimal());
    }

    [Fact]
    public async Task Only_assets_the_user_monitors_can_be_simulated()
    {
        var client = await NewUserAsync(pg.Factory, "PETR4");
        var res = await client.PostAsync("/api/quotes/simulate", new { asset = "VALE3", price = 10 });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.True((await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("asset", out _));
    }

    [Theory]
    [InlineData("PETR4", 0)]
    [InlineData("PETR4", -5)]
    [InlineData("PETR4", 2_000_000)]
    [InlineData("NOPE", 10)]
    public async Task Invalid_input_is_rejected(string asset, double price)
    {
        var client = await NewUserAsync(pg.Factory, "PETR4");
        var res = await client.PostAsync("/api/quotes/simulate", new { asset, price });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Sends_are_rate_limited_per_user()
    {
        await using var factory = new ApiFactory(pg.ConnectionString, simulatePermitLimit: 2);
        var alice = await NewUserAsync(factory, "PETR4");
        var bob = await NewUserAsync(factory, "PETR4");

        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
            codes.Add((await alice.PostAsync("/api/quotes/simulate", new { asset = "PETR4", price = 10 + i })).StatusCode);

        Assert.Equal([HttpStatusCode.Accepted, HttpStatusCode.Accepted, HttpStatusCode.TooManyRequests], codes);
        // Another user has their own budget.
        Assert.Equal(HttpStatusCode.Accepted, (await bob.PostAsync("/api/quotes/simulate", new { asset = "PETR4", price = 10 })).StatusCode);
    }

    [Fact]
    public async Task Recent_prices_are_listed_for_monitored_assets_only()
    {
        var mine = UniqueTicker();
        var other = UniqueTicker();
        var recent = pg.Factory.Services.GetRequiredService<RecentQuotes>();
        var t0 = DateTimeOffset.UtcNow;
        recent.Observe(new Quote("q1", mine, 10m, null, t0, QuoteSources.Simulated));
        recent.Observe(new Quote("q2", mine, 11m, 10m, t0.AddSeconds(5), QuoteSources.Simulated));
        recent.Observe(new Quote("q3", other, 99m, null, t0, QuoteSources.Simulated));
        var client = await NewUserAsync(pg.Factory, mine);

        var body = await client.Http.GetFromJsonAsync<JsonElement>("/api/quotes/recent");

        var entry = Assert.Single(body.EnumerateArray());
        Assert.Equal(mine, entry.GetProperty("asset").GetString());
        Assert.Equal([10m, 11m], entry.GetProperty("prices").EnumerateArray().Select(p => p.GetProperty("price").GetDecimal()));
    }

    // The fake publisher is shared by the tests: a ticker of their own keeps the previous-price check isolated.
    private static string UniqueTicker()
    {
        var letters = new string(Guid.NewGuid().ToString("N").Where(char.IsLetter).Take(4).Select(char.ToUpperInvariant).ToArray());
        return letters.PadRight(4, 'X') + "3";
    }
}
