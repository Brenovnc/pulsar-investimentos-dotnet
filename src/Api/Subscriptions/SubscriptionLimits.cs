using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Subscriptions;

/// <summary>Most subscriptions one user can have of each kind (MAX_PRICE_SUBSCRIPTIONS, MAX_PATTERN_SUBSCRIPTIONS).</summary>
public record SubscriptionLimits(int PriceSubscriptions, int PatternSubscriptions)
{
    public const int DefaultPriceSubscriptions = 10;
    public const int DefaultPatternSubscriptions = 20;

    public static SubscriptionLimits From(IConfiguration configuration) => new(
        Math.Max(0, configuration.GetValue("MAX_PRICE_SUBSCRIPTIONS", DefaultPriceSubscriptions)),
        Math.Max(0, configuration.GetValue("MAX_PATTERN_SUBSCRIPTIONS", DefaultPatternSubscriptions)));

    /// <summary>
    /// Serializes the creations of one user until the current transaction ends. Without it, two simultaneous requests
    /// could both count "9 of 10" and both insert. The lock is per user, so other users are never held up.
    /// </summary>
    public static Task LockUserAsync(AppDbContext db, string userId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({userId}))", ct);
}
