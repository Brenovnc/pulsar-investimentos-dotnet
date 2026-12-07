using Shared.Notifications;

namespace Notifier.Notifications;

/// <summary>When a new notification is due, by the user's frequency.</summary>
public static class DigestSchedule
{
    public static DateTimeOffset DueAt(EmailFrequency frequency, DateTimeOffset now, TimeOnly dailyTime) => frequency switch
    {
        EmailFrequency.Hourly => NextFullHour(now),
        EmailFrequency.Daily => NextDaily(now, dailyTime),
        _ => now,
    };

    /// <summary>Where the period of the digest due at <paramref name="due"/> begins: it covers alerts from then until <paramref name="due"/>.</summary>
    public static DateTimeOffset PeriodStart(EmailFrequency frequency, DateTimeOffset due) => frequency switch
    {
        EmailFrequency.Hourly => due.AddHours(-1),
        EmailFrequency.Daily => due.AddDays(-1),
        _ => due,
    };

    // Strictly after now: an alert at 14:00:00 goes into the 15:00 digest. Whole-hour offsets, so UTC hours are Brasília hours.
    private static DateTimeOffset NextFullHour(DateTimeOffset now)
    {
        var utc = now.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, TimeSpan.Zero).AddHours(1);
    }

    private static DateTimeOffset NextDaily(DateTimeOffset now, TimeOnly at)
    {
        var local = now.ToOffset(BrazilFormat.BrasiliaOffset);
        var today = new DateTimeOffset(local.Date + at.ToTimeSpan(), BrazilFormat.BrasiliaOffset);
        return (today > local ? today : today.AddDays(1)).ToUniversalTime();
    }
}
