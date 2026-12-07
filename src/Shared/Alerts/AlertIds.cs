using System.Security.Cryptography;
using System.Text;

namespace Shared.Alerts;

public static class AlertIds
{
    /// <summary>
    /// SHA-256 (lowercase hex) of "subscription id:quote id". Deterministic, so a quote delivered twice produces the
    /// same alert id and consumers can drop the repeat. The Pulsar Function (Python) uses the same algorithm.
    /// </summary>
    public static string For(Guid subscriptionId, string quoteId) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{subscriptionId:D}:{quoteId}")));
}
