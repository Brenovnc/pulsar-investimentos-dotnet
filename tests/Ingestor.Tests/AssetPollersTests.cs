using System.Collections.Concurrent;
using Ingestor.Polling;
using Ingestor.PriceSources;
using Ingestor.Status;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Polly;
using Polly.Registry;
using Shared.Contracts;
using Shared.Quotes;

namespace Ingestor.Tests;

public class AssetPollersTests
{
    private sealed class FakeSource(Func<string, int, decimal> price) : IPriceSource
    {
        private readonly ConcurrentDictionary<string, int> _calls = new();
        public string Name => "fake";
        public TimeSpan Interval => TimeSpan.FromMilliseconds(50);
        public bool IsAvailableAt(DateTimeOffset now) => true;
        public int Calls(string asset) => _calls.GetValueOrDefault(asset);

        public Task<decimal> GetPriceAsync(string asset, CancellationToken ct) =>
            Task.FromResult(price(asset, _calls.AddOrUpdate(asset, 1, (_, n) => n + 1)));
    }

    private sealed class RecordingPublisher : IQuotePublisher
    {
        public ConcurrentQueue<Quote> Quotes { get; } = new();

        public Task<Quote> PublishAsync(string asset, decimal price, string source, CancellationToken ct)
        {
            var quote = new Quote(Guid.NewGuid().ToString("N"), asset, price, null, DateTimeOffset.UtcNow, source);
            Quotes.Enqueue(quote);
            return Task.FromResult(quote);
        }
    }

    private static (AssetPollers Pollers, RecordingPublisher Publisher, AssetStatusBoard Status) Create(
        IPriceSource source, LastQuoteTracker? lastQuotes = null)
    {
        if (lastQuotes is null)
        {
            lastQuotes = new LastQuoteTracker();
            lastQuotes.MarkReady();
        }

        var services = new ServiceCollection();
        // Same shape as the real pipeline, with tiny delays.
        services.AddResiliencePipeline(AssetPollers.PipelineKey, p => p.AddRetry(new()
        {
            ShouldHandle = new PredicateBuilder().Handle<PriceSourceException>(e => e.Transient),
            MaxRetryAttempts = 2,
            Delay = TimeSpan.FromMilliseconds(1),
        }));
        var pipelines = services.BuildServiceProvider().GetRequiredService<ResiliencePipelineProvider<string>>();

        var publisher = new RecordingPublisher();
        var status = new AssetStatusBoard(TimeProvider.System, source.Name);
        var pollers = new AssetPollers(source, publisher, status, pipelines, lastQuotes, TimeProvider.System, NullLogger<AssetPollers>.Instance);
        return (pollers, publisher, status);
    }

    private static async Task Eventually(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }

    [Fact]
    public async Task One_routine_per_asset_stopped_when_the_last_subscription_leaves()
    {
        var source = new FakeSource((_, n) => 10m + n);
        var (pollers, publisher, status) = Create(source);
        await using var _ = pollers;

        pollers.Reconcile(new HashSet<string> { "PETR4", "VALE3" });
        pollers.Reconcile(new HashSet<string> { "PETR4", "VALE3" }); // idempotent
        Assert.Equal(2, pollers.RunningAssets.Count);
        await Eventually(() => publisher.Quotes.Count(q => q.Asset == "VALE3") >= 2);

        pollers.Reconcile(new HashSet<string> { "PETR4" });
        Assert.Equal(["PETR4"], pollers.RunningAssets);
        Assert.Null(status.Get("VALE3"));

        var vale = source.Calls("VALE3");
        await Task.Delay(200);
        Assert.Equal(vale, source.Calls("VALE3"));
        Assert.True(source.Calls("PETR4") > 2);
    }

    [Fact]
    public async Task After_a_restart_the_simulated_walk_continues_from_the_last_published_quote()
    {
        // The restarted ingestor's tracker is still replaying raw-opportunities: nothing may be polled yet.
        var lastQuotes = new LastQuoteTracker();
        var source = new SimulatedPriceSource(new PriceSimulator(seed: 3), TimeSpan.FromMilliseconds(50), lastQuotes);
        var (pollers, publisher, _) = Create(source, lastQuotes);
        await using var _ = pollers;

        pollers.Reconcile(new HashSet<string> { "PETR4", "VALE3" });
        await Task.Delay(200);
        Assert.Empty(publisher.Quotes);

        // Replay finished: PETR4 was at 45.00 before the restart (base 38.50); VALE3 was never quoted.
        lastQuotes.Observe(new Quote("q-before", "PETR4", 45.00m, 44.90m, DateTimeOffset.UtcNow, QuoteSources.Simulated));
        lastQuotes.MarkReady();

        await Eventually(() => publisher.Quotes.Any(q => q.Asset == "PETR4") && publisher.Quotes.Any(q => q.Asset == "VALE3"));
        var firstPetr = publisher.Quotes.First(q => q.Asset == "PETR4").Price;
        Assert.InRange(firstPetr, 45.00m * (1 - (decimal)PriceSimulator.TrendStepMax) - 0.01m, 45.00m * (1 + (decimal)PriceSimulator.TrendStepMax) + 0.01m);
        Assert.Equal(PriceSimulator.BasePrices["VALE3"], publisher.Quotes.First(q => q.Asset == "VALE3").Price);
    }

