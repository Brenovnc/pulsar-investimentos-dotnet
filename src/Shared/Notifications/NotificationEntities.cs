namespace Shared.Notifications;

// Postgres rows shared by the API (owner of the schema and its migrations) and the notifier (reads preferences,
// writes notifications). Plain classes: each service maps them in its own DbContext.

public enum EmailFrequency { Immediate, Hourly, Daily }

/// <summary>A user's alert e-mail choice. No row means the defaults: enabled, immediate.</summary>
public class EmailPreference
{
    public required string UserId { get; set; }
    public bool Enabled { get; set; } = true;
    public EmailFrequency Frequency { get; set; } = EmailFrequency.Immediate;
}

public enum NotificationStatus
{
    /// <summary>Waiting for <see cref="Notification.NextAttemptAt"/>: the first send, a digest slot or a retry.</summary>
    Pending,
    Sent,
    /// <summary>Not sent: the user turned alert e-mails off before it was due.</summary>
    Cancelled,
    /// <summary>Not sent: every attempt failed until the retry limit; <see cref="Notification.LastError"/> says why.</summary>
    Failed,
}

/// <summary>One alert to e-mail, alone or in a digest. Unique per <see cref="AlertId"/>: a redelivered alert is not queued again.</summary>
public class Notification
{
    public long Id { get; set; }
    public required string AlertId { get; set; }
    public required string UserId { get; set; }

    /// <summary>Immediate: an e-mail of its own; Hourly/Daily: goes into that digest.</summary>
    public EmailFrequency Frequency { get; set; }

    /// <summary>price or pattern.</summary>
    public required string Kind { get; set; }

    public required string Asset { get; set; }
    public decimal Price { get; set; }
    public DateTimeOffset QuoteTimestamp { get; set; }

    /// <summary>What happened, in Portuguese and without the asset, e.g. "subiu até o alvo de R$ 40,00 (R$ 39,90 → R$ 40,20)".</summary>
    public required string Description { get; set; }

    public NotificationStatus Status { get; set; }
    public int Attempts { get; set; }

    /// <summary>When it is due: on arrival (immediate), at the digest time, or at the next retry after a failure.</summary>
    public DateTimeOffset NextAttemptAt { get; set; }

    /// <summary>When the first send failed: the retry limit counts from here (a digest is created long before it is due).</summary>
    public DateTimeOffset? FirstFailedAt { get; set; }

    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
}
