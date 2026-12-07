using System.Globalization;
using Ingestor.PriceSources;
using Ingestor.Status;
using Polly;
using Polly.Registry;
using Shared.Quotes;

namespace Ingestor.Polling;

/// <summary>
/// One polling routine per asset, shared by every subscription to it. <see cref="Reconcile"/> is only called from
/// the single desired-assets loop, so the routine table needs no lock.
/// </summary>
public sealed class AssetPollers(
    IPriceSource source,
    IQuotePublisher publisher,
    AssetStatusBoard status,
    ResiliencePipelineProvider<string> pipelines,
    LastQuoteTracker lastQuotes,
    TimeProvider time,
    ILogger<AssetPollers> logger) : IAsyncDisposable
{
    public const string PipelineKey = "price-source";

    private readonly ResiliencePipeline _pipeline = pipelines.GetPipeline(PipelineKey);
    private readonly Dictionary<string, (CancellationTokenSource Cts, Task Task)> _running = [];

    public IReadOnlyCollection<string> RunningAssets => _running.Keys;

    /// <summary>Starts routines for new assets and stops the ones nobody subscribes to anymore.</summary>
    public void Reconcile(IReadOnlySet<string> wanted)
    {
        foreach (var asset in _running.Keys.Where(a => !wanted.Contains(a)).ToList())
            Stop(asset);
        foreach (var asset in wanted.Where(a => !_running.ContainsKey(a)).Order().ToList())
            Start(asset);
    }

    private void Start(string asset)
    {
        var cts = new CancellationTokenSource();
        _running[asset] = (cts, Task.Run(() => PollAsync(asset, cts.Token)));
        logger.LogInformation("Started polling {Asset} every {Interval} ({Source})", asset, source.Interval, source.Name);
    }

    private void Stop(string asset)
    {
        var (cts, task) = _running[asset];
        _running.Remove(asset);
        cts.Cancel();
        task.ContinueWith(_ => cts.Dispose(), TaskScheduler.Default);
        status.Stopped(asset);
        logger.LogInformation("Stopped polling {Asset}: no subscriptions left", asset);
    }

    private async Task PollAsync(string asset, CancellationToken ct)
    {
        status.Starting(asset);
        using var timer = new PeriodicTimer(source.Interval, time);
        try
        {
            // The last published quotes must be known before the first poll: they are the previous price and,
            // for the simulator, the point where the walk continues after a restart.
            await lastQuotes.WaitReadyAsync(ct);
            do
            {
                try
                {
                    await PollOnceAsync(asset, ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    // Never let one bad round end the routine (or touch the other assets).
                    logger.LogError(ex, "Unexpected error polling {Asset}", asset);
                }
            } while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private async Task PollOnceAsync(string asset, CancellationToken ct)
    {
        if (!source.IsAvailableAt(time.GetUtcNow()))
        {
            status.MarketClosed(asset);
            return;
        }

        decimal price;
        try
        {
            price = await _pipeline.ExecuteAsync(async token => await source.GetPriceAsync(asset, token), ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            status.Failed(asset, ex.Message);
            logger.LogWarning("Price source failed for {Asset} after retries: {Error}; next try in {Interval}", asset, ex.Message, source.Interval);
            return;
        }

        var quote = await publisher.PublishAsync(asset, price, source.Name, ct);
        status.QuotePublished(asset, quote.Timestamp);
        logger.LogInformation("Quote published: {Asset} {Price} (previous {PreviousPrice}, source {Source}, id {QuoteId})",
            quote.Asset, quote.Price.ToString(CultureInfo.InvariantCulture),
            quote.PreviousPrice?.ToString(CultureInfo.InvariantCulture) ?? "none", quote.Source, quote.QuoteId);
    }

    public async ValueTask DisposeAsync()
    {
        var running = _running.Values.ToList();
        _running.Clear();
        foreach (var (cts, _) in running) cts.Cancel();
        await Task.WhenAll(running.Select(r => r.Task));
        foreach (var (cts, _) in running) cts.Dispose();
    }
}
