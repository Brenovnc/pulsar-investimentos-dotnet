using Ingestor;
using Ingestor.Polling;
using Ingestor.PriceSources;
using Ingestor.Status;
using Polly;
using Polly.Retry;
using Polly.Timeout;
using Shared.Contracts;
using Shared.Pulsar;
using Shared.Quotes;

var builder = Host.CreateApplicationBuilder(args);

var options = IngestorOptions.FromConfiguration(builder.Configuration);
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddPulsarClient(builder.Configuration);
builder.Services.AddQuotePublishing();

if (options.PriceSource == QuoteSources.Brapi)
    builder.Services.AddHttpClient<IPriceSource, BrapiPriceSource>(http => http.BaseAddress = BrapiPriceSource.BaseAddress);
else
    builder.Services.AddSingleton<IPriceSource>(sp => new SimulatedPriceSource(
        new PriceSimulator(options.SimulatedSeed), options.SimulatedInterval, sp.GetRequiredService<LastQuoteTracker>(),
        options.SimulatedFailureRate));

// Transient source failures are retried with growing, jittered delays (about 1 s, 2 s, 4 s); after that the asset
// is reported as failing and the routine simply tries again at its next interval.
builder.Services.AddResiliencePipeline(AssetPollers.PipelineKey, pipeline => pipeline
    .AddRetry(new RetryStrategyOptions
    {
        ShouldHandle = new PredicateBuilder()
            .Handle<PriceSourceException>(e => e.Transient)
            .Handle<HttpRequestException>()
            .Handle<TimeoutRejectedException>(),
        MaxRetryAttempts = 3,
        Delay = TimeSpan.FromSeconds(1),
        BackoffType = DelayBackoffType.Exponential,
        UseJitter = true,
    })
    .AddTimeout(TimeSpan.FromSeconds(15)));

builder.Services.AddSingleton(sp => new AssetStatusBoard(
    sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<IPriceSource>().Name, sp.GetRequiredService<IPriceSource>().Interval));
builder.Services.AddSingleton<AssetPollers>();
builder.Services.AddHostedService<StatusReporter>();
builder.Services.AddHostedService<DesiredAssetsWorker>();

var host = builder.Build();
host.Services.GetRequiredService<ILogger<Program>>().LogInformation("Price source: {Source}{Seed}{Failures}", options.PriceSource,
    options.PriceSource == QuoteSources.Simulated && options.SimulatedSeed is { } seed ? $" (seed {seed})" : "",
    options.PriceSource == QuoteSources.Simulated && options.SimulatedFailureRate > 0
        ? $" (simulated failure rate {options.SimulatedFailureRate:P0})" : "");
host.Run();
