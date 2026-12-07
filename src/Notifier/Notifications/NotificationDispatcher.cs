using Microsoft.EntityFrameworkCore;
using Notifier.Data;
using Shared.Email;
using Shared.Notifications;

namespace Notifier.Notifications;

/// <summary>
/// The clock of the notifier: every poll interval it sends the pending notifications that are due. Immediate ones go
/// one per e-mail; hourly and daily ones become one digest per user, grouped by asset. A failed send keeps the rows
/// pending and moves them to a later attempt (15 s, 30 s, 1 min… up to 30 min), until <see cref="NotifierOptions.RetryLimit"/>
/// after the first failure: then they become Failed, with the last error, and are not tried again.
/// </summary>
public sealed class NotificationDispatcher(
    IServiceScopeFactory scopes, IEmailSender sender, EmailOptions email, NotifierOptions options, TimeProvider time,
    ILogger<NotificationDispatcher> logger) : BackgroundService
{
    public static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(30);
    private const int BatchSize = 200;

    // Any constant shared by every notifier instance: only the instance holding this Postgres lock sends,
    // so a second instance cannot send the same e-mails.
    private const long LockKey = 7_425_001;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.PollInterval, time);
        try
        {
            do
            {
                try
                {
                    await DispatchDueAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "Dispatching notifications failed; trying again in {Interval}", options.PollInterval);
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    public static TimeSpan RetryDelay(int attempts) =>
        TimeSpan.FromTicks(Math.Min(MaxRetryDelay.Ticks, FirstRetryDelay.Ticks * (1L << Math.Clamp(attempts - 1, 0, 20))));

    /// <summary>Sends what is due now; returns the number of e-mails sent.</summary>
    public async Task<int> DispatchDueAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NotifierDbContext>();

        // A session lock belongs to its connection: keep one open for the whole round.
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            if (!await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_lock({LockKey}) AS \"Value\"").SingleAsync(ct))
                return 0;
            try
            {
                return await SendDueAsync(db, ct);
            }
            finally
            {
                await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock({LockKey})", CancellationToken.None);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private async Task<int> SendDueAsync(NotifierDbContext db, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var due = await db.Notifications
            .Where(n => n.Status == NotificationStatus.Pending && n.NextAttemptAt <= now)
            .OrderBy(n => n.NextAttemptAt).ThenBy(n => n.Id)
            .Take(BatchSize)
            .ToListAsync(ct);
        if (due.Count == 0) return 0;

        var userIds = due.Select(n => n.UserId).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
        var preferences = await db.EmailPreferences.AsNoTracking().Where(p => userIds.Contains(p.UserId)).ToDictionaryAsync(p => p.UserId, ct);

        var sent = 0;
        foreach (var batch in EmailBatches(due))
        {
            var first = batch[0];
            users.TryGetValue(first.UserId, out var user);
            preferences.TryGetValue(first.UserId, out var preference);

            if (user is not { EmailConfirmed: true, Email: { Length: > 0 } address } || preference is { Enabled: false })
            {
                // Turned off after the alert was queued (a digest waiting for its time, or a retry).
                foreach (var n in batch)
                {
                    n.Status = NotificationStatus.Cancelled;
                    n.LastError = "Alert e-mails turned off";
                }
                await db.SaveChangesAsync(CancellationToken.None);
                continue;
            }

            var message = first.Frequency == EmailFrequency.Immediate
                ? NotificationEmails.Single(address, first, email.AppUrl)
                : NotificationEmails.Digest(address, first.Frequency, batch, email.AppUrl);
            try
            {
                await sender.SendAsync(message, ct);
                var sentAt = time.GetUtcNow();
                foreach (var n in batch)
                {
                    n.Status = NotificationStatus.Sent;
                    n.SentAt = sentAt;
                    n.Attempts++;
                    n.LastError = null;
                }
                sent++;
                logger.LogInformation("E-mail sent to user {UserId}: {Count} alert(s), {Frequency}", first.UserId, batch.Count, first.Frequency);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The whole batch moves together, so a digest stays one e-mail on the next attempt.
                var failedAt = time.GetUtcNow();
                var attempts = batch.Max(n => n.Attempts) + 1;
                var firstFailedAt = batch.Min(n => n.FirstFailedAt) ?? failedAt;
                var giveUpAt = firstFailedAt + options.RetryLimit;
                var giveUp = failedAt >= giveUpAt;
                // The last attempt lands exactly on the limit instead of after it.
                var next = failedAt + RetryDelay(attempts) < giveUpAt ? failedAt + RetryDelay(attempts) : giveUpAt;
                foreach (var n in batch)
                {
                    n.Attempts = attempts;
                    n.FirstFailedAt = firstFailedAt;
                    n.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                    if (giveUp) n.Status = NotificationStatus.Failed;
                    else n.NextAttemptAt = next;
                }
                if (giveUp)
                    logger.LogError("Giving up on an e-mail to user {UserId} after {Attempt} attempts since {FirstFailedAt:O}: {Error}",
                        first.UserId, attempts, firstFailedAt, ex.Message);
                else
                    logger.LogWarning("Sending an e-mail to user {UserId} failed (attempt {Attempt}: {Error}); trying again at {Next:O}",
                        first.UserId, attempts, ex.Message, next);
            }
            // Recorded even while stopping, so a sent e-mail is not sent again after a restart.
            await db.SaveChangesAsync(CancellationToken.None);
        }
        return sent;
    }

    /// <summary>One e-mail per immediate notification; one digest per user and frequency.</summary>
    public static IEnumerable<IReadOnlyList<Notification>> EmailBatches(IEnumerable<Notification> due)
    {
        var all = due.ToList();
        foreach (var n in all.Where(n => n.Frequency == EmailFrequency.Immediate)) yield return [n];
        foreach (var digest in all.Where(n => n.Frequency != EmailFrequency.Immediate).GroupBy(n => (n.UserId, n.Frequency)))
            yield return digest.ToList();
    }
}
