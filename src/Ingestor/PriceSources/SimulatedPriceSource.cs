using System.Globalization;
using Shared.Contracts;
using Shared.Quotes;

namespace Ingestor.PriceSources;

/// <summary>
/// After a restart the walk continues from the asset's last published quote (the same one used for previous_price).
/// AssetPollers waits for the tracker's replay before the first poll, so that quote is already known here.
/// </summary>
public sealed class SimulatedPriceSource(
    PriceSimulator simulator,
    TimeSpan interval,
    LastQuoteTracker lastQuotes,
    double failureRate = 0,
    Func<double>? random = null) : IPriceSource
{
    private readonly Func<double> _random = random ?? Random.Shared.NextDouble;

    public string Name => QuoteSources.Simulated;

    public TimeSpan Interval => interval;

    public bool IsAvailableAt(DateTimeOffset now) => true;

    public Task<decimal> GetPriceAsync(string asset, CancellationToken ct)
    {
        // Demo of the failure path (SIMULATED_FAILURE_RATE): each attempt fails on its own, so the retries often
        // recover and only a run of failures marks the asset as failing. A failed attempt does not move the walk.
        if (failureRate > 0 && _random() < failureRate)
            throw new PriceSourceException(
                $"simulated failure for {asset} (SIMULATED_FAILURE_RATE={failureRate.ToString(CultureInfo.InvariantCulture)})",
                transient: true);
        return Task.FromResult(simulator.Next(asset, lastQuotes.Get(asset)?.Price));
    }
}
