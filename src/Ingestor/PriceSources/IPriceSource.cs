namespace Ingestor.PriceSources;

public interface IPriceSource
{
    /// <summary>Value of the quote's <c>source</c> field.</summary>
    string Name { get; }

    /// <summary>Time between two quotes of the same asset.</summary>
    TimeSpan Interval { get; }

    /// <summary>False when the source must not be polled now (e.g. brapi outside trading hours).</summary>
    bool IsAvailableAt(DateTimeOffset now);

    Task<decimal> GetPriceAsync(string asset, CancellationToken ct);
}

/// <summary>A failure reported by the source. Only transient ones are retried.</summary>
public sealed class PriceSourceException(string message, bool transient) : Exception(message)
{
    public bool Transient { get; } = transient;
}
