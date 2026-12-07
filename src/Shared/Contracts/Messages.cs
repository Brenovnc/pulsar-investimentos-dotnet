namespace Shared.Contracts;

// Wire format: JSON with snake_case property names (see MessageJson).

public static class QuoteSources
{
    public const string Simulated = "simulated";
    public const string Brapi = "brapi";
    public const string Manual = "manual";
}

public static class PriceRules
{
    /// <summary>Fires when the price crosses the target upwards: previous &lt; target &lt;= price.</summary>
    public const string Gte = "gte";
    /// <summary>Fires when the price crosses the target downwards: previous &gt; target &gt;= price.</summary>
    public const string Lte = "lte";
}

/// <summary>Kind of a stored alert or notification: from alerts-price or from alerts-cep.</summary>
public static class AlertKinds
{
    public const string Price = "price";
    public const string Pattern = "pattern";
}

public static class CepPatterns
{
    public const string ConsecutiveDrops = "consecutive_drops";
    public const string ConsecutiveRises = "consecutive_rises";
    public const string PercentDrop = "percent_drop";

    /// <summary>Largest number of consecutive moves a subscription may ask for.</summary>
    public const int MaxCount = 20;

    /// <summary>Largest percent-drop window, in seconds (the cep-worker keeps at least this much history).</summary>
    public const int MaxWindowSecs = 86_400;
}

/// <summary>Value of <c>desired-assets</c> (key = subscription id, price or pattern; empty value = tombstone).</summary>
public sealed record DesiredAsset(string Asset);

/// <summary>Value of <c>cep-subscriptions</c> (key = subscription id; empty value = tombstone).</summary>
public sealed record CepSubscriptionMessage(
    Guid SubscriptionId,
    string UserId,
    string Asset,
    string Pattern,
    int? Count,
    decimal? Pct,
    int? WindowSecs);

/// <summary>Value of <c>raw-opportunities</c> (key = asset).</summary>
public sealed record Quote(
    string QuoteId,
    string Asset,
    decimal Price,
    decimal? PreviousPrice,
    DateTimeOffset Timestamp,
    string Source);

// Both alert kinds share the base fields alert_id, user_id, subscription_id, asset, price, quote_id, timestamp and
// source (of the quote). AlertId = AlertIds.For(subscription id, quote id), so a redelivered quote gives the same id.

/// <summary>Value of <c>alerts-price</c>, written by the Pulsar Function (pulsar_function/alert_function.py).</summary>
public sealed record PriceAlert(
    string AlertId,
    string UserId,
    Guid SubscriptionId,
    string Asset,
    decimal Price,
    string QuoteId,
    DateTimeOffset Timestamp,
    string Source,
    string Rule,
    decimal TargetPrice,
    decimal PreviousPrice);

/// <summary>Value of <c>alerts-cep</c> (key = subscription id).</summary>
public sealed record CepAlert(
    string AlertId,
    string UserId,
    Guid SubscriptionId,
    string Asset,
    decimal Price,
    string QuoteId,
    DateTimeOffset Timestamp,
    string Source,
    string Pattern,
    int? Count,
    decimal? Pct,
    int? WindowSecs,
    // Prices that formed the pattern, oldest first (percent_drop: first price of the window, then the current one).
    IReadOnlyList<decimal> Prices,
    // Only for percent_drop: the drop within the window, in percent.
    decimal? DropPct);

public static class AssetStatuses
{
    /// <summary>Polling started, no quote yet.</summary>
    public const string Starting = "starting";
    public const string Ok = "ok";
    /// <summary>The price source keeps failing (after retries); see FailingSince and LastError.</summary>
    public const string Failing = "failing";
    /// <summary>brapi outside B3 trading hours: no polling until the market opens.</summary>
    public const string MarketClosed = "market_closed";
    /// <summary>The last subscription of the asset was removed.</summary>
    public const string Stopped = "stopped";
}

/// <summary>Value of <c>system-status</c> (key = asset): health of the price source for one asset.</summary>
public sealed record SystemStatusMessage(
    string Asset,
    string Source,
    string Status,
    DateTimeOffset? LastQuoteAt,
    DateTimeOffset? FailingSince,
    string? LastError,
    DateTimeOffset Timestamp,
    // Polling interval of the source: the interface flags a quote older than twice this as late.
    int? IntervalSeconds = null);