    [Fact]
    public async Task Source_failures_are_retried_reported_and_do_not_stop_the_routine_or_others()
    {
        // PETR4: transient failure every other attempt (the retry hides it); BAD: always fails, then recovers.
        var badRecovered = false;
        var source = new FakeSource((asset, n) => asset switch
        {
            "PETR4" when n % 2 == 1 => throw new PriceSourceException("blip", transient: true),
            "BAD3" when !Volatile.Read(ref badRecovered) => throw new PriceSourceException("HTTP 404", transient: false),
            _ => 20m,
        });
        var (pollers, publisher, status) = Create(source);
        await using var _ = pollers;

        pollers.Reconcile(new HashSet<string> { "PETR4", "BAD3" });

        await Eventually(() => status.Get("BAD3")?.Status == AssetStatuses.Failing && source.Calls("BAD3") >= 3);
        var failing = status.Get("BAD3")!;
        Assert.Equal("HTTP 404", failing.LastError);
        Assert.NotNull(failing.FailingSince);
        await Eventually(() => publisher.Quotes.Count(q => q.Asset == "PETR4") >= 3);
        Assert.Equal(AssetStatuses.Ok, status.Get("PETR4")!.Status);

        // "Failing since" keeps the first failure time while it keeps failing.
        await Task.Delay(100);
        Assert.Equal(failing.FailingSince, status.Get("BAD3")!.FailingSince);

        Volatile.Write(ref badRecovered, true);
        await Eventually(() => status.Get("BAD3")?.Status == AssetStatuses.Ok);
        Assert.Null(status.Get("BAD3")!.FailingSince);
    }

    [Fact]
    public async Task Simulated_failures_are_retried_and_a_run_of_them_marks_the_asset_as_failing()
    {
        var lastQuotes = new LastQuoteTracker();
        lastQuotes.MarkReady();
        // Draws below the rate fail: fail, ok (the retry recovers), then fail, fail, fail (all 3 attempts), then ok.
        var draws = new Queue<double>([0.1, 0.9, 0.1, 0.1, 0.1]);
        var source = new SimulatedPriceSource(new PriceSimulator(seed: 1), TimeSpan.FromMilliseconds(50), lastQuotes,
            failureRate: 0.5, random: () => draws.TryDequeue(out var d) ? d : 0.9);
        var (pollers, publisher, status) = Create(source, lastQuotes);
        await using var _ = pollers;

        pollers.Reconcile(new HashSet<string> { "PETR4" });

        await Eventually(() => publisher.Quotes.Count >= 2 && status.Get("PETR4")?.Status == AssetStatuses.Ok);
        Assert.Equal(PriceSimulator.BasePrices["PETR4"], publisher.Quotes.First().Price); // a failed attempt does not move the walk

        // What went to system-status: the failing round in between, with the reason.
        var changes = new List<SystemStatusMessage>();
        while (status.Changes.TryRead(out var change)) changes.Add(change);
        Assert.Equal([AssetStatuses.Starting, AssetStatuses.Ok, AssetStatuses.Failing, AssetStatuses.Ok], changes.Select(c => c.Status));
        Assert.StartsWith("simulated failure for PETR4", changes[2].LastError);
    }

    [Fact]
    public async Task A_failure_rate_of_one_keeps_the_asset_failing_with_the_reason()
    {
        var lastQuotes = new LastQuoteTracker();
        lastQuotes.MarkReady();
        var source = new SimulatedPriceSource(new PriceSimulator(), TimeSpan.FromMilliseconds(50), lastQuotes, failureRate: 1);
        var (pollers, publisher, status) = Create(source, lastQuotes);
        await using var _ = pollers;

        pollers.Reconcile(new HashSet<string> { "VALE3" });

        await Eventually(() => status.Get("VALE3")?.Status == AssetStatuses.Failing);
        Assert.Contains("simulated failure for VALE3", status.Get("VALE3")!.LastError);
        Assert.Empty(publisher.Quotes);
    }

    [Fact]
    public async Task A_failure_rate_of_zero_never_fails()
    {
        var lastQuotes = new LastQuoteTracker();
        lastQuotes.MarkReady();
        var source = new SimulatedPriceSource(new PriceSimulator(), TimeSpan.FromSeconds(5), lastQuotes, failureRate: 0, random: () => 0);
        for (var i = 0; i < 50; i++) await source.GetPriceAsync("PETR4", default);
    }
}
