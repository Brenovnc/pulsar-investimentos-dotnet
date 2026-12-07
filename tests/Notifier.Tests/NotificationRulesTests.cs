using Notifier.Alerts;
using Notifier.Data;
using Notifier.Notifications;
using Shared.Contracts;
using Shared.Notifications;

namespace Notifier.Tests;

/// <summary>The pure parts: who gets an e-mail, when, and what the digest looks like.</summary>
public class NotificationRulesTests
{
    private static readonly EmailPreference Defaults = new() { UserId = "u1" };

    [Fact]
    public void Only_a_confirmed_user_with_e_mails_on_and_an_existing_subscription_gets_alert_e_mails()
    {
        var confirmed = new UserContact { Id = "u1", Email = "a@example.com", EmailConfirmed = true };
        var unconfirmed = new UserContact { Id = "u1", Email = "a@example.com", EmailConfirmed = false };

        Assert.Null(NotificationIntake.ReasonNotToEmail(confirmed, subscriptionOwned: true, Defaults));
        Assert.Equal(IntakeResult.EmailNotConfirmed, NotificationIntake.ReasonNotToEmail(unconfirmed, true, Defaults));
        Assert.Equal(IntakeResult.EmailsDisabled,
            NotificationIntake.ReasonNotToEmail(confirmed, true, new EmailPreference { UserId = "u1", Enabled = false }));
        Assert.Equal(IntakeResult.UnknownSubscription, NotificationIntake.ReasonNotToEmail(confirmed, false, Defaults));
        Assert.Equal(IntakeResult.UnknownSubscription, NotificationIntake.ReasonNotToEmail(null, true, Defaults));
    }

    [Theory]
    [InlineData("2026-12-07T14:20:00Z", "2026-12-07T15:00:00Z")]
    [InlineData("2026-12-07T14:00:00Z", "2026-12-07T15:00:00Z")] // exactly on the hour: the next one
    [InlineData("2026-12-07T23:59:59Z", "2026-12-08T00:00:00Z")]
    public void Hourly_digest_is_due_at_the_next_full_hour(string now, string expected) =>
        Assert.Equal(DateTimeOffset.Parse(expected), DigestSchedule.DueAt(EmailFrequency.Hourly, DateTimeOffset.Parse(now), default));

    [Theory]
    [InlineData("2026-12-07T10:59:00Z", "2026-12-07T11:00:00Z")] // 07:59 in Brasília: today at 08:00 (11:00 UTC)
    [InlineData("2026-12-07T11:00:00Z", "2026-12-08T11:00:00Z")] // 08:00 in Brasília: tomorrow
    [InlineData("2026-12-08T02:30:00Z", "2026-12-08T11:00:00Z")] // 23:30 of the 7th in Brasília: the morning of the 8th
    public void Daily_digest_is_due_at_the_configured_time_in_brasilia(string now, string expected) =>
        Assert.Equal(DateTimeOffset.Parse(expected), DigestSchedule.DueAt(EmailFrequency.Daily, DateTimeOffset.Parse(now), new TimeOnly(8, 0)));

    [Theory]
    [InlineData("Immediate", "2026-12-07T13:20:00Z", false)] // exactly the limit: still sent
    [InlineData("Immediate", "2026-12-07T13:19:59Z", true)]
    [InlineData("Hourly", "2026-12-07T14:00:00Z", false)]   // the 15:00 digest covers 14:00–15:00
    [InlineData("Hourly", "2026-12-07T13:59:59Z", true)]
    [InlineData("Daily", "2026-12-06T11:00:00Z", false)]    // now is 23:00 of the 6th in Brasília: the digest of the 7th, 08:00, covers since 08:00 of the 6th
    [InlineData("Daily", "2026-12-06T10:59:59Z", true)]
    public void An_alert_is_too_old_past_the_immediate_limit_or_before_the_digest_period(string frequency, string quoteTime, bool tooOld)
    {
        var f = Enum.Parse<EmailFrequency>(frequency);
        var now = f == EmailFrequency.Daily ? DateTimeOffset.Parse("2026-12-07T02:00:00Z") : DateTimeOffset.Parse("2026-12-07T14:20:00Z");
        var due = DigestSchedule.DueAt(f, now, new TimeOnly(8, 0));
        Assert.Equal(tooOld, NotificationIntake.IsTooOld(f, DateTimeOffset.Parse(quoteTime), now, due, TimeSpan.FromHours(1)));
    }

    [Fact]
    public void Immediate_is_due_now()
    {
        var now = DateTimeOffset.Parse("2026-12-07T14:20:00Z");
        Assert.Equal(now, DigestSchedule.DueAt(EmailFrequency.Immediate, now, default));
    }

    private static Notification N(long id, string asset, string at, string description = "subiu") => new()
    {
        Id = id, AlertId = $"a{id}", UserId = "u1", Kind = AlertKinds.Price, Asset = asset, Price = 40m,
        QuoteTimestamp = DateTimeOffset.Parse(at), Description = description, Frequency = EmailFrequency.Hourly,
    };

