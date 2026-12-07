using Api.Subscriptions;

namespace Api.Config;

/// <summary>What the interface needs to know about this deployment before it draws anything.</summary>
public record AppConfigResponse(bool QuoteSimulationEnabled, SubscriptionLimits Limits);

public static class ConfigEndpoints
{
    /// <summary>ENABLE_QUOTE_SIMULATION: "Simular cotação" publishes manual quotes that every user of the asset sees.</summary>
    public static bool QuoteSimulationEnabled(IConfiguration configuration) =>
        configuration.GetValue("ENABLE_QUOTE_SIMULATION", false);

    public static void MapConfigEndpoints(this IEndpointRouteBuilder app)
    {
        // Public and harmless: it is read before sign-in and holds no user data.
        app.MapGet("/api/config", (IConfiguration configuration, SubscriptionLimits limits) =>
            new AppConfigResponse(QuoteSimulationEnabled(configuration), limits));
    }
}
