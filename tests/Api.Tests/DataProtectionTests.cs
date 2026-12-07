using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

/// <summary>The Data Protection key ring lives in Postgres, so a new API instance (a recreated container) keeps sessions and links.</summary>
[Collection("postgres")]
public partial class DataProtectionTests(PostgresFixture pg)
{
    [GeneratedRegex(@"https?://\S+/api/auth/confirm-email\?\S+")]
    private static partial Regex ConfirmationLink();

    [Fact]
    public async Task A_new_api_instance_accepts_the_session_and_the_confirmation_link_of_the_previous_one()
    {
        var email = $"user{Guid.NewGuid():N}@example.com";
        var before = new ApiClient(pg.Factory);
        await before.RegisterAsync(email);
        var link = new Uri(ConfirmationLink().Match(pg.Factory.Emails.To(email).Last().Text).Value).PathAndQuery;

        using (var scope = pg.Factory.Services.CreateScope())
        {
            var keys = await scope.ServiceProvider.GetRequiredService<AppDbContext>().DataProtectionKeys.ToListAsync();
            Assert.Contains(keys, k => k.Xml!.Contains("<key "));
        }

        await using var recreated = new ApiFactory(pg.ConnectionString);
        var after = new ApiClient(recreated);
        after.Cookies.Add(before.Cookies.GetAllCookies());

        var me = await after.Http.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(email, me.GetProperty("email").GetString());

        var res = await after.GetAsync(link);
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/?emailConfirmed=ok", res.Headers.Location?.OriginalString);
    }
}
