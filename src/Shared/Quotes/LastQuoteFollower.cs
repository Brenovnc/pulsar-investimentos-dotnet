using System.Text.Json;
using DotPulsar;
using DotPulsar.Abstractions;
using DotPulsar.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shared.Contracts;
using Shared.Pulsar;

namespace Shared.Quotes;

/// <summary>
/// Replays <c>raw-opportunities</c> into <see cref="LastQuoteTracker"/>, then follows it, so quotes published by other
/// services (e.g. "Simular cotação") also count as the previous price. The topic is compacted by asset, so the compacted
/// read replays the newest quote per asset plus the tail newer than the last compaction, not the whole retention.
/// </summary>
public sealed class LastQuoteFollower(IPulsarClient client, LastQuoteTracker tracker, ILogger<LastQuoteFollower> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Only the newest quote per asset matters here, so the compacted view is enough.
                await using var reader = client.NewReader()
                    .Topic(Topics.RawOpportunities)
                    .StartMessageId(MessageId.Earliest)
                    .ReadCompacted(true)
                    .Create();

                var read = 0;
                await TopicReplay.FollowAsync(reader,
                    message =>
                    {
                        read++;
                        try
                        {
                            if (MessageJson.Deserialize<Quote>(message.Data) is { } quote) tracker.Observe(quote);
                        }
                        catch (JsonException ex)
                        {
                            logger.LogWarning(ex, "Skipping unreadable raw-opportunities message {MessageId}", message.MessageId);
                        }
                    },
                    () =>
                    {
                        tracker.MarkReady();
                        logger.LogInformation("Last quotes loaded from raw-opportunities: {Assets} assets, {Messages} messages read",
                            tracker.Count, read);
                    },
                    stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Reading raw-opportunities failed; retrying in 5 s");
                try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
                catch (OperationCanceledException) { break; }
            }
        }
    }
}
