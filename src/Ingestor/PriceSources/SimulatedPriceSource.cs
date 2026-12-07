using Shared.Contracts;
using Shared.Quotes;

namespace Ingestor.PriceSources;

/// <summary>
/// After a restart the walk continues from the asset's last published quote (the same one used for previous_price).
/// AssetPollers waits for the tracker's replay before the first poll, so that quote is already known here.
/// </summary>
public sealed class SimulatedPriceSource(PriceSimulator simulator, TimeSpan interval, LastQuoteTracker lastQuotes) : IPriceSource
{
    public string Name => QuoteSources.Simulated;

    public TimeSpan Interval => interval;

    public bool IsAvailableAt(DateTimeOffset now) => true;

    public Task<decimal> GetPriceAsync(string asset, CancellationToken ct) =>
        Task.FromResult(simulator.Next(asset, lastQuotes.Get(asset)?.Price));
}
