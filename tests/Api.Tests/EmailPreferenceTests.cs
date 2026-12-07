using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shared.Notifications;

namespace Api.Tests;

[Collection("postgres")]
public class EmailPreferenceTests(PostgresFixture pg)
{
    private const string Url = "/api/preferences/email";

    private static async Task<(bool Enabled, string Frequency)> ReadAsync(HttpResponseMessage res)
    {
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        return (json.GetProperty("enabled").GetBoolean(), json.GetProperty("frequency").GetString()!);
    }

    [Fact]
    public async Task Defaults_are_enabled_and_immediate()
    {
        var user = await TestData.NewUserAsync(pg.Factory);
        Assert.Equal((true, "immediate"), await ReadAsync(await user.GetAsync(Url)));
    }

    [Fact]
    public async Task Preferences_are_saved_and_read_back()
    {
        var user = await TestData.NewUserAsync(pg.Factory);

        var put = await user.SendAsync(HttpMethod.Put, Url, new { enabled = true, frequency = "hourly" });
        Assert.Equal((true, "hourly"), await ReadAsync(put));
        await user.SendAsync(HttpMethod.Put, Url, new { enabled = false, frequency = "Daily" });
        Assert.Equal((false, "daily"), await ReadAsync(await user.GetAsync(Url)));

        // Stored in the row the notifier reads.
        using var scope = pg.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = await user.UserIdAsync();
        var row = await db.EmailPreferences.SingleAsync(p => p.UserId == userId);
        Assert.Equal((false, EmailFrequency.Daily), (row.Enabled, row.Frequency));
    }

    [Fact]
    public async Task Preferences_belong_to_each_user()
    {
        var alice = await TestData.NewUserAsync(pg.Factory);
        var bob = await TestData.NewUserAsync(pg.Factory);

        await alice.SendAsync(HttpMethod.Put, Url, new { enabled = false, frequency = "daily" });

        Assert.Equal((false, "daily"), await ReadAsync(await alice.GetAsync(Url)));
        Assert.Equal((true, "immediate"), await ReadAsync(await bob.GetAsync(Url))); // bob still has the defaults

        await bob.SendAsync(HttpMethod.Put, Url, new { enabled = true, frequency = "hourly" });
        Assert.Equal((false, "daily"), await ReadAsync(await alice.GetAsync(Url)));
    }

    [Theory]
    [InlineData("weekly", true)]
    [InlineData(null, true)]
    [InlineData("hourly", null)]
    public async Task Invalid_preferences_are_rejected(string? frequency, bool? enabled)
    {
        var user = await TestData.NewUserAsync(pg.Factory);
        var res = await user.SendAsync(HttpMethod.Put, Url, new { enabled, frequency });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Preferences_require_a_session()
    {
        var client = new ApiClient(pg.Factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(HttpMethod.Put, Url, new { enabled = true, frequency = "daily" })).StatusCode);
    }
}
