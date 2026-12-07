using System.Net;
using Api.Alerts;
using Api.Pulsar;
using Api.Realtime;
using DotPulsar;
using DotPulsar.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Shared.Email;
using Shared.Quotes;
using Testcontainers.PostgreSql;
using Testcontainers.Pulsar;

namespace Api.Tests;

/// <summary>One Postgres container shared by all integration tests (each test registers its own user).</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").Build();
    public string ConnectionString => _container.GetConnectionString();
    public ApiFactory Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        Factory = new ApiFactory(ConnectionString);
    }
    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _container.DisposeAsync();
    }
}

[CollectionDefinition("postgres")]
public class PostgresCollection : ICollectionFixture<PostgresFixture>;

/// <summary>Postgres plus a real Pulsar standalone: the API's consumers and relays run against the broker.</summary>
public sealed class PulsarApiFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly PulsarContainer _pulsar = new PulsarBuilder("apachepulsar/pulsar:4.0.14").Build();
    public ApiFactory Factory { get; private set; } = null!;
    public IPulsarClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _pulsar.StartAsync());
        Factory = new ApiFactory(_postgres.GetConnectionString(), pulsarServiceUrl: _pulsar.GetBrokerAddress());
        Client = PulsarClient.Builder().ServiceUrl(new Uri(_pulsar.GetBrokerAddress())).Build();
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await Client.DisposeAsync();
        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _pulsar.DisposeAsync().AsTask());
    }
}

[CollectionDefinition("pulsar")]
public class PulsarCollection : ICollectionFixture<PulsarApiFixture>;

/// <summary>
/// The real API wiring with publishers and Functions faked. Without <paramref name="pulsarServiceUrl"/> every Pulsar
/// background service is removed; with it, the alert consumers and the SignalR relays run against that broker
/// (topic setup and reconciliation stay off).
/// </summary>
/// <param name="quoteSimulation">ENABLE_QUOTE_SIMULATION (on here; the API's own default is off).</param>
/// <param name="remoteIp">Address the test server reports as the connection's: the default is none, which no proxy list trusts.</param>
public sealed class ApiFactory(
    string connectionString, int authPermitLimit = 1000, int simulatePermitLimit = 1000, string? pulsarServiceUrl = null,
    bool quoteSimulation = true, int? maxPriceSubscriptions = null, int? maxPatternSubscriptions = null,
    string? remoteIp = null, string? trustedProxyIps = null)
    : WebApplicationFactory<Program>
{
    public FakeDesiredAssetsPublisher DesiredAssets { get; } = new();
    public FakeQuotePublisher Quotes { get; } = new();
    public FakeCepSubscriptionsPublisher CepSubscriptions { get; } = new();
    public FakePriceFunctions Functions { get; } = new();
    public FakeEmailSender Emails { get; } = new();

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", connectionString);
        builder.UseSetting("APPLY_MIGRATIONS", "true");
        builder.UseSetting("RateLimit:AuthPermitLimit", authPermitLimit.ToString());
        builder.UseSetting("RateLimit:SimulateQuotePermitLimit", simulatePermitLimit.ToString());
        builder.UseSetting("ENABLE_QUOTE_SIMULATION", quoteSimulation ? "true" : "false");
        if (maxPriceSubscriptions is { } price) builder.UseSetting("MAX_PRICE_SUBSCRIPTIONS", price.ToString());
        if (maxPatternSubscriptions is { } pattern) builder.UseSetting("MAX_PATTERN_SUBSCRIPTIONS", pattern.ToString());
        if (trustedProxyIps is not null) builder.UseSetting("TRUSTED_PROXY_IPS", trustedProxyIps);
        if (pulsarServiceUrl is not null) builder.UseSetting("Pulsar:ServiceUrl", pulsarServiceUrl);

        Type[] removed = pulsarServiceUrl is null
            ? [typeof(PulsarStartup), typeof(LastQuoteFollower), typeof(AlertConsumer), typeof(LivePriceRelay), typeof(SystemStatusRelay)]
            : [typeof(PulsarStartup), typeof(LastQuoteFollower)];

        builder.ConfigureTestServices(services =>
        {
            var hosted = services.Where(d => d.ServiceType == typeof(IHostedService) && removed.Contains(d.ImplementationType)).ToList();
            foreach (var descriptor in hosted) services.Remove(descriptor);
            services.Replace(ServiceDescriptor.Singleton<IDesiredAssetsPublisher>(DesiredAssets));
            services.Replace(ServiceDescriptor.Singleton<IQuotePublisher>(Quotes));
            services.Replace(ServiceDescriptor.Singleton<ICepSubscriptionsPublisher>(CepSubscriptions));
            services.Replace(ServiceDescriptor.Singleton<IPriceFunctions>(Functions));
            services.Replace(ServiceDescriptor.Singleton<IEmailSender>(Emails));
            if (remoteIp is not null) services.AddSingleton<IStartupFilter>(new FixedRemoteIp(IPAddress.Parse(remoteIp)));
        });
    }

    /// <summary>The test server has no real connection: this gives it an address, as the first step of the pipeline.</summary>
    private sealed class FixedRemoteIp(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = address;
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
