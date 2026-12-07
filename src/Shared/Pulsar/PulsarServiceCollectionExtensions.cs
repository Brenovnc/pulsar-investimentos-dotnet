using DotPulsar;
using DotPulsar.Abstractions;
using DotPulsar.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shared.Quotes;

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

    /// <summary>Registers <see cref="IQuotePublisher"/> and the last-quote tracking it needs for previous prices.</summary>
    public static IServiceCollection AddQuotePublishing(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<LastQuoteTracker>();
        services.AddHostedService<LastQuoteFollower>();
        services.AddSingleton<IQuotePublisher, PulsarQuotePublisher>();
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
