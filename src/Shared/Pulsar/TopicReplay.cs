using System.Buffers;
using DotPulsar;
using DotPulsar.Abstractions;

namespace Shared.Pulsar;

/// <summary>
/// Replays a topic through a reader (usually from <see cref="MessageId.Earliest"/> with ReadCompacted) and tells
/// when the messages that existed at the start have all been read.
/// </summary>
public static class TopicReplay
{
    /// <summary>
    /// How long to wait for the next message before assuming the end was reached. Needed because the last message
    /// id may never be delivered: an empty topic, or a final tombstone that compaction removed.
    /// </summary>
    public static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Feeds every message to <paramref name="onMessage"/> until caught up, then returns.</summary>
    public static Task ReadToEndAsync(
        IReader<ReadOnlySequence<byte>> reader,
        Action<IMessage<ReadOnlySequence<byte>>> onMessage,
        CancellationToken ct,
        TimeSpan? idleTimeout = null) =>
        RunAsync(reader, onMessage, onCaughtUp: null, follow: false, idleTimeout ?? DefaultIdleTimeout, ct);

    /// <summary>
    /// Feeds every message to <paramref name="onMessage"/> forever; <paramref name="onCaughtUp"/> runs once,
    /// right after the replay of what already existed.
    /// </summary>
    public static Task FollowAsync(
        IReader<ReadOnlySequence<byte>> reader,
        Action<IMessage<ReadOnlySequence<byte>>> onMessage,
        Action onCaughtUp,
        CancellationToken ct,
        TimeSpan? idleTimeout = null) =>
        RunAsync(reader, onMessage, onCaughtUp, follow: true, idleTimeout ?? DefaultIdleTimeout, ct);

    private static async Task RunAsync(
        IReader<ReadOnlySequence<byte>> reader,
        Action<IMessage<ReadOnlySequence<byte>>> onMessage,
        Action? onCaughtUp,
        bool follow,
        TimeSpan idleTimeout,
        CancellationToken ct)
    {
        var last = (await reader.GetLastMessageIds(ct)).FirstOrDefault();
        var caughtUp = false;

        while (true)
        {
            IMessage<ReadOnlySequence<byte>> message;
            if (caughtUp)
            {
                message = await reader.Receive(ct);
            }
            else
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
                idle.CancelAfter(idleTimeout);
                try
                {
                    message = await reader.Receive(idle.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    caughtUp = true;
                    onCaughtUp?.Invoke();
                    if (!follow) return;
                    continue;
                }
            }

            onMessage(message);

            if (!caughtUp && last is not null && ReachedOrPassed(message.MessageId, last))
            {
                caughtUp = true;
                onCaughtUp?.Invoke();
                if (!follow) return;
            }
        }
    }

    // Batch index and partition are ignored: these topics are not partitioned and DotPulsar does not batch.
    private static bool ReachedOrPassed(MessageId current, MessageId last) =>
        current.LedgerId > last.LedgerId || (current.LedgerId == last.LedgerId && current.EntryId >= last.EntryId);
}
