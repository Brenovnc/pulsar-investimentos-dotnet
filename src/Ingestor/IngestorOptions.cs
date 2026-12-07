using System.Globalization;
using Shared.Contracts;

namespace Ingestor;

/// <summary>Read from flat environment variables (PRICE_SOURCE, SIMULATED_*, BRAPI_*), with local defaults.</summary>
public sealed class IngestorOptions
{
    public string PriceSource { get; init; } = QuoteSources.Simulated;

    public TimeSpan SimulatedInterval { get; init; } = TimeSpan.FromSeconds(5);
    /// <summary>Makes the simulated sequence reproducible; null = different on each run.</summary>
    public int? SimulatedSeed { get; init; }
    /// <summary>Demo only: fraction (0 to 1) of simulated price queries that fail.</summary>
    public double SimulatedFailureRate { get; init; }

    /// <summary>Optional: brapi's test tickers (PETR4, VALE3, ITUB4, MGLU3) work without one.</summary>
    public string? BrapiToken { get; init; }
    public TimeSpan BrapiInterval { get; init; } = TimeSpan.FromSeconds(300);
    public bool BrapiMarketHoursOnly { get; init; } = true;
    /// <summary>B3 local time (UTC-3).</summary>
    public TimeOnly BrapiMarketOpen { get; init; } = new(10, 0);
    public TimeOnly BrapiMarketClose { get; init; } = new(17, 0);

    public static IngestorOptions FromConfiguration(IConfiguration config)
    {
        var source = (config["PRICE_SOURCE"] ?? QuoteSources.Simulated).Trim().ToLowerInvariant();
        if (source is not (QuoteSources.Simulated or QuoteSources.Brapi))
            throw new InvalidOperationException($"PRICE_SOURCE must be '{QuoteSources.Simulated}' or '{QuoteSources.Brapi}', not '{source}'.");

        return new IngestorOptions
        {
            PriceSource = source,
            SimulatedInterval = Seconds(config, "SIMULATED_INTERVAL_SECONDS", 5),
            SimulatedSeed = string.IsNullOrWhiteSpace(config["SIMULATED_SEED"]) ? null : int.Parse(config["SIMULATED_SEED"]!, CultureInfo.InvariantCulture),
            SimulatedFailureRate = FailureRate(config),
            BrapiToken = string.IsNullOrWhiteSpace(config["BRAPI_TOKEN"]) ? null : config["BRAPI_TOKEN"]!.Trim(),
            BrapiInterval = Seconds(config, "BRAPI_INTERVAL_SECONDS", 300),
            BrapiMarketHoursOnly = config.GetValue("BRAPI_MARKET_HOURS_ONLY", true),
            BrapiMarketOpen = Time(config, "BRAPI_MARKET_OPEN", new TimeOnly(10, 0)),
            BrapiMarketClose = Time(config, "BRAPI_MARKET_CLOSE", new TimeOnly(17, 0)),
        };
    }

    private static TimeSpan Seconds(IConfiguration config, string key, int fallback)
    {
        var seconds = config.GetValue(key, fallback);
        if (seconds < 1) throw new InvalidOperationException($"{key} must be at least 1.");
        return TimeSpan.FromSeconds(seconds);
    }

    private static double FailureRate(IConfiguration config)
    {
        var text = config["SIMULATED_FAILURE_RATE"];
        if (string.IsNullOrWhiteSpace(text)) return 0;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var rate) || rate is < 0 or > 1)
            throw new InvalidOperationException($"SIMULATED_FAILURE_RATE must be a number from 0 to 1 (e.g. 0.5), not '{text}'.");
        return rate;
    }

    private static TimeOnly Time(IConfiguration config, string key, TimeOnly fallback) =>
        string.IsNullOrWhiteSpace(config[key]) ? fallback : TimeOnly.Parse(config[key]!, CultureInfo.InvariantCulture);
}
