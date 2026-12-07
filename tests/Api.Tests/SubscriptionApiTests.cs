using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Api.Tests;

[Collection("postgres")]
public class SubscriptionApiTests(PostgresFixture pg)
{
    private async Task<ApiClient> NewUserAsync()
    {
        var client = new ApiClient(pg.Factory);
        await client.RegisterAsync($"user{Guid.NewGuid():N}@example.com");
        return client;
    }

    [Fact]
    public async Task Requires_authentication()
    {
        var client = new ApiClient(pg.Factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/subscriptions/price")).StatusCode);
    }

    [Fact]
    public async Task Create_list_and_delete_price_subscription()
    {
        var client = await NewUserAsync();

        var created = await client.PostAsync("/api/subscriptions/price", new { asset = "petr4", rule = "gte", targetPrice = 40.5 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        var id = body.GetProperty("id").GetGuid();
        Assert.Equal("PETR4", body.GetProperty("asset").GetString());
        Assert.Equal($"price-{id:N}", body.GetProperty("functionName").GetString());

        var list = await client.Http.GetFromJsonAsync<JsonElement>("/api/subscriptions/price");
        Assert.Equal(1, list.GetArrayLength());

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/subscriptions/price/{id}")).StatusCode);
        Assert.Equal(0, (await client.Http.GetFromJsonAsync<JsonElement>("/api/subscriptions/price")).GetArrayLength());
    }

    [Fact]
    public async Task Listing_has_no_side_effects()
    {
        var client = await NewUserAsync();
        await client.PostAsync("/api/subscriptions/price", new { asset = "VALE3", rule = "lte", targetPrice = 50 });

        var first = await client.Http.GetStringAsync("/api/subscriptions/price");
        var second = await client.Http.GetStringAsync("/api/subscriptions/price");
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task Invalid_price_subscription_returns_validation_problem()
    {
        var client = await NewUserAsync();
        var res = await client.PostAsync("/api/subscriptions/price", new { asset = "X", rule = "eq", targetPrice = -1 });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var errors = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.True(errors.TryGetProperty("asset", out _));
        Assert.True(errors.TryGetProperty("rule", out _));
        Assert.True(errors.TryGetProperty("targetPrice", out _));
    }

    [Fact]
    public async Task Create_list_and_delete_pattern_subscription()
    {
        var client = await NewUserAsync();

        var created = await client.PostAsync("/api/subscriptions/pattern",
            new { asset = "ITUB4", pattern = "percent_drop", pct = 3.5, windowSecs = 300 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        Assert.Equal(1, (await client.Http.GetFromJsonAsync<JsonElement>("/api/subscriptions/pattern")).GetArrayLength());
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/subscriptions/pattern/{id}")).StatusCode);
    }

    [Fact]
    public async Task Invalid_pattern_subscription_is_rejected()
    {
        var client = await NewUserAsync();
        var res = await client.PostAsync("/api/subscriptions/pattern", new { asset = "ITUB4", pattern = "consecutive_drops", count = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Users_cannot_see_or_delete_each_others_subscriptions()
    {
        var alice = await NewUserAsync();
        var bob = await NewUserAsync();

        var created = await alice.PostAsync("/api/subscriptions/price", new { asset = "PETR4", rule = "gte", targetPrice = 40 });
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        Assert.Equal(0, (await bob.Http.GetFromJsonAsync<JsonElement>("/api/subscriptions/price")).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync($"/api/subscriptions/price/{id}")).StatusCode);
        Assert.Equal(1, (await alice.Http.GetFromJsonAsync<JsonElement>("/api/subscriptions/price")).GetArrayLength());
    }
}
