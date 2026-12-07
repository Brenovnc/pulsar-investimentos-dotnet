using System.Buffers;
using System.Text.Json;
using Shared.Contracts;

namespace Shared.CepSubscriptions;

/// <summary>
/// Latest value per key of the compacted <c>cep-subscriptions</c> topic: subscription id -> pattern subscription.
/// Applying the topic's messages in order rebuilds the state; an empty value removes the key (tombstone).
/// </summary>
public sealed class CepSubscriptionsState
{
    private readonly Dictionary<string, CepSubscriptionMessage> _byId = [];

    public IReadOnlyDictionary<string, CepSubscriptionMessage> Subscriptions => _byId;

    /// <summary>Applies one topic message. Returns true when the state changed.</summary>
    /// <exception cref="FormatException">The message has no key or an unreadable or incomplete value.</exception>
    public bool Apply(string? key, ReadOnlySequence<byte> value)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new FormatException("cep-subscriptions message without a key.");

        if (value.IsEmpty)
            return _byId.Remove(key);

        CepSubscriptionMessage? message;
        try
        {
            message = MessageJson.Deserialize<CepSubscriptionMessage>(value);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"cep-subscriptions message '{key}' is not valid JSON.", ex);
        }

        if (message is null || message.SubscriptionId.ToString() != key)
            throw new FormatException($"cep-subscriptions message '{key}' does not match its key.");
        if (string.IsNullOrEmpty(message.UserId) || !Tickers.IsValid(message.Asset ?? ""))
            throw new FormatException($"cep-subscriptions message '{key}' has no user or an invalid asset.");
        if (!HasParameters(message))
            throw new FormatException($"cep-subscriptions message '{key}' has an unknown pattern or missing parameters.");

        if (_byId.TryGetValue(key, out var current) && current == message)
            return false;
        _byId[key] = message;
        return true;
    }

    private static bool HasParameters(CepSubscriptionMessage m) => m.Pattern switch
    {
        CepPatterns.ConsecutiveDrops or CepPatterns.ConsecutiveRises => m.Count is >= 1 and <= CepPatterns.MaxCount,
        CepPatterns.PercentDrop => m.Pct is > 0 && m.WindowSecs is > 0 and <= CepPatterns.MaxWindowSecs,
        _ => false,
    };
}
