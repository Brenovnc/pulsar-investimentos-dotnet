using System.Collections.Concurrent;
using Api.Data;
using Api.Pulsar;
using Shared.Contracts;
using Shared.Quotes;

namespace Api.Tests;

/// <summary>Records desired-assets messages instead of sending them to a broker. Asset null = tombstone.</summary>
public sealed class FakeDesiredAssetsPublisher : IDesiredAssetsPublisher
{
    public ConcurrentQueue<(string SubscriptionId, string? Asset)> Messages { get; } = new();

    public Task PublishAsync(string subscriptionId, string asset, CancellationToken ct)
    {
        Messages.Enqueue((subscriptionId, asset));
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string subscriptionId, CancellationToken ct)
    {
        Messages.Enqueue((subscriptionId, null));
        return Task.CompletedTask;
    }

    public List<string?> For(Guid subscriptionId) =>
        Messages.Where(m => m.SubscriptionId == subscriptionId.ToString()).Select(m => m.Asset).ToList();
}

/// <summary>Records cep-subscriptions messages. Message null = tombstone.</summary>
public sealed class FakeCepSubscriptionsPublisher : ICepSubscriptionsPublisher
{
    public ConcurrentQueue<(string SubscriptionId, CepSubscriptionMessage? Message)> Messages { get; } = new();

    public Task PublishAsync(CepSubscriptionMessage subscription, CancellationToken ct)
    {
        Messages.Enqueue((subscription.SubscriptionId.ToString(), subscription));
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string subscriptionId, CancellationToken ct)
    {
        Messages.Enqueue((subscriptionId, null));
        return Task.CompletedTask;
    }

    public List<CepSubscriptionMessage?> For(Guid subscriptionId) =>
        Messages.Where(m => m.SubscriptionId == subscriptionId.ToString()).Select(m => m.Message).ToList();
}

/// <summary>Records Function deploys ("+name") and removals ("-name") instead of calling the Pulsar Admin API.</summary>
public sealed class FakePriceFunctions : IPriceFunctions
{
    public ConcurrentQueue<string> Calls { get; } = new();

    public Task DeployAsync(PriceSubscription subscription, CancellationToken ct)
    {
        Calls.Enqueue("+" + subscription.FunctionName);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string functionName, CancellationToken ct)
    {
        Calls.Enqueue("-" + functionName);
        return Task.CompletedTask;
    }

    public List<string> For(string functionName) => Calls.Where(c => c[1..] == functionName).ToList();
}

/// <summary>Records quotes; previous price = last quote recorded for the asset, like the real publisher.</summary>
public sealed class FakeQuotePublisher : IQuotePublisher
{
    private readonly Lock _lock = new();
    public List<Quote> Quotes { get; } = [];

    public Task<Quote> PublishAsync(string asset, decimal price, string source, CancellationToken ct)
    {
        lock (_lock)
        {
            var previous = Quotes.LastOrDefault(q => q.Asset == asset)?.Price;
            var quote = new Quote(Guid.NewGuid().ToString("N"), asset, price, previous, DateTimeOffset.UtcNow, source);
            Quotes.Add(quote);
            return Task.FromResult(quote);
        }
    }
}
