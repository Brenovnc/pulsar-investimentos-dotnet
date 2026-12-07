using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Alerts;
using Api.Data;
using Microsoft.Extensions.DependencyInjection;
using Shared.Alerts;
using Shared.Contracts;
using Shared.Quotes;
using static Api.Tests.TestData;

namespace Api.Tests;

/// <summary>Hub access, alert history and latest prices, without a broker (alerts written through AlertStore).</summary>
[Collection("postgres")]
public class AlertsAndHubTests(PostgresFixture pg)
{
    private AlertStore Store => pg.Factory.Services.GetRequiredService<AlertStore>();

    private static Alert ToEntity(CepAlert a) => new()
    {
        AlertId = a.AlertId, UserId = a.UserId, SubscriptionId = a.SubscriptionId, Kind = AlertKinds.Pattern, Asset = a.Asset,
        Price = a.Price, QuoteId = a.QuoteId, QuoteTimestamp = a.Timestamp, Source = a.Source, Details = """{"pattern":"consecutive_drops"}""",
    };

    [Fact]
    public async Task The_hub_requires_a_session()
    {
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => MarketHubClient.ConnectAsync(pg.Factory, session: null));
        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
    }

    [Fact]
    public async Task The_hub_refuses_another_origin()
    {
        var user = await NewUserAsync(pg.Factory);
        async Task<HttpStatusCode> NegotiateFrom(string origin)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/hubs/market/negotiate?negotiateVersion=1");
            req.Headers.Add("Origin", origin);
            return (await user.Http.SendAsync(req)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.Forbidden, await NegotiateFrom("http://localhost:5555"));
        Assert.Equal(HttpStatusCode.Forbidden, await NegotiateFrom("https://evil.example"));
        Assert.Equal(HttpStatusCode.OK, await NegotiateFrom("http://localhost"));
    }

    [Fact]
    public async Task A_connection_joins_the_groups_of_the_assets_its_user_monitors()
    {
        var user = await NewUserAsync(pg.Factory);
        await CreatePriceAsync(user, "VALE3");
        await CreatePatternAsync(user, new { asset = "PETR4", pattern = "consecutive_drops", count = 3 });
        await CreatePriceAsync(user, "PETR4", "lte", 30);

        await using var hub = await MarketHubClient.ConnectAsync(pg.Factory, user);
        Assert.Equal(["PETR4", "VALE3"], hub.ReadyAssets);
    }

    [Fact]
    public async Task Repeated_alert_ids_are_stored_once_and_unknown_subscriptions_are_dropped()
    {
        var user = await NewUserAsync(pg.Factory);
        var userId = await user.UserIdAsync();
        var sub = await CreatePatternAsync(user, new { asset = "PETR4", pattern = "consecutive_drops", count = 3 });

        Assert.NotNull(await Store.SaveAsync(ToEntity(DropsAlert(sub, userId, "PETR4", "q1")), default));
        Assert.Null(await Store.SaveAsync(ToEntity(DropsAlert(sub, userId, "PETR4", "q1")), default));
        Assert.Null(await Store.SaveAsync(ToEntity(DropsAlert(Guid.NewGuid(), userId, "PETR4", "q1")), default));

        var history = await user.Http.GetFromJsonAsync<JsonElement>("/api/alerts");
        Assert.Equal(1, history.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task History_is_paginated_filtered_by_subscription_and_private()
    {
        var user = await NewUserAsync(pg.Factory);
        var other = await NewUserAsync(pg.Factory);
        var userId = await user.UserIdAsync();
        var drops = await CreatePatternAsync(user, new { asset = "PETR4", pattern = "consecutive_drops", count = 3 });
        var rises = await CreatePatternAsync(user, new { asset = "PETR4", pattern = "consecutive_rises", count = 3 });
        for (var i = 1; i <= 3; i++) await Store.SaveAsync(ToEntity(DropsAlert(drops, userId, "PETR4", $"q{i}")), default);
        await Store.SaveAsync(ToEntity(DropsAlert(rises, userId, "PETR4", "q9")), default);

        var page2 = await user.Http.GetFromJsonAsync<JsonElement>("/api/alerts?page=2&pageSize=3");
        Assert.Equal(4, page2.GetProperty("total").GetInt32());
        Assert.Single(page2.GetProperty("items").EnumerateArray().ToList());

        var filtered = await user.Http.GetFromJsonAsync<JsonElement>($"/api/alerts?subscriptionId={drops}");
        Assert.Equal(3, filtered.GetProperty("total").GetInt32());
        Assert.All(filtered.GetProperty("items").EnumerateArray(), a => Assert.Equal(drops, a.GetProperty("subscriptionId").GetGuid()));

        Assert.Equal(0, (await other.Http.GetFromJsonAsync<JsonElement>("/api/alerts")).GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await user.GetAsync("/api/alerts?pageSize=101")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.GetAsync("/api/alerts?page=0")).StatusCode);
    }

    [Fact]
    public async Task Marking_as_read_works_only_for_the_owner_and_keeps_the_first_read_time()
    {
        var user = await NewUserAsync(pg.Factory);
        var other = await NewUserAsync(pg.Factory);
        var userId = await user.UserIdAsync();
        var sub = await CreatePatternAsync(user, new { asset = "PETR4", pattern = "consecutive_drops", count = 3 });
        var alert = DropsAlert(sub, userId, "PETR4", "q1");
        await Store.SaveAsync(ToEntity(alert), default);

        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"/api/alerts/{alert.AlertId}/read")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsync($"/api/alerts/{alert.AlertId}/read")).StatusCode);
        var readAt = (await user.Http.GetFromJsonAsync<JsonElement>("/api/alerts")).GetProperty("items")[0].GetProperty("readAt").GetDateTimeOffset();

        await Task.Delay(20);
        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsync($"/api/alerts/{alert.AlertId}/read")).StatusCode);
        var again = (await user.Http.GetFromJsonAsync<JsonElement>("/api/alerts")).GetProperty("items")[0].GetProperty("readAt").GetDateTimeOffset();
        Assert.Equal(readAt, again);
        Assert.Equal(HttpStatusCode.NotFound, (await user.PostAsync("/api/alerts/nope/read")).StatusCode);
    }

    [Fact]
    public async Task Unread_count_covers_all_of_the_users_unread_alerts()
    {
        var user = await NewUserAsync(pg.Factory);
        var other = await NewUserAsync(pg.Factory);
        var userId = await user.UserIdAsync();
        var sub = await CreatePatternAsync(user, new { asset = "PETR4", pattern = "consecutive_drops", count = 3 });
        for (var i = 1; i <= 12; i++) await Store.SaveAsync(ToEntity(DropsAlert(sub, userId, "PETR4", $"q{i}")), default);

        async Task<int> UnreadOf(ApiClient u) =>
            (await u.Http.GetFromJsonAsync<JsonElement>("/api/alerts/unread-count")).GetProperty("count").GetInt32();

        Assert.Equal(12, await UnreadOf(user));
        await user.PostAsync($"/api/alerts/{AlertIds.For(sub, "q3")}/read");
        Assert.Equal(11, await UnreadOf(user));
        Assert.Equal(0, await UnreadOf(other));
    }

    [Fact]
    public async Task Latest_quotes_cover_only_the_monitored_assets_that_have_a_quote()
    {
        string monitored = UniqueTicker(), notYetQuoted = UniqueTicker(), notMonitored = UniqueTicker();
        var tracker = pg.Factory.Services.GetRequiredService<LastQuoteTracker>();
        tracker.Observe(new Quote("a", monitored, 10m, null, DateTimeOffset.UtcNow.AddSeconds(-5), QuoteSources.Simulated));
        tracker.Observe(new Quote("b", monitored, 10.5m, 10m, DateTimeOffset.UtcNow, QuoteSources.Simulated));
        tracker.Observe(new Quote("c", notMonitored, 99m, null, DateTimeOffset.UtcNow, QuoteSources.Simulated));

        var user = await NewUserAsync(pg.Factory);
        await CreatePriceAsync(user, monitored);
        await CreatePatternAsync(user, new { asset = notYetQuoted, pattern = "consecutive_drops", count = 3 });

        var latest = await user.Http.GetFromJsonAsync<JsonElement>("/api/quotes/latest");
        var quote = Assert.Single(latest.EnumerateArray().ToList());
        Assert.Equal(monitored, quote.GetProperty("asset").GetString());
        Assert.Equal(10.5m, quote.GetProperty("price").GetDecimal());
        Assert.Equal(10m, quote.GetProperty("previousPrice").GetDecimal());
    }
}
