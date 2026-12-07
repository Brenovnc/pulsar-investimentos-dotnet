using System.Net.Http.Json;
using System.Text.Json;
using Shared.Alerts;
using Shared.Contracts;

namespace Api.Tests;

public static class TestData
{
    public static async Task<ApiClient> NewUserAsync(ApiFactory factory)
    {
        var client = new ApiClient(factory);
        await client.RegisterAsync($"user{Guid.NewGuid():N}@example.com");
        return client;
    }

    public static async Task<Guid> CreatePatternAsync(ApiClient client, object body)
    {
        var res = await client.PostAsync("/api/subscriptions/pattern", body);
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    public static async Task<Guid> CreatePriceAsync(ApiClient client, string asset, string rule = "gte", decimal targetPrice = 40)
    {
        var res = await client.PostAsync("/api/subscriptions/price", new { asset, rule, targetPrice });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    /// <summary>What the cep-worker would publish for a consecutive_drops subscription.</summary>
    public static CepAlert DropsAlert(Guid subscriptionId, string userId, string asset, string quoteId) =>
        new(AlertIds.For(subscriptionId, quoteId), userId, subscriptionId, asset, 37.10m, quoteId, DateTimeOffset.UtcNow,
            QuoteSources.Simulated, CepPatterns.ConsecutiveDrops, 3, null, null, [38.00m, 37.80m, 37.50m, 37.10m], null);

    /// <summary>What the cep-worker would publish for a percent_drop subscription.</summary>
    public static CepAlert PercentDropAlert(Guid subscriptionId, string userId, string asset, string quoteId) =>
        new(AlertIds.For(subscriptionId, quoteId), userId, subscriptionId, asset, 37.10m, quoteId, DateTimeOffset.UtcNow,
            QuoteSources.Simulated, CepPatterns.PercentDrop, null, 2m, 60, [38.00m, 37.10m], 2.37m);

    /// <summary>What a price Function would publish for a gte subscription.</summary>
    public static PriceAlert GteAlert(Guid subscriptionId, string userId, string asset, string quoteId) =>
        new(AlertIds.For(subscriptionId, quoteId), userId, subscriptionId, asset, 40.20m, quoteId, DateTimeOffset.UtcNow,
            QuoteSources.Manual, PriceRules.Gte, 40m, 39.90m);

    /// <summary>A ticker no other test uses (the broker and the hub groups are shared by the tests).</summary>
    public static string UniqueTicker()
    {
        var letters = new string(Guid.NewGuid().ToString("N").Where(char.IsLetter).Take(4).Select(char.ToUpperInvariant).ToArray());
        return letters.PadRight(4, 'X') + "3";
    }
}
