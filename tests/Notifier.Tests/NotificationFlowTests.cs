using Notifier;
using Notifier.Notifications;
using Shared.Notifications;
using static Notifier.Tests.NotifierHarness;

namespace Notifier.Tests;

/// <summary>Intake and dispatcher against the real schema (Postgres in a container).</summary>
[Collection("postgres")]
public class NotificationFlowTests(PostgresFixture pg)
{
    [Fact]
    public async Task A_repeated_alert_is_stored_once_and_e_mailed_once()
    {
        var h = new NotifierHarness(pg);
        var (userId, email, sub) = await h.NewUserAsync();
        var alert = Alert(userId, sub, alertId: Guid.NewGuid().ToString("N"));

        Assert.Equal(IntakeResult.Queued, await h.Intake.AcceptAsync(alert, default));
        Assert.Equal(IntakeResult.Duplicate, await h.Intake.AcceptAsync(alert, default));
        await h.Dispatcher.DispatchDueAsync(default);

        // Redelivered again after the e-mail went out: still nothing new.
        Assert.Equal(IntakeResult.Duplicate, await h.Intake.AcceptAsync(alert, default));
        await h.Dispatcher.DispatchDueAsync(default);

        var sent = Assert.Single(h.Email.To(email));
        Assert.Contains("PETR4", sent.Subject);
        Assert.Contains("3 quedas seguidas", sent.Text);
        var row = Assert.Single(await h.NotificationsOfAsync(userId));
        Assert.Equal(NotificationStatus.Sent, row.Status);
    }

    [Fact]
    public async Task Without_a_confirmed_e_mail_there_is_no_alert_e_mail()
    {
        var h = new NotifierHarness(pg);
        var (userId, email, sub) = await h.NewUserAsync(emailConfirmed: false);

        Assert.Equal(IntakeResult.EmailNotConfirmed, await h.Intake.AcceptAsync(Alert(userId, sub), default));
        await h.Dispatcher.DispatchDueAsync(default);

        Assert.Empty(h.Email.To(email));
        Assert.Empty(await h.NotificationsOfAsync(userId));
    }

    [Fact]
    public async Task Alerts_of_removed_subscriptions_or_with_e_mails_off_are_not_queued()
    {
        var h = new NotifierHarness(pg);
        var (userId, _, _) = await h.NewUserAsync();
        Assert.Equal(IntakeResult.UnknownSubscription, await h.Intake.AcceptAsync(Alert(userId, Guid.NewGuid()), default));

        var (offUser, _, offSub) = await h.NewUserAsync();
        await using (var db = pg.ApiDb())
        {
            db.EmailPreferences.Add(new EmailPreference { UserId = offUser, Enabled = false });
            await db.SaveChangesAsync();
        }
        Assert.Equal(IntakeResult.EmailsDisabled, await h.Intake.AcceptAsync(Alert(offUser, offSub), default));
    }

    [Fact]
    public async Task A_failed_send_is_kept_and_retried_with_growing_delays()
    {
        var h = new NotifierHarness(pg);
        var (userId, email, sub) = await h.NewUserAsync();
        h.Email.FailNext = 2;
        await h.Intake.AcceptAsync(Alert(userId, sub), default);

        await h.Dispatcher.DispatchDueAsync(default); // attempt 1 fails
        var row = Assert.Single(await h.NotificationsOfAsync(userId));
        Assert.Equal((NotificationStatus.Pending, 1), (row.Status, row.Attempts));
        Assert.Equal(h.Time.GetUtcNow() + TimeSpan.FromSeconds(15), row.NextAttemptAt, TimeSpan.FromMilliseconds(1));
        Assert.Equal("SMTP server unavailable", row.LastError);

        var attempts = h.Email.Attempts;
        await h.Dispatcher.DispatchDueAsync(default); // not due yet
        Assert.Equal(attempts, h.Email.Attempts);

        h.Time.Advance(TimeSpan.FromSeconds(15));
        await h.Dispatcher.DispatchDueAsync(default); // attempt 2 fails: the next wait doubles
        row = Assert.Single(await h.NotificationsOfAsync(userId));
        Assert.Equal(h.Time.GetUtcNow() + TimeSpan.FromSeconds(30), row.NextAttemptAt, TimeSpan.FromMilliseconds(1));

        h.Time.Advance(TimeSpan.FromSeconds(30));
        await h.Dispatcher.DispatchDueAsync(default); // attempt 3 succeeds
        Assert.Single(h.Email.To(email));
        row = Assert.Single(await h.NotificationsOfAsync(userId));
        Assert.Equal((NotificationStatus.Sent, 3, null), (row.Status, row.Attempts, row.LastError));
    }

