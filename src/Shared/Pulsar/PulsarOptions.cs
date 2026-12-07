namespace Shared.Pulsar;

public sealed class PulsarOptions
{
    public const string Section = "Pulsar";

    /// <summary>Broker address. Never "localhost" when the broker runs on another machine.</summary>
    public string ServiceUrl { get; set; } = "pulsar://localhost:6650";

    /// <summary>Admin REST API address (used by the API to manage Functions and retention).</summary>
    public string AdminUrl { get; set; } = "http://localhost:8080";

    /// <summary>Seconds between reconnection attempts (DotPulsar reconnects automatically).</summary>
    public int RetryIntervalSeconds { get; set; } = 3;
}
