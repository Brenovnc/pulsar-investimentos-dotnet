using System.Net.Http.Json;
using System.Text.Json;
using DotPulsar;
using DotPulsar.Abstractions;
using DotPulsar.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Shared;
using Shared.Contracts;
using Shared.DesiredAssets;
using Shared.Pulsar;
using Shared.Quotes;
using Testcontainers.Pulsar;

namespace Ingestor.Tests;

/// <summary>One real Pulsar standalone (same image as the Compose file) for the replay tests.</summary>
public sealed class PulsarFixture : IAsyncLifetime
{
    private readonly PulsarContainer _container = new PulsarBuilder("apachepulsar/pulsar:4.0.14").Build();
    public IPulsarClient Client { get; private set; } = null!;
    public HttpClient Admin { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        Client = PulsarClient.Builder().ServiceUrl(new Uri(_container.GetBrokerAddress())).Build();
        Admin = new HttpClient { BaseAddress = new Uri(_container.GetServiceAddress()) };
    }

    public async Task DisposeAsync()
    {
        await Client.DisposeAsync();
        Admin.Dispose();
        await _container.DisposeAsync();
    }

    /// <summary>Runs compaction now (instead of waiting for the threshold) and waits for it to finish.</summary>
    public async Task CompactAsync(string topic)
    {
        var path = "admin/v2/" + topic.Replace("://", "/") + "/compaction";
        (await Admin.PutAsync(path, null)).EnsureSuccessStatusCode();
        for (var i = 0; i < 60; i++)
        {
            var status = await Admin.GetFromJsonAsync<JsonElement>(path);
            switch (status.GetProperty("status").GetString())
            {
                case "SUCCESS": return;
                case "ERROR": throw new InvalidOperationException("Compaction failed: " + status);
            }
            await Task.Delay(500);
        }
        throw new TimeoutException("Compaction did not finish.");
    }
}

public class PulsarReplayTests(PulsarFixture pulsar) : IClassFixture<PulsarFixture>
{
    private static string NewTopic(string name) => $"persistent://public/default/{name}-{Guid.NewGuid():N}";

    private async Task<DesiredAssetsState> ReadStateAsRestartedIngestorAsync(string topic)
    {
        var state = new DesiredAssetsState();
        await using var reader = pulsar.Client.NewReader()
            .Topic(topic)
            .StartMessageId(MessageId.Earliest)
            .ReadCompacted(true)
            .Create();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await TopicReplay.ReadToEndAsync(reader, m => state.Apply(m.Key, m.Data), timeout.Token, TimeSpan.FromSeconds(3));
        return state;
    }

    [Fact]
    public async Task Desired_assets_state_survives_restarts_and_compaction_including_removals()
    {
        var topic = NewTopic("desired-assets");
        await using var producer = pulsar.Client.NewProducer().Topic(topic).Create();
        async Task Send(string key, string? asset) =>
            await producer.NewMessage().Key(key).Send(asset is null ? [] : MessageJson.Serialize(new DesiredAsset(asset)));

        await Send("s1", "PETR4");
        await Send("s2", "VALE3");
        await Send("s3", "PETR4");
        await Send("s2", null);
        await Send("s1", "ITUB4");

        var expectedBefore = new Dictionary<string, string> { ["s1"] = "ITUB4", ["s3"] = "PETR4" };
        Assert.Equal(expectedBefore, (await ReadStateAsRestartedIngestorAsync(topic)).AssetBySubscription);

        // Compacted part + uncompacted tail that ends with a tombstone.
        await pulsar.CompactAsync(topic);
        await Send("s4", "MGLU3");
        await Send("s3", null);

        var expected = new Dictionary<string, string> { ["s1"] = "ITUB4", ["s4"] = "MGLU3" };
        Assert.Equal(expected, (await ReadStateAsRestartedIngestorAsync(topic)).AssetBySubscription);

        // Compacting again removes the final tombstone itself: the replay must still finish with the same state.
        await pulsar.CompactAsync(topic);
        Assert.Equal(expected, (await ReadStateAsRestartedIngestorAsync(topic)).AssetBySubscription);
    }

    [Fact]
    public async Task Empty_topic_replays_to_an_empty_state()
    {
        Assert.Empty((await ReadStateAsRestartedIngestorAsync(NewTopic("empty"))).AssetBySubscription);
    }