    [Fact]
    public async Task After_the_retry_limit_the_notification_is_failed_and_not_tried_again()
    {
        var h = new NotifierHarness(pg); // default limit: 24 h after the first failure
        var (userId, email, sub) = await h.NewUserAsync();
        h.Email.FailNext = int.MaxValue;
        await h.Intake.AcceptAsync(Alert(userId, sub), default);
        var firstFailure = h.Time.GetUtcNow();

        await h.Dispatcher.DispatchDueAsync(default);
        var row = Assert.Single(await h.NotificationsOfAsync(userId));
        for (var i = 0; row.Status == NotificationStatus.Pending && i < 200; i++)
        {
            h.Time.Advance(row.NextAttemptAt - h.Time.GetUtcNow());
            await h.Dispatcher.DispatchDueAsync(default);
            row = Assert.Single(await h.NotificationsOfAsync(userId));
        }

        Assert.Equal(NotificationStatus.Failed, row.Status);
        Assert.Equal("SMTP server unavailable", row.LastError);
        Assert.Equal(firstFailure, row.FirstFailedAt!.Value, TimeSpan.FromMilliseconds(1));
        // The last attempt was exactly at the limit, not later.
        Assert.Equal(firstFailure + TimeSpan.FromHours(24), h.Time.GetUtcNow(), TimeSpan.FromMilliseconds(1));
        Assert.Equal(h.Email.Attempts, row.Attempts);

        var attempts = h.Email.Attempts;
        h.Email.FailNext = 0;
        h.Time.Advance(TimeSpan.FromDays(2));
        await h.Dispatcher.DispatchDueAsync(default);
        Assert.Equal(attempts, h.Email.Attempts);
        Assert.Empty(h.Email.To(email));
    }

    [Fact]
    public async Task An_alert_older_than_the_limit_gets_no_immediate_e_mail()
    {
        var h = new NotifierHarness(pg, new NotifierOptions { ImmediateMaxAge = TimeSpan.FromHours(1) });
        var (userId, email, sub) = await h.NewUserAsync();
        var now = h.Time.GetUtcNow();

        Assert.Equal(IntakeResult.TooOld, await h.Intake.AcceptAsync(Alert(userId, sub, at: now.AddMinutes(-61)), default));
        Assert.Equal(IntakeResult.Queued, await h.Intake.AcceptAsync(Alert(userId, sub, at: now.AddMinutes(-59)), default));
        await h.Dispatcher.DispatchDueAsync(default);

        Assert.Single(h.Email.To(email));
        Assert.Single(await h.NotificationsOfAsync(userId));
    }

    [Fact]
    public async Task A_digest_only_takes_alerts_from_its_own_period()
    {
        var h = new NotifierHarness(pg);
        var (userId, email, sub) = await h.NewUserAsync(frequency: EmailFrequency.Hourly);
        // 20 minutes into an hour H (like 14:20): the next digest, at H + 1 h, covers H to H + 1 h.
        var hour = DigestSchedule.DueAt(EmailFrequency.Hourly, h.Time.GetUtcNow(), default);
        h.Time.SetUtcNow(hour.AddMinutes(20));

        // From the previous hour (e.g. waiting in the topic while the notifier was down): left out.
        Assert.Equal(IntakeResult.TooOld, await h.Intake.AcceptAsync(Alert(userId, sub, at: hour.AddMinutes(-1)), default));
        Assert.Equal(IntakeResult.Queued, await h.Intake.AcceptAsync(Alert(userId, sub, at: hour), default));

        h.Time.SetUtcNow(hour.AddHours(1));
        await h.Dispatcher.DispatchDueAsync(default);
        Assert.Equal("Resumo da última hora: 1 alerta em 1 ativo", Assert.Single(h.Email.To(email)).Subject);
    }

    [Fact]
    public async Task Hourly_alerts_become_one_digest_at_the_next_full_hour()
    {
        var h = new NotifierHarness(pg);
        var (userId, email, sub) = await h.NewUserAsync(frequency: EmailFrequency.Hourly);
        var now = h.Time.GetUtcNow();
        // One subscription is enough for the test: the digest groups by the alert's asset.
        await h.Intake.AcceptAsync(Alert(userId, sub, "VALE3", at: now), default);
        await h.Intake.AcceptAsync(Alert(userId, sub, "PETR4", at: now.AddSeconds(1)), default);
        await h.Intake.AcceptAsync(Alert(userId, sub, "PETR4", at: now.AddSeconds(2)), default);

        await h.Dispatcher.DispatchDueAsync(default);
        Assert.Empty(h.Email.To(email));

        var nextHour = DigestSchedule.DueAt(EmailFrequency.Hourly, now, default);
        h.Time.Advance(nextHour - now);
        await h.Dispatcher.DispatchDueAsync(default);

        var digest = Assert.Single(h.Email.To(email));
        Assert.Equal("Resumo da última hora: 3 alertas em 2 ativos", digest.Subject);
        Assert.True(digest.Text.IndexOf("PETR4 (2)", StringComparison.Ordinal) < digest.Text.IndexOf("VALE3 (1)", StringComparison.Ordinal));
        Assert.All(await h.NotificationsOfAsync(userId), n => Assert.Equal(NotificationStatus.Sent, n.Status));
    }

    [Fact]
    public async Task Turning_e_mails_off_cancels_a_waiting_digest()
    {
        var h = new NotifierHarness(pg);
        var (userId, email, sub) = await h.NewUserAsync(frequency: EmailFrequency.Daily);
        await h.Intake.AcceptAsync(Alert(userId, sub), default);

        await using (var db = pg.ApiDb())
        {
            var pref = await db.EmailPreferences.FindAsync(userId);
            pref!.Enabled = false;
            await db.SaveChangesAsync();
        }
        h.Time.Advance(TimeSpan.FromDays(1));
        await h.Dispatcher.DispatchDueAsync(default);

        Assert.Empty(h.Email.To(email));
        Assert.Equal(NotificationStatus.Cancelled, Assert.Single(await h.NotificationsOfAsync(userId)).Status);
    }
}
