using Api.Pulsar;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Shared.Quotes;
using Testcontainers.PostgreSql;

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

/// <summary>The real API wiring, minus the broker: Pulsar background services removed, publishers and Functions faked.</summary>
public sealed class ApiFactory(string connectionString, int authPermitLimit = 1000, int simulatePermitLimit = 1000)
    : WebApplicationFactory<Program>
{
    public FakeDesiredAssetsPublisher DesiredAssets { get; } = new();
    public FakeQuotePublisher Quotes { get; } = new();
    public FakeCepSubscriptionsPublisher CepSubscriptions { get; } = new();
    public FakePriceFunctions Functions { get; } = new();

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", connectionString);
        builder.UseSetting("APPLY_MIGRATIONS", "true");
        builder.UseSetting("RateLimit:AuthPermitLimit", authPermitLimit.ToString());
        builder.UseSetting("RateLimit:SimulateQuotePermitLimit", simulatePermitLimit.ToString());

        builder.ConfigureTestServices(services =>
        {
            var pulsarServices = services.Where(d => d.ServiceType == typeof(IHostedService)
                && (d.ImplementationType == typeof(PulsarStartup) || d.ImplementationType == typeof(LastQuoteFollower))).ToList();
            foreach (var descriptor in pulsarServices) services.Remove(descriptor);
            services.Replace(ServiceDescriptor.Singleton<IDesiredAssetsPublisher>(DesiredAssets));
            services.Replace(ServiceDescriptor.Singleton<IQuotePublisher>(Quotes));
            services.Replace(ServiceDescriptor.Singleton<ICepSubscriptionsPublisher>(CepSubscriptions));
            services.Replace(ServiceDescriptor.Singleton<IPriceFunctions>(Functions));
        });
    }
}
