namespace Shared.Contracts;

// Wire format: JSON with snake_case property names (see MessageJson).

public static class QuoteSources
{
    public const string Simulated = "simulated";
    public const string Brapi = "brapi";
    public const string Manual = "manual";
}

public static class CepPatterns
{
    public const string ConsecutiveDrops = "consecutive_drops";
    public const string ConsecutiveRises = "consecutive_rises";
    public const string PercentDrop = "percent_drop";
}

/// <summary>Value of <c>desired-assets</c> (key = price subscription id; empty value = tombstone).</summary>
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

/// <summary>Value of <c>alerts-price</c> and <c>alerts-cep</c>. AlertId is deterministic (subscription + quote id).</summary>
public sealed record AlertMessage(
    string AlertId,
    string UserId,
    Guid SubscriptionId,
    string Asset,
    string Message,
    decimal Price,
    string QuoteId,
    DateTimeOffset Timestamp);

/// <summary>Value of <c>system-status</c> (key = asset): health of the price source.</summary>
public sealed record SystemStatusMessage(
    string Asset,
    string Source,
    bool Healthy,
    DateTimeOffset? LastQuoteAt,
    string? Error,
    DateTimeOffset Timestamp);
