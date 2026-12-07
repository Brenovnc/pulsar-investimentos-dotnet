using System.Buffers;
using System.Text.Json;
using Shared.Contracts;

namespace Shared.DesiredAssets;

/// <summary>
/// Latest value per key of the compacted <c>desired-assets</c> topic: subscription id -> asset.
/// Applying the topic's messages in order rebuilds the state; an empty value removes the key (tombstone).
/// </summary>
public sealed class DesiredAssetsState
{
    private readonly Dictionary<string, string> _assetBySubscription = [];

    public IReadOnlyDictionary<string, string> AssetBySubscription => _assetBySubscription;

    /// <summary>Assets with at least one subscription.</summary>
    public IReadOnlySet<string> Assets => _assetBySubscription.Values.ToHashSet();

    /// <summary>Applies one topic message. Returns true when the state changed.</summary>
    /// <exception cref="FormatException">The message has no key or an unreadable value.</exception>
    public bool Apply(string? key, ReadOnlySequence<byte> value)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new FormatException("desired-assets message without a key.");

        if (value.IsEmpty)
            return _assetBySubscription.Remove(key);

        DesiredAsset? message;
        try
        {
            message = MessageJson.Deserialize<DesiredAsset>(value);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"desired-assets message '{key}' is not valid JSON.", ex);
        }

        var asset = Tickers.Normalize(message?.Asset);
        if (!Tickers.IsValid(asset))
            throw new FormatException($"desired-assets message '{key}' has an invalid asset '{message?.Asset}'.");

        if (_assetBySubscription.TryGetValue(key, out var current) && current == asset)
            return false;
        _assetBySubscription[key] = asset;
        return true;
    }
}
