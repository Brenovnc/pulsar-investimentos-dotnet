using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Api.Tests;

[Collection("postgres")]
public class DemoSeedTests(PostgresFixture pg)
{
    private async Task EnsureAsync()
    {
        using var scope = pg.Factory.Services.CreateScope();
        await DemoSeed.EnsureAsync(scope.ServiceProvider, NullLogger.Instance);
    }

    [Fact]
    public async Task The_demo_user_is_confirmed_has_subscriptions_and_is_created_only_once()
    {
        await EnsureAsync();
        await EnsureAsync(); // a second start: nothing new, no duplicate user or subscriptions

        var demo = new ApiClient(pg.Factory);
        await demo.RefreshCsrfAsync();
        var login = await demo.PostAsync("/api/auth/login", new { email = DemoSeed.Email, password = DemoSeed.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var me = await demo.Http.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.True(me.GetProperty("emailConfirmed").GetBoolean());

        var price = await demo.Http.GetFromJsonAsync<JsonElement>("/api/subscriptions/price");
        var pattern = await demo.Http.GetFromJsonAsync<JsonElement>("/api/subscriptions/pattern");
        // Exactly the seeded ones after two starts (the other test only ever deletes a pattern, so 1 or 2 remain).
        Assert.Equal(2, price.GetArrayLength());
        Assert.InRange(pattern.GetArrayLength(), 1, 2);
        Assert.All(price.EnumerateArray(), s => Assert.StartsWith("price-", s.GetProperty("functionName").GetString()));
    }

    [Fact]
    public async Task What_the_demo_user_deleted_does_not_come_back_on_the_next_start()
    {
        await EnsureAsync();
        var demo = new ApiClient(pg.Factory);
        await demo.RefreshCsrfAsync();
        await demo.PostAsync("/api/auth/login", new { email = DemoSeed.Email, password = DemoSeed.Password });

        var pattern = await demo.Http.GetFromJsonAsync<JsonElement>("/api/subscriptions/pattern");
        var id = pattern[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await demo.DeleteAsync($"/api/subscriptions/pattern/{id}")).StatusCode);

        await EnsureAsync();
        var after = await demo.Http.GetFromJsonAsync<JsonElement>("/api/subscriptions/pattern");
        Assert.DoesNotContain(after.EnumerateArray(), s => s.GetProperty("id").GetGuid() == id);
    }

    [Fact]
    public async Task Other_users_do_not_see_the_demo_subscriptions()
    {
        await EnsureAsync();
        var other = await TestData.NewUserAsync(pg.Factory);
        Assert.Equal(0, (await other.Http.GetFromJsonAsync<JsonElement>("/api/subscriptions/price")).GetArrayLength());
        Assert.Equal(0, (await other.Http.GetFromJsonAsync<JsonElement>("/api/subscriptions/pattern")).GetArrayLength());
    }
}
