namespace Api.Pulsar;

/// <summary>Topic policies the API applies at startup (section "PulsarTopics"). Documented in docs/REFERENCIA.md.</summary>
public sealed class TopicSettings
{
    public const string Section = "PulsarTopics";

    /// <summary>
    /// Retention and message TTL of raw-opportunities. previous_price comes from the last quote kept here, so this must
    /// cover a closed market (Friday close to Monday open with brapi), or that crossing is lost.
    /// </summary>
    public int RawOpportunitiesRetentionMinutes { get; set; } = 3 * 24 * 60;

    /// <summary>
    /// Backlog size that triggers the automatic compaction of raw-opportunities (key = asset). Compacted readers then
    /// replay one quote per asset plus at most this much tail instead of the whole retention.
    /// </summary>
    public long RawOpportunitiesCompactionThresholdBytes { get; set; } = 1024 * 1024;

    /// <summary>Retention and message TTL of system-status.</summary>
    public int SystemStatusRetentionMinutes { get; set; } = 60;

    /// <summary>Retention and message TTL of function-logs (debugging only).</summary>
    public int FunctionLogsRetentionMinutes { get; set; } = 60;

    /// <summary>Retention of alerts-price and alerts-cep.</summary>
    public int AlertsRetentionMinutes { get; set; } = 7 * 24 * 60;

    /// <summary>Backlog size that triggers the automatic compaction of desired-assets and cep-subscriptions.</summary>
    public long CompactionThresholdBytes { get; set; } = 100 * 1024;

    /// <summary>How often desired-assets, cep-subscriptions and the price Functions are checked against Postgres (and fixed).</summary>
    public int ReconcileIntervalMinutes { get; set; } = 10;
}
