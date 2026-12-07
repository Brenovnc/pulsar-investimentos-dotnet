using Microsoft.AspNetCore.Identity;

namespace Api.Data;

/// <summary>Account. Identity already carries EmailConfirmed, which Phase 5 (e-mail confirmation) will use.</summary>
public class AppUser : IdentityUser
{
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum PriceRule { Gte, Lte }

public enum EmailFrequency { Immediate, Hourly, Daily }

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

public class EmailPreference
{
    public required string UserId { get; set; }
    public bool Enabled { get; set; } = true;
    public EmailFrequency Frequency { get; set; } = EmailFrequency.Immediate;
}
