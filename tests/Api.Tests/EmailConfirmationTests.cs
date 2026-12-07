using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Api.Tests;

[Collection("postgres")]
public partial class EmailConfirmationTests(PostgresFixture pg)
{
    private static string NewEmail() => $"user{Guid.NewGuid():N}@example.com";

    [GeneratedRegex(@"https?://\S+/api/auth/confirm-email\?\S+")]
    private static partial Regex ConfirmationLink();

    private string LinkFor(string email)
    {
        var message = pg.Factory.Emails.To(email).Last();
        return new Uri(ConfirmationLink().Match(message.Text).Value).PathAndQuery;
    }

    private static async Task<bool> EmailConfirmedAsync(ApiClient client) =>
        (await client.Http.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("emailConfirmed").GetBoolean();

    [Fact]
    public async Task Registering_sends_a_link_that_confirms_the_e_mail()
    {
        var client = new ApiClient(pg.Factory);
        var email = NewEmail();
        await client.RegisterAsync(email);

        var message = Assert.Single(pg.Factory.Emails.To(email));
        Assert.Equal("Confirme seu e-mail no Pulsar Investimentos", message.Subject);
        Assert.Contains("Confirmar e-mail", message.Html);
        Assert.False(await EmailConfirmedAsync(client));

        var res = await client.GetAsync(LinkFor(email));
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/?emailConfirmed=ok", res.Headers.Location?.OriginalString);
        Assert.True(await EmailConfirmedAsync(client));

        // Opening the link again is harmless.
        Assert.Equal("/?emailConfirmed=ok", (await client.GetAsync(LinkFor(email))).Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task A_tampered_link_does_not_confirm()
    {
        var client = new ApiClient(pg.Factory);
        var email = NewEmail();
        await client.RegisterAsync(email);

        var res = await client.GetAsync(LinkFor(email).Replace("code=", "code=x"));
        Assert.Equal("/?emailConfirmed=invalid", res.Headers.Location?.OriginalString);
        Assert.False(await EmailConfirmedAsync(client));
    }

    [Fact]
    public async Task An_unconfirmed_user_signs_in_and_creates_subscriptions()
    {
        var email = NewEmail();
        await new ApiClient(pg.Factory).RegisterAsync(email);

        var client = new ApiClient(pg.Factory);
        var login = await client.PostAsync("/api/auth/login", new { email, password = "password123" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.False((await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("emailConfirmed").GetBoolean());
        Assert.NotEqual(Guid.Empty, await TestData.CreatePriceAsync(client, "PETR4"));
    }

    [Fact]
    public async Task Resending_sends_a_new_link_until_the_e_mail_is_confirmed()
    {
        var client = new ApiClient(pg.Factory);
        var email = NewEmail();
        await client.RegisterAsync(email);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/resend-confirmation")).StatusCode);
        Assert.Equal(2, pg.Factory.Emails.To(email).Count);

        await client.GetAsync(LinkFor(email));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/auth/resend-confirmation")).StatusCode);
        Assert.Equal(2, pg.Factory.Emails.To(email).Count);
    }

    [Fact]
    public async Task Resending_requires_a_session()
    {
        var res = await new ApiClient(pg.Factory).PostAsync("/api/auth/resend-confirmation");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Registration_works_even_when_the_e_mail_cannot_be_sent()
    {
        // A separate factory: the failing sender must not affect the other tests.
        await using var factory = new ApiFactory(pg.ConnectionString);
        factory.Emails.Failing = true;
        var client = new ApiClient(factory);
        await client.RegisterAsync(NewEmail());

        Assert.False(await EmailConfirmedAsync(client));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsync("/api/auth/resend-confirmation")).StatusCode);
    }
}
