using System.Threading.Channels;
using Shared.Contracts;

namespace Ingestor.Status;

/// <summary>
/// Current health of each polled asset. Every meaningful change (status or error text) is queued in
/// <see cref="Changes"/>; <see cref="StatusReporter"/> publishes those and the full snapshot every minute.
/// </summary>
public sealed class AssetStatusBoard(TimeProvider time, string source, TimeSpan? interval = null)
{
    private readonly int? _intervalSeconds = interval is { } i ? (int)Math.Ceiling(i.TotalSeconds) : null;

    private const int MaxErrorLength = 200;

    private readonly Dictionary<string, SystemStatusMessage> _byAsset = [];
    private readonly Channel<SystemStatusMessage> _changes = Channel.CreateUnbounded<SystemStatusMessage>();
    private readonly Lock _lock = new();

    public ChannelReader<SystemStatusMessage> Changes => _changes.Reader;

    public IReadOnlyList<SystemStatusMessage> Snapshot()
    {
        lock (_lock) return _byAsset.Values.Select(s => s with { Timestamp = time.GetUtcNow() }).ToList();
    }

    public SystemStatusMessage? Get(string asset)
    {
        lock (_lock) return _byAsset.GetValueOrDefault(asset);
    }

    public void Starting(string asset) =>
        Update(asset, _ => New(asset, AssetStatuses.Starting));

    public void QuotePublished(string asset, DateTimeOffset at) =>
        Update(asset, current => New(asset, AssetStatuses.Ok, lastQuoteAt: at));

    public void Failed(string asset, string error) =>
        Update(asset, current => New(asset, AssetStatuses.Failing, current?.LastQuoteAt,
            failingSince: current?.FailingSince ?? time.GetUtcNow(),
            lastError: error.Length <= MaxErrorLength ? error : error[..MaxErrorLength]));

    public void MarketClosed(string asset) =>
        Update(asset, current => New(asset, AssetStatuses.MarketClosed, current?.LastQuoteAt));

    /// <summary>Publishes a final "stopped" status and forgets the asset.</summary>
    public void Stopped(string asset)
    {
        lock (_lock)
        {
            var last = _byAsset.GetValueOrDefault(asset);
            _byAsset.Remove(asset);
            _changes.Writer.TryWrite(New(asset, AssetStatuses.Stopped, last?.LastQuoteAt));
        }
    }

    private SystemStatusMessage New(string asset, string status, DateTimeOffset? lastQuoteAt = null,
        DateTimeOffset? failingSince = null, string? lastError = null) =>
        new(asset, source, status, lastQuoteAt, failingSince, lastError, time.GetUtcNow(), _intervalSeconds);

    private void Update(string asset, Func<SystemStatusMessage?, SystemStatusMessage> next)
    {
        lock (_lock)
        {
            var current = _byAsset.GetValueOrDefault(asset);
            var updated = next(current);
            _byAsset[asset] = updated;
            // A new quote alone (ok -> ok) is not a change; the periodic snapshot carries LastQuoteAt.
            if (current is null || current.Status != updated.Status || current.LastError != updated.LastError)
                _changes.Writer.TryWrite(updated);
        }
    }
}
