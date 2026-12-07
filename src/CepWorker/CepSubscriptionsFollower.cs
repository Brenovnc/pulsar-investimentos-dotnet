using DotPulsar;
using DotPulsar.Abstractions;
using DotPulsar.Extensions;
using Shared;
using Shared.CepSubscriptions;
using Shared.Contracts;
using Shared.Pulsar;

namespace CepWorker;

/// <summary>
/// Rebuilds the pattern subscriptions from the compacted cep-subscriptions topic (read from the start, so a restart
/// loses nothing), then keeps following it. Every instance holds all subscriptions; Key_Shared decides which assets
/// each one evaluates.
/// </summary>
public sealed class CepSubscriptionsFollower(IPulsarClient client, ILogger<CepSubscriptionsFollower> logger) : BackgroundService
{
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    // Immutable snapshot by asset, swapped as a whole: the quote loop reads it without locks.
    private volatile IReadOnlyDictionary<string, CepSubscriptionMessage[]> _byAsset = new Dictionary<string, CepSubscriptionMessage[]>();

    /// <summary>Completes once the topic has been replayed to the end the first time.</summary>
    public Task WaitReadyAsync(CancellationToken ct) => _ready.Task.WaitAsync(ct);

    public IReadOnlyList<CepSubscriptionMessage> ForAsset(string asset) =>
        _byAsset.TryGetValue(asset, out var subscriptions) ? subscriptions : [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await FollowAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    // The last snapshot stays in use while the state is rebuilt from scratch.
                    logger.LogError(ex, "Reading cep-subscriptions failed; rebuilding the state in 5 s");
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task FollowAsync(CancellationToken ct)
    {
        var state = new CepSubscriptionsState();
        var caughtUp = false;
        var read = 0;

        await using var reader = client.NewReader()
            .Topic(Topics.CepSubscriptions)
            .StartMessageId(MessageId.Earliest)
            .ReadCompacted(true)
            .Create();

        await TopicReplay.FollowAsync(reader,
            message =>
            {
                read++;
                bool changed;
                try
                {
                    changed = state.Apply(message.Key, message.Data);
                }
                catch (FormatException ex)
                {
                    logger.LogWarning("Skipping cep-subscriptions message {MessageId}: {Reason}", message.MessageId, ex.Message);
                    return;
                }
                if (caughtUp && changed)
                {
                    Publish(state);
                    logger.LogInformation("Pattern subscription {SubscriptionId} {Change}", message.Key,
                        state.Subscriptions.ContainsKey(message.Key!) ? "added or changed" : "removed");
                }
            },
            () =>
            {
                caughtUp = true;
                Publish(state);
                logger.LogInformation("Pattern subscriptions rebuilt from {Messages} messages: {Count} subscriptions", read, state.Subscriptions.Count);
                _ready.TrySetResult();
            },
            ct);
    }

    private void Publish(CepSubscriptionsState state) =>
        _byAsset = state.Subscriptions.Values.GroupBy(s => s.Asset).ToDictionary(g => g.Key, g => g.ToArray());
}