    [Fact]
    public async Task Previous_price_survives_a_restart_and_includes_other_publishers()
    {
        // The real raw-opportunities topic of the test broker; a ticker of its own isolates the test.
        var asset = "TEST" + Random.Shared.Next(10, 99);

        await using (var first = await StartPublisherAsync())
        {
            var q1 = await first.Publisher.PublishAsync(asset, 10.00m, "simulated", CancellationToken.None);
            var q2 = await first.Publisher.PublishAsync(asset, 10.50m, "simulated", CancellationToken.None);
            Assert.Null(q1.PreviousPrice);
            Assert.Equal(10.00m, q2.PreviousPrice);
        }

        // Another service (the API's "Simular cotação") publishes while the ingestor is down.
        await using (var api = await StartPublisherAsync())
            Assert.Equal(10.50m, (await api.Publisher.PublishAsync(asset, 20m, "manual", CancellationToken.None)).PreviousPrice);

        // The restarted ingestor continues from the last published quote, whoever published it.
        await using var restarted = await StartPublisherAsync();
        Assert.Equal(20m, (await restarted.Publisher.PublishAsync(asset, 10.60m, "simulated", CancellationToken.None)).PreviousPrice);
    }

    [Fact]
    public async Task Compacted_replay_has_the_last_quote_per_asset_plus_every_quote_after_the_compaction()
    {
        // The real raw-opportunities topic (LastQuoteFollower reads it); tickers of its own isolate the test.
        var suffix = Random.Shared.Next(100, 999);
        string a = "CPA" + suffix, b = "CPB" + suffix, c = "CPC" + suffix;

        await using (var publisher = await StartPublisherAsync())
        {
            foreach (var (asset, price) in new[] { (a, 10m), (a, 11m), (b, 20m), (a, 12m), (b, 21m) })
                await publisher.Publisher.PublishAsync(asset, price, "simulated", CancellationToken.None);

            await pulsar.CompactAsync(Topics.RawOpportunities);

            foreach (var (asset, price) in new[] { (a, 13m), (c, 30m), (a, 14m) })
                await publisher.Publisher.PublishAsync(asset, price, "simulated", CancellationToken.None);
        }

        var ours = new HashSet<string> { a, b, c };
        async Task<List<(string, decimal)>> ReadAsync(bool compacted)
        {
            var quotes = new List<(string, decimal)>();
            await using var reader = pulsar.Client.NewReader()
                .Topic(Topics.RawOpportunities)
                .StartMessageId(MessageId.Earliest)
                .ReadCompacted(compacted)
                .Create();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await TopicReplay.ReadToEndAsync(reader, m =>
            {
                if (MessageJson.Deserialize<Quote>(m.Data) is { } q && ours.Contains(q.Asset)) quotes.Add((q.Asset, q.Price));
            }, timeout.Token, TimeSpan.FromSeconds(3));
            return quotes;
        }

        // The stream still has every quote (what subscriptions such as the Functions and the cep-worker consume).
        Assert.Equal([(a, 10m), (a, 11m), (b, 20m), (a, 12m), (b, 21m), (a, 13m), (c, 30m), (a, 14m)], await ReadAsync(compacted: false));

        // Compacted: the newest quote of each asset up to the compaction, then everything published after it, in order.
        Assert.Equal([(a, 12m), (b, 21m), (a, 13m), (c, 30m), (a, 14m)], await ReadAsync(compacted: true));

        // A restarted ingestor (or API) ends up with the right previous price for every asset.
        await using var restarted = await StartPublisherAsync();
        Assert.Equal(14m, (await restarted.Publisher.PublishAsync(a, 15m, "simulated", CancellationToken.None)).PreviousPrice);
        Assert.Equal(21m, (await restarted.Publisher.PublishAsync(b, 22m, "simulated", CancellationToken.None)).PreviousPrice);
        Assert.Equal(30m, (await restarted.Publisher.PublishAsync(c, 31m, "simulated", CancellationToken.None)).PreviousPrice);
    }

    private async Task<QuoteService> StartPublisherAsync()
    {
        var tracker = new LastQuoteTracker();
        var follower = new LastQuoteFollower(pulsar.Client, tracker, NullLogger<LastQuoteFollower>.Instance);
        await follower.StartAsync(CancellationToken.None);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await tracker.WaitReadyAsync(timeout.Token);
        return new QuoteService(follower, new PulsarQuotePublisher(pulsar.Client, tracker, TimeProvider.System));
    }

    private sealed record QuoteService(LastQuoteFollower Follower, PulsarQuotePublisher Publisher) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Follower.StopAsync(CancellationToken.None);
            Follower.Dispose();
            await Publisher.DisposeAsync();
        }
    }
}
