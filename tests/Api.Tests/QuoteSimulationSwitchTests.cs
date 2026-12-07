using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Config;
using Microsoft.Extensions.Configuration;

namespace Api.Tests;

[Collection("postgres")]
public class QuoteSimulationSwitchTests(PostgresFixture pg)
{
    [Fact]
    public void Is_off_unless_enabled()
    {
        Assert.False(ConfigEndpoints.QuoteSimulationEnabled(new ConfigurationBuilder().Build()));
        Assert.True(ConfigEndpoints.QuoteSimulationEnabled(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ENABLE_QUOTE_SIMULATION"] = "true" }).Build()));
    }

    [Fact]
    public async Task Turned_off_the_endpoint_is_a_404_and_nothing_is_published()
    {
        await using var factory = new ApiFactory(pg.ConnectionString, quoteSimulation: false);
        var client = new ApiClient(factory);
        await client.RegisterAsync($"user{Guid.NewGuid():N}@example.com");
        (await client.PostAsync("/api/subscriptions/price", new { asset = "PETR4", rule = "gte", targetPrice = 100 })).EnsureSuccessStatusCode();

        var res = await client.PostAsync("/api/quotes/simulate", new { asset = "PETR4", price = 10 });

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Empty(factory.Quotes.Quotes);
    }

    [Fact]
    public async Task Turned_off_the_other_quote_endpoints_keep_working()
    {
        await using var factory = new ApiFactory(pg.ConnectionString, quoteSimulation: false);
        var client = new ApiClient(factory);
        await client.RegisterAsync($"user{Guid.NewGuid():N}@example.com");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/quotes/latest")).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Config_endpoint_tells_the_interface(bool enabled)
    {
        await using var factory = new ApiFactory(pg.ConnectionString, quoteSimulation: enabled);
        // Public: the interface reads it before anyone signs in.
        var body = await new ApiClient(factory).Http.GetFromJsonAsync<JsonElement>("/api/config");
        Assert.Equal(enabled, body.GetProperty("quoteSimulationEnabled").GetBoolean());
    }
}