    [Fact]
    public void The_digest_groups_by_asset_in_alphabetical_order_and_each_group_by_quote_time()
    {
        var groups = NotificationEmails.GroupByAsset([
            N(1, "VALE3", "2026-12-07T14:10:00Z"),
            N(2, "PETR4", "2026-12-07T14:30:00Z"),
            N(3, "PETR4", "2026-12-07T14:05:00Z"),
            N(4, "ITUB4", "2026-12-07T14:20:00Z"),
        ]);

        Assert.Equal(["ITUB4", "PETR4", "VALE3"], groups.Select(g => g.Asset));
        Assert.Equal([3L, 2L], groups[1].Alerts.Select(n => n.Id));
    }

    [Fact]
    public void The_digest_e_mail_lists_each_asset_with_its_alerts_in_html_and_text()
    {
        var email = NotificationEmails.Digest("a@example.com", EmailFrequency.Daily, [
            N(1, "VALE3", "2026-12-07T14:10:00Z", "caiu até o alvo de R$ 60,00 (R$ 60,10 → R$ 59,90)"),
            N(2, "PETR4", "2026-12-07T14:30:00Z", "3 quedas seguidas (R$ 38,00 → R$ 37,80 → R$ 37,50 → R$ 37,10)"),
        ], "http://localhost:3000");

        Assert.Equal("Resumo diário: 2 alertas em 2 ativos", email.Subject);
        Assert.Contains("PETR4 (1)\n- 07/12 11:30: 3 quedas seguidas", email.Text); // 14:30 UTC = 11:30 in Brasília
        Assert.Contains("VALE3 (1)\n- 07/12 11:10: caiu até o alvo de R$ 60,00", email.Text);
        Assert.Contains("http://localhost:3000", email.Text);
        Assert.Contains(">PETR4 (1)</h2>", email.Html);
        Assert.Contains("href=\"http://localhost:3000\"", email.Html);
    }

    [Fact]
    public void Text_from_the_alert_is_html_encoded()
    {
        var email = NotificationEmails.Single("a@example.com", N(1, "PETR4", "2026-12-07T14:10:00Z", "<script>"), "http://localhost:3000");
        Assert.DoesNotContain("<script>", email.Html);
        Assert.Contains("&lt;script&gt;", email.Html);
    }

    [Fact]
    public void Immediate_notifications_go_alone_and_digests_one_per_user_and_frequency()
    {
        var immediate1 = N(1, "PETR4", "2026-12-07T14:00:00Z");
        immediate1.Frequency = EmailFrequency.Immediate;
        var immediate2 = N(2, "PETR4", "2026-12-07T14:01:00Z");
        immediate2.Frequency = EmailFrequency.Immediate;
        var hourly = new[] { N(3, "PETR4", "2026-12-07T14:02:00Z"), N(4, "VALE3", "2026-12-07T14:03:00Z") };
        var otherUser = N(5, "PETR4", "2026-12-07T14:04:00Z");
        otherUser.UserId = "u2";

        var batches = NotificationDispatcher.EmailBatches([immediate1, hourly[0], immediate2, hourly[1], otherUser]).ToList();

        Assert.Equal([[1L], [2L], [3L, 4L], [5L]], batches.Select(b => b.Select(n => n.Id).ToArray()));
    }

    [Fact]
    public void Retry_delays_double_up_to_thirty_minutes()
    {
        Assert.Equal(TimeSpan.FromSeconds(15), NotificationDispatcher.RetryDelay(1));
        Assert.Equal(TimeSpan.FromSeconds(30), NotificationDispatcher.RetryDelay(2));
        Assert.Equal(TimeSpan.FromMinutes(1), NotificationDispatcher.RetryDelay(3));
        Assert.Equal(TimeSpan.FromMinutes(30), NotificationDispatcher.RetryDelay(50));
    }

    [Fact]
    public void Alerts_are_described_in_portuguese()
    {
        var sub = Guid.NewGuid();
        var price = IncomingAlert.From(new PriceAlert("id1", "u1", sub, "PETR4", 40.2m, "q1", DateTimeOffset.UtcNow, "manual", PriceRules.Gte, 40m, 39.9m));
        var drop = IncomingAlert.From(new CepAlert("id2", "u1", sub, "PETR4", 37.1m, "q2", DateTimeOffset.UtcNow, "simulated",
            CepPatterns.PercentDrop, null, 2m, 300, [38m, 37.1m], 2.37m));

        Assert.Equal("subiu até o alvo de R$ 40,00 (R$ 39,90 → R$ 40,20)", price!.Description);
        Assert.Equal("queda de 2,37% em 5 min, limite de 2% (R$ 38,00 → R$ 37,10)", drop!.Description);
        Assert.Null(IncomingAlert.From(new PriceAlert("", "u1", sub, "PETR4", 1, "q", DateTimeOffset.UtcNow, "manual", "gte", 1, 1)));
    }
}
