using Microsoft.AspNetCore.Identity;

namespace Api.Data;

/// <summary>
/// Account. Identity's EmailConfirmed decides whether alert e-mails are sent; signing in and creating subscriptions
/// do not need it. E-mail preferences and notifications are in Shared.Notifications (the notifier uses them too).
/// </summary>
public class AppUser : IdentityUser
{
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum PriceRule { Gte, Lte }

public class PriceSubscription
{
    public Guid Id { get; set; }
    public required string UserId { get; set; }
    public required string Asset { get; set; }
    public PriceRule Rule { get; set; }
    public decimal TargetPrice { get; set; }

    /// <summary>Name of the Pulsar Function that evaluates this subscription (deployed in Phase 2).</summary>
    public required string FunctionName { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public class PatternSubscription
{
    public Guid Id { get; set; }
    public required string UserId { get; set; }
    public required string Asset { get; set; }

    /// <summary>One of <see cref="Shared.Contracts.CepPatterns"/>.</summary>
    public required string Pattern { get; set; }

    public int? Count { get; set; }
    public decimal? Pct { get; set; }
    public int? WindowSecs { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>An alert received from alerts-price or alerts-cep, stored once per <see cref="AlertId"/>.</summary>
public class Alert
{
    public long Id { get; set; }

    /// <summary>Deterministic id (subscription + quote) set by the producer; unique, so a redelivery is not stored twice.</summary>
    public required string AlertId { get; set; }

    public required string UserId { get; set; }

    /// <summary>Price or pattern subscription, depending on <see cref="Kind"/>. No foreign key: the history outlives it.</summary>
    public Guid SubscriptionId { get; set; }

    /// <summary>One of <see cref="Shared.Contracts.AlertKinds"/>.</summary>
    public required string Kind { get; set; }

    public required string Asset { get; set; }
    public decimal Price { get; set; }
    public required string QuoteId { get; set; }

    /// <summary>Time of the quote that fired the alert.</summary>
    public DateTimeOffset QuoteTimestamp { get; set; }

    /// <summary>Source of that quote (simulated, brapi, manual).</summary>
    public required string Source { get; set; }

    /// <summary>Kind-specific fields as JSON (camelCase): rule/target for price, pattern parameters for patterns.</summary>
    public required string Details { get; set; }

    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}
