using System.Net;
using Api.Network;
using Microsoft.Extensions.Configuration;

namespace Api.Tests;

public class TrustedProxiesTests
{
    private static Microsoft.AspNetCore.Builder.ForwardedHeadersOptions Options(params (string, string)[] settings) =>
        TrustedProxies.Options(new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(s => s.Item1, s => (string?)s.Item2)).Build());

    private static bool Trusts(Microsoft.AspNetCore.Builder.ForwardedHeadersOptions options, string ip)
    {
        var address = IPAddress.Parse(ip);
        return options.KnownProxies.Contains(address) || options.KnownIPNetworks.Any(n => n.Contains(address));
    }

    [Theory]
    [InlineData("172.18.0.5", true)]   // compose network
    [InlineData("172.31.255.1", true)]
    [InlineData("192.168.0.30", false)] // a machine of the LAN: not trusted unless listed
    [InlineData("10.0.0.7", false)]
    [InlineData("203.0.113.9", false)]
    [InlineData("127.0.0.1", false)]
    public void Default_trusts_only_the_docker_private_networks(string ip, bool trusted) =>
        Assert.Equal(trusted, Trusts(Options(), ip));

    [Fact]
    public void The_frontend_machine_is_added_by_ip_and_the_networks_can_be_replaced()
    {
        var options = Options(("TRUSTED_PROXY_IPS", "192.168.0.30, 192.168.0.31"), ("TRUSTED_PROXY_NETWORKS", "10.1.0.0/16"));
        Assert.True(Trusts(options, "192.168.0.30"));
        Assert.True(Trusts(options, "192.168.0.31"));
        Assert.True(Trusts(options, "10.1.2.3"));
        Assert.False(Trusts(options, "192.168.0.32"));
        Assert.False(Trusts(options, "172.18.0.5")); // replaced, not merged
    }

    [Theory]
    [InlineData("TRUSTED_PROXY_NETWORKS", "172.16.0.0")]
    [InlineData("TRUSTED_PROXY_NETWORKS", "banana")]
    [InlineData("TRUSTED_PROXY_IPS", "192.168.0.300")]
    public void A_malformed_value_stops_the_startup_instead_of_trusting_nothing_silently(string key, string value) =>
        Assert.Throws<InvalidOperationException>(() => Options((key, value)));
}

[Collection("postgres")]
public class ForwardedHeadersTests(PostgresFixture pg)
{
    private const int AttemptLimit = 2;

    /// <summary>Failed sign-ins, each claiming its own X-Forwarded-For (or all the same one); returns the status codes.</summary>
    private static async Task<List<HttpStatusCode>> AttemptsAsync(ApiFactory factory, Func<int, string> forwardedFor, int count = 4)
    {
        var client = new ApiClient(factory);
        await client.RefreshCsrfAsync();
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < count; i++)
        {
            client.Http.DefaultRequestHeaders.Remove("X-Forwarded-For");
            client.Http.DefaultRequestHeaders.Add("X-Forwarded-For", forwardedFor(i));
            codes.Add((await client.PostAsync("/api/auth/login", new { email = "nobody@example.com", password = "wrong-password" })).StatusCode);
        }
        return codes;
    }

    [Fact]
    public async Task A_forged_forwarded_ip_from_an_untrusted_sender_does_not_dodge_the_limit()
    {
        // The API port is reachable from the LAN: the sender is not the frontend's nginx.
        await using var factory = new ApiFactory(pg.ConnectionString, authPermitLimit: AttemptLimit, remoteIp: "203.0.113.9");

        var codes = await AttemptsAsync(factory, i => $"198.51.100.{i + 1}");

        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests], codes);
    }

    [Fact]
    public async Task A_trusted_proxy_gets_the_client_ip_from_the_header()
    {
        // The compose network: nginx next to the API. Each client address has its own budget...
        await using var factory = new ApiFactory(pg.ConnectionString, authPermitLimit: AttemptLimit, remoteIp: "172.18.0.5");

        var distinct = await AttemptsAsync(factory, i => $"198.51.100.{i + 1}");
        Assert.All(distinct, c => Assert.Equal(HttpStatusCode.Unauthorized, c));

        // ...and one client address is limited, whatever the proxy's own address.
        var same = await AttemptsAsync(factory, _ => "198.51.100.99");
        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests], same);
    }

    [Fact]
    public async Task The_frontend_machine_is_trusted_only_when_listed()
    {
        await using var notListed = new ApiFactory(pg.ConnectionString, authPermitLimit: AttemptLimit, remoteIp: "192.168.0.30");
        Assert.Contains(HttpStatusCode.TooManyRequests, await AttemptsAsync(notListed, i => $"198.51.100.{i + 1}"));

        await using var listed = new ApiFactory(pg.ConnectionString, authPermitLimit: AttemptLimit, remoteIp: "192.168.0.30",
            trustedProxyIps: "192.168.0.30");
        Assert.All(await AttemptsAsync(listed, i => $"198.51.100.{i + 1}"), c => Assert.Equal(HttpStatusCode.Unauthorized, c));
    }
}
