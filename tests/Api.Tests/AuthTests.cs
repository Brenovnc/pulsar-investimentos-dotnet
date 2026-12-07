using System.Net;

namespace Api.Tests;

[Collection("postgres")]
public class AuthTests(PostgresFixture pg)
{

    private static string NewEmail() => $"user{Guid.NewGuid():N}@example.com";

    private ApiClient NewClient() => new(pg.Factory);

    [Fact]
    public async Task Register_signs_in_and_me_works()
    {
        var client = NewClient();
        var email = NewEmail();
        await client.RegisterAsync(email);

        var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Contains(email, await me.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Short_password_is_rejected()
    {
        var client = NewClient();
        var res = await client.PostAsync("/api/auth/register", new { email = NewEmail(), password = "short12" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("password", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Duplicate_email_is_rejected()
    {
        var client = NewClient();
        var email = NewEmail();
        await client.RegisterAsync(email);
        var other = NewClient();
        var res = await other.PostAsync("/api/auth/register", new { email, password = "password123" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Login_logout_cycle()
    {
        var email = NewEmail();
        await NewClient().RegisterAsync(email);

        var client = NewClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);

        var login = await client.PostAsync("/api/auth/login", new { email, password = "password123" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);

        var logout = await client.PostAsync("/api/auth/logout");
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Wrong_password_gives_the_same_answer_as_unknown_user()
    {
        var email = NewEmail();
        await NewClient().RegisterAsync(email);

        var client = NewClient();
        var wrong = await client.PostAsync("/api/auth/login", new { email, password = "wrong-password" });
        var unknown = await client.PostAsync("/api/auth/login", new { email = NewEmail(), password = "password123" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(await wrong.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Account_is_locked_after_repeated_failures()
    {
        var email = NewEmail();
        await NewClient().RegisterAsync(email);

        var client = NewClient();
        for (var i = 0; i < 5; i++)
            await client.PostAsync("/api/auth/login", new { email, password = "wrong-password" });

        // Even the right password is refused while locked out.
        var res = await client.PostAsync("/api/auth/login", new { email, password = "password123" });
        Assert.Equal(HttpStatusCode.TooManyRequests, res.StatusCode);
    }

    [Fact]
    public async Task Post_without_csrf_token_is_rejected()
    {
        var client = NewClient();
        var res = await client.PostAsync("/api/auth/register", new { email = NewEmail(), password = "password123" }, withCsrf: false);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Auth_cookie_is_http_only()
    {
        var client = NewClient();
        var res = await client.PostAsync("/api/auth/register", new { email = NewEmail(), password = "password123" });
        var cookies = res.Headers.GetValues("Set-Cookie").ToList();
        Assert.Contains(cookies, c => c.StartsWith("pulsar.auth=") && c.Contains("httponly", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Login_attempts_are_rate_limited()
    {
        var client = new ApiClient(new ApiFactory(pg.ConnectionString, authPermitLimit: 3));
        var email = NewEmail();
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
            codes.Add((await client.PostAsync("/api/auth/login", new { email, password = "password123" })).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, codes[^1]);
        Assert.DoesNotContain(HttpStatusCode.TooManyRequests, codes.Take(3));
    }
}
