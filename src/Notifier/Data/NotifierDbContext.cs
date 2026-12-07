using Microsoft.EntityFrameworkCore;
using Shared.Notifications;

namespace Notifier.Data;

/// <summary>Only the columns of AspNetUsers the notifier needs.</summary>
public sealed class UserContact
{
    public required string Id { get; set; }
    public string? Email { get; set; }
    public bool EmailConfirmed { get; set; }
}

public sealed class PriceSubscriptionRef
{
    public Guid Id { get; set; }
    public required string UserId { get; set; }
}

public sealed class PatternSubscriptionRef
{
    public Guid Id { get; set; }
    public required string UserId { get; set; }
}

/// <summary>
/// The notifier's view of the API's database. The API owns the schema and applies the migrations; this context only
/// maps the tables the notifier reads (users, subscriptions, preferences) and the one it writes (notifications).
/// </summary>
public sealed class NotifierDbContext(DbContextOptions<NotifierDbContext> options) : DbContext(options)
{
    public DbSet<UserContact> Users => Set<UserContact>();
    public DbSet<PriceSubscriptionRef> PriceSubscriptions => Set<PriceSubscriptionRef>();
    public DbSet<PatternSubscriptionRef> PatternSubscriptions => Set<PatternSubscriptionRef>();
    public DbSet<EmailPreference> EmailPreferences => Set<EmailPreference>();
    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<UserContact>().ToTable("AspNetUsers");
        b.Entity<PriceSubscriptionRef>().ToTable("PriceSubscriptions");
        b.Entity<PatternSubscriptionRef>().ToTable("PatternSubscriptions");
        b.Entity<EmailPreference>(e =>
        {
            e.ToTable("EmailPreferences");
            e.HasKey(x => x.UserId);
            e.Property(x => x.Frequency).HasConversion<string>();
        });
        b.Entity<Notification>(e =>
        {
            e.ToTable("Notifications");
            e.Property(x => x.Frequency).HasConversion<string>();
            e.Property(x => x.Status).HasConversion<string>();
        });
    }
}
