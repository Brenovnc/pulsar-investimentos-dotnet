using System.Collections.Concurrent;
using System.Net.Http.Json;
using Api.Data;
using DotPulsar;
using DotPulsar.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Notifier;
using Notifier.Alerts;
using Notifier.Data;
using Notifier.Notifications;
using Shared.Contracts;
using Shared.Email;
using Shared.Notifications;
using Testcontainers.PostgreSql;
using Testcontainers.Pulsar;

namespace Notifier.Tests;

/// <summary>Records e-mails; can be told to fail the next sends.</summary>
public sealed class FakeEmailSender : IEmailSender
{
    public ConcurrentQueue<EmailMessage> Sent { get; } = new();
    public int Attempts;
    public int FailNext;

    public Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        Interlocked.Increment(ref Attempts);
        if (FailNext > 0)
        {
            FailNext--;
            throw new InvalidOperationException("SMTP server unavailable");
        }
        Sent.Enqueue(message);
        return Task.CompletedTask;
    }

    public List<EmailMessage> To(string address) => Sent.Where(m => m.To == address).ToList();
}

/// <summary>One Postgres container with the API's schema, shared by the database tests (each one creates its own user).</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").Build();
    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        await using var db = ApiDb();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    public AppDbContext ApiDb() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).Options);
}

[CollectionDefinition("postgres")]
public class PostgresCollection : ICollectionFixture<PostgresFixture>;

/// <summary>Postgres plus a real Pulsar standalone (same image as the Compose file), for the alert consumer.</summary>
public sealed class PulsarFixture : IAsyncLifetime
{
    private readonly PulsarContainer _pulsar = new PulsarBuilder("apachepulsar/pulsar:4.0.14").Build();
    public PostgresFixture Postgres { get; } = new();
    public IPulsarClient Client { get; private set; } = null!;
    public HttpClient Admin { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await Task.WhenAll(Postgres.InitializeAsync(), _pulsar.StartAsync());
        Client = PulsarClient.Builder().ServiceUrl(new Uri(_pulsar.GetBrokerAddress())).Build();
        Admin = new HttpClient { BaseAddress = new Uri(_pulsar.GetServiceAddress()) };
    }

    public async Task DisposeAsync()
    {
        await Client.DisposeAsync();
        Admin.Dispose();
        await Task.WhenAll(Postgres.DisposeAsync(), _pulsar.DisposeAsync().AsTask());
    }

    public async Task<bool> HasSubscriptionAsync(string topic, string subscription)
    {
        var response = await Admin.GetAsync("admin/v2/" + topic.Replace("://", "/") + "/subscriptions");
        return response.IsSuccessStatusCode && (await response.Content.ReadFromJsonAsync<string[]>())!.Contains(subscription);
    }
}

[CollectionDefinition("pulsar")]
public class PulsarCollection : ICollectionFixture<PulsarFixture>;

public static class Eventually
{
    public static async Task HoldsAsync(Func<Task<bool>> condition, string because, int timeoutSeconds = 30)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Timed out waiting for {because}");
            await Task.Delay(200);
        }
    }
}

/// <summary>The notifier's intake and dispatcher on a fake clock and a fake SMTP server.</summary>
public sealed class NotifierHarness
{
    public FakeTimeProvider Time { get; } = new(DateTimeOffset.UtcNow);
    public FakeEmailSender Email { get; } = new();
    public NotificationIntake Intake { get; }
    public NotificationDispatcher Dispatcher { get; }
    private readonly PostgresFixture _pg;

    public NotifierHarness(PostgresFixture pg, NotifierOptions? options = null)
    {
        _pg = pg;
        var services = new ServiceCollection()
            .AddDbContext<NotifierDbContext>(o => o.UseNpgsql(pg.ConnectionString))
            .BuildServiceProvider();
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        options ??= new NotifierOptions();
        Intake = new NotificationIntake(scopes, options, Time, NullLogger<NotificationIntake>.Instance);
        Dispatcher = new NotificationDispatcher(scopes, Email, new EmailOptions(), options, Time, NullLogger<NotificationDispatcher>.Instance);
    }

    /// <summary>A user with one pattern subscription on <paramref name="asset"/>; returns (user id, e-mail, subscription id).</summary>
    public async Task<(string UserId, string Email, Guid SubscriptionId)> NewUserAsync(
        bool emailConfirmed = true, EmailFrequency? frequency = null, string asset = "PETR4")
    {
        var email = $"user{Guid.NewGuid():N}@example.com";
        var user = new AppUser { UserName = email, Email = email, NormalizedEmail = email.ToUpperInvariant(), EmailConfirmed = emailConfirmed };
        var subscription = new PatternSubscription
        {
            Id = Guid.CreateVersion7(), UserId = user.Id, Asset = asset, Pattern = "consecutive_drops", Count = 3, CreatedAt = DateTimeOffset.UtcNow,
        };
        await using var db = _pg.ApiDb();
        db.Users.Add(user);
        db.PatternSubscriptions.Add(subscription);
        if (frequency is { } f) db.EmailPreferences.Add(new EmailPreference { UserId = user.Id, Frequency = f });
        await db.SaveChangesAsync();
        return (user.Id, email, subscription.Id);
    }

    public static IncomingAlert Alert(string userId, Guid subscriptionId, string asset = "PETR4", string? alertId = null,
        DateTimeOffset? at = null) =>
        new(alertId ?? Guid.NewGuid().ToString("N"), userId, subscriptionId, AlertKinds.Pattern, asset, 37.10m,
            at ?? DateTimeOffset.UtcNow, "3 quedas seguidas (R$ 38,00 → R$ 37,80 → R$ 37,50 → R$ 37,10)");

    public async Task<List<Notification>> NotificationsOfAsync(string userId)
    {
        await using var db = _pg.ApiDb();
        return await db.Notifications.AsNoTracking().Where(n => n.UserId == userId).OrderBy(n => n.Id).ToListAsync();
    }
}
