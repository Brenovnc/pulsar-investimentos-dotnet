using DotPulsar;
using DotPulsar.Abstractions;
using DotPulsar.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Shared.Pulsar;

public static class PulsarServiceCollectionExtensions
{
    /// <summary>Registers the shared <see cref="IPulsarClient"/>, configured from the "Pulsar" section.</summary>
    public static IServiceCollection AddPulsarClient(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<PulsarOptions>(configuration.GetSection(PulsarOptions.Section));

        services.AddSingleton<IPulsarClient>(sp =>
        {
            var options = configuration.GetSection(PulsarOptions.Section).Get<PulsarOptions>() ?? new PulsarOptions();
            return PulsarClient.Builder()
                .ServiceUrl(new Uri(options.ServiceUrl))
                .RetryInterval(TimeSpan.FromSeconds(options.RetryIntervalSeconds))
                .Build();
        });

        return services;
    }

    /// <summary>Starts a background service that logs the broker connection state. Used by the workers until they have real logic.</summary>
    public static IServiceCollection AddPulsarConnectionLogger(this IServiceCollection services, string serviceName)
    {
        services.AddHostedService(sp => new PulsarConnectionLogger(
            sp.GetRequiredService<IPulsarClient>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<PulsarConnectionLogger>>(),
            serviceName));
        return services;
    }
}
