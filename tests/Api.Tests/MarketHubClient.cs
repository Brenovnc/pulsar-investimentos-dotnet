using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace Api.Tests;

/// <summary>SignalR client on /hubs/market with the session of an <see cref="ApiClient"/>; records what it receives.</summary>
public sealed class MarketHubClient : IAsyncDisposable
{
    private readonly HubConnection _connection;
    private readonly TaskCompletionSource<JsonElement> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ConcurrentQueue<JsonElement> Alerts { get; } = new();
    public ConcurrentQueue<JsonElement> Prices { get; } = new();
    public ConcurrentQueue<JsonElement> Statuses { get; } = new();

    private MarketHubClient(ApiFactory factory, ApiClient? session)
    {
        var server = factory.Server;
        var cookie = session?.Cookies.GetCookieHeader(server.BaseAddress);
        _connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, "hubs/market"), o =>
            {
                // The test server has no network listener: requests go straight to its handler, over long polling.
                o.HttpMessageHandlerFactory = _ => server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling;
                if (!string.IsNullOrEmpty(cookie)) o.Headers["Cookie"] = cookie;
            })
            .Build();
        _connection.On<JsonElement>("alert", Alerts.Enqueue);
        _connection.On<JsonElement>("price", Prices.Enqueue);
        _connection.On<JsonElement>("systemStatus", Statuses.Enqueue);
        _connection.On<JsonElement>("ready", e => _ready.TrySetResult(e));
    }

    /// <summary>Connects and waits for "ready" (asset groups joined). Without a session the start fails with 401.</summary>
    public static async Task<MarketHubClient> ConnectAsync(ApiFactory factory, ApiClient? session)
    {
        var client = new MarketHubClient(factory, session);
        await client._connection.StartAsync();
        client.ReadyAssets = (await client._ready.Task.WaitAsync(TimeSpan.FromSeconds(10)))
            .GetProperty("assets").EnumerateArray().Select(a => a.GetString()!).ToList();
        return client;
    }

    public IReadOnlyList<string> ReadyAssets { get; private set; } = [];

    public static List<string> Ids(IEnumerable<JsonElement> alerts) => alerts.Select(a => a.GetProperty("id").GetString()!).ToList();

    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}

public static class Eventually
{
    /// <summary>Polls until <paramref name="condition"/> holds; fails the test after <paramref name="seconds"/>.</summary>
    public static async Task HoldsAsync(Func<bool> condition, int seconds = 30, string? because = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) Assert.Fail("Timed out waiting: " + (because ?? "condition"));
            await Task.Delay(50);
        }
    }

    /// <summary>
    /// Repeats <paramref name="act"/> until <paramref name="condition"/> holds. For readers that start at the newest
    /// message: whatever was sent before they connected is never delivered.
    /// </summary>
    public static async Task RepeatUntilAsync(Func<Task> act, Func<bool> condition, int seconds = 60, string? because = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            await act();
            for (var i = 0; i < 10; i++)
            {
                if (condition()) return;
                await Task.Delay(50);
            }
            if (DateTime.UtcNow > deadline) Assert.Fail("Timed out waiting: " + (because ?? "condition"));
        }
    }
}
