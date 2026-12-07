using System.Globalization;

namespace Notifier;

/// <summary>Read from flat environment variables (NOTIFIER_*), with local defaults.</summary>
public sealed class NotifierOptions
{
    /// <summary>How often the dispatcher looks for due notifications (immediate ones wait at most this long).</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Time of the daily digest, Brasília time (UTC-3).</summary>
    public TimeOnly DailyDigestTime { get; init; } = new(8, 0);

    /// <summary>An alert older than this (by its quote time) gets no immediate e-mail: it is news no longer.</summary>
    public TimeSpan ImmediateMaxAge { get; init; } = TimeSpan.FromHours(1);

    /// <summary>How long a failing send keeps being retried, from its first failure; then the notification is Failed.</summary>
    public TimeSpan RetryLimit { get; init; } = TimeSpan.FromHours(24);

    public static NotifierOptions FromConfiguration(IConfiguration config)
    {
        var seconds = config.GetValue("NOTIFIER_POLL_SECONDS", 5);
        if (seconds < 1) throw new InvalidOperationException("NOTIFIER_POLL_SECONDS must be at least 1.");
        var maxAgeMinutes = config.GetValue("NOTIFIER_IMMEDIATE_MAX_AGE_MINUTES", 60);
        if (maxAgeMinutes < 1) throw new InvalidOperationException("NOTIFIER_IMMEDIATE_MAX_AGE_MINUTES must be at least 1.");
        var retryHours = config.GetValue("NOTIFIER_RETRY_LIMIT_HOURS", 24);
        if (retryHours < 1) throw new InvalidOperationException("NOTIFIER_RETRY_LIMIT_HOURS must be at least 1.");
        var daily = config["NOTIFIER_DAILY_TIME"];
        return new NotifierOptions
        {
            PollInterval = TimeSpan.FromSeconds(seconds),
            DailyDigestTime = string.IsNullOrWhiteSpace(daily) ? new TimeOnly(8, 0) : TimeOnly.Parse(daily, CultureInfo.InvariantCulture),
            ImmediateMaxAge = TimeSpan.FromMinutes(maxAgeMinutes),
            RetryLimit = TimeSpan.FromHours(retryHours),
        };
    }
}
