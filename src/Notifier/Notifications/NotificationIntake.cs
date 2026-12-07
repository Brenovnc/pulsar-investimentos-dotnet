using Microsoft.EntityFrameworkCore;
using Notifier.Alerts;
using Notifier.Data;
using Npgsql;
using Polly;
using Polly.Retry;
using Shared.Contracts;
using Shared.Notifications;

namespace Notifier.Notifications;

public enum IntakeResult
{
    /// <summary>Stored; the dispatcher sends it when due.</summary>
    Queued,
    /// <summary>The alert id was already stored (a redelivery): no second e-mail.</summary>
    Duplicate,
    /// <summary>The user or the subscription no longer exists (removed, or a stale Function).</summary>
    UnknownSubscription,
    /// <summary>The user has not confirmed the e-mail address: no alert e-mails.</summary>
    EmailNotConfirmed,
    /// <summary>The user turned alert e-mails off.</summary>
    EmailsDisabled,
    /// <summary>Too old for an immediate e-mail, or from before the period of the next digest (e.g. a backlog after downtime).</summary>
    TooOld,
    /// <summary>Postgres refused the row (not transient); logged and dropped.</summary>
    Rejected,
}

/// <summary>Decides whether an alert becomes an e-mail and, if so, stores it once per alert id.</summary>
public sealed class NotificationIntake(IServiceScopeFactory scopes, NotifierOptions options, TimeProvider time, ILogger<NotificationIntake> logger)
{
    // While Postgres is unreachable the consumer waits here, so the Pulsar message stays unacknowledged.
    private readonly ResiliencePipeline _retry = new ResiliencePipelineBuilder()
        .AddRetry(new RetryStrategyOptions
        {
            // A non-transient Postgres error is a rejected row: retrying would block the topic forever.
            ShouldHandle = new PredicateBuilder().Handle<Exception>(e =>
                e is not OperationCanceledException and not PostgresException { IsTransient: false }),
            MaxRetryAttempts = int.MaxValue,
            Delay = TimeSpan.FromSeconds(1),
            MaxDelay = TimeSpan.FromSeconds(30),
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true,
            OnRetry = args =>
            {
                logger.LogWarning("Storing a notification failed ({Error}); attempt {Attempt} in {Delay}",
                    args.Outcome.Exception?.Message, args.AttemptNumber + 2, args.RetryDelay);
                return ValueTask.CompletedTask;
            },
        })
        .Build();

    /// <summary>
    /// The rules, in order: the subscription must still belong to the user, the e-mail must be confirmed and alert
    /// e-mails must be on. Null means "e-mail it".
    /// </summary>
    public static IntakeResult? ReasonNotToEmail(UserContact? user, bool subscriptionOwned, EmailPreference preference)
    {
        if (user is null || !subscriptionOwned) return IntakeResult.UnknownSubscription;
        if (!user.EmailConfirmed || string.IsNullOrEmpty(user.Email)) return IntakeResult.EmailNotConfirmed;
        if (!preference.Enabled) return IntakeResult.EmailsDisabled;
        return null;
    }

    /// <summary>
    /// Immediate: older than <paramref name="immediateMaxAge"/>. Digest: before the period of the digest due at
    /// <paramref name="due"/>, whose own digest has already gone out; such an alert stays only in the app's history.
    /// </summary>
    public static bool IsTooOld(EmailFrequency frequency, DateTimeOffset quoteTime, DateTimeOffset now, DateTimeOffset due,
        TimeSpan immediateMaxAge) =>
        frequency == EmailFrequency.Immediate
            ? now - quoteTime > immediateMaxAge
            : quoteTime < DigestSchedule.PeriodStart(frequency, due);

    public async Task<IntakeResult> AcceptAsync(IncomingAlert alert, CancellationToken ct)
    {
        try
        {
            var result = await _retry.ExecuteAsync(async t => await TryAcceptAsync(alert, t), ct);
            logger.LogInformation("Alert {AlertId} ({Kind}, {Asset}) for user {UserId}: {Result}",
                alert.AlertId, alert.Kind, alert.Asset, alert.UserId, result);
            return result;
        }
        catch (PostgresException ex)
        {
            logger.LogError(ex, "Dropping alert {AlertId}: Postgres rejected its notification", alert.AlertId);
            return IntakeResult.Rejected;
        }
    }

    private async Task<IntakeResult> TryAcceptAsync(IncomingAlert a, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NotifierDbContext>();

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == a.UserId, ct);
        var owned = a.Kind == AlertKinds.Price
            ? await db.PriceSubscriptions.AnyAsync(s => s.Id == a.SubscriptionId && s.UserId == a.UserId, ct)
            : await db.PatternSubscriptions.AnyAsync(s => s.Id == a.SubscriptionId && s.UserId == a.UserId, ct);
        var preference = await db.EmailPreferences.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == a.UserId, ct)
                         ?? new EmailPreference { UserId = a.UserId };

        if (ReasonNotToEmail(user, owned, preference) is { } reason) return reason;

        var now = time.GetUtcNow();
        var due = DigestSchedule.DueAt(preference.Frequency, now, options.DailyDigestTime);
        if (IsTooOld(preference.Frequency, a.QuoteTimestamp, now, due, options.ImmediateMaxAge)) return IntakeResult.TooOld;

        // ON CONFLICT DO NOTHING: a repeated alert id is skipped atomically, without an error.
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Notifications" ("AlertId", "UserId", "Frequency", "Kind", "Asset", "Price", "QuoteTimestamp",
                                         "Description", "Status", "Attempts", "NextAttemptAt", "CreatedAt")
            VALUES ({a.AlertId}, {a.UserId}, {preference.Frequency.ToString()}, {a.Kind}, {a.Asset}, {a.Price},
                    {a.QuoteTimestamp.ToUniversalTime()}, {a.Description}, {nameof(NotificationStatus.Pending)}, 0, {due}, {now})
            ON CONFLICT ("AlertId") DO NOTHING
            """, ct);
        return inserted == 0 ? IntakeResult.Duplicate : IntakeResult.Queued;
    }
}
