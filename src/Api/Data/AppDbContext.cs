using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Shared.Notifications;

namespace Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<AppUser>(options), IDataProtectionKeyContext
{
    // The key ring that signs the session cookie and the confirmation tokens: kept here so it survives recreating the API.
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<PriceSubscription> PriceSubscriptions => Set<PriceSubscription>();
    public DbSet<PatternSubscription> PatternSubscriptions => Set<PatternSubscription>();
    public DbSet<EmailPreference> EmailPreferences => Set<EmailPreference>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<PriceSubscription>(e =>
        {
            e.Property(x => x.Asset).HasMaxLength(12);
            e.Property(x => x.Rule).HasConversion<string>().HasMaxLength(3);
            e.Property(x => x.TargetPrice).HasPrecision(18, 4);
            e.Property(x => x.FunctionName).HasMaxLength(100);
            e.HasIndex(x => x.UserId);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PatternSubscription>(e =>
        {
            e.Property(x => x.Asset).HasMaxLength(12);
            e.Property(x => x.Pattern).HasMaxLength(30);
            e.Property(x => x.Pct).HasPrecision(9, 4);
            e.HasIndex(x => x.UserId);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Alert>(e =>
        {
            e.Property(x => x.AlertId).HasMaxLength(64);
            e.HasIndex(x => x.AlertId).IsUnique();
            e.Property(x => x.Kind).HasMaxLength(10);
            e.Property(x => x.Asset).HasMaxLength(12);
            e.Property(x => x.Price).HasPrecision(18, 4);
            e.Property(x => x.QuoteId).HasMaxLength(64);
            e.Property(x => x.Source).HasMaxLength(20);
            e.Property(x => x.Details).HasColumnType("jsonb");
            // History page: newest first, per user, optionally per subscription.
            e.HasIndex(x => new { x.UserId, x.ReceivedAt });
            e.HasIndex(x => new { x.UserId, x.SubscriptionId, x.ReceivedAt });
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<EmailPreference>(e =>
        {
            e.ToTable("EmailPreferences");
            e.HasKey(x => x.UserId);
            e.Property(x => x.Frequency).HasConversion<string>().HasMaxLength(10);
            e.HasOne<AppUser>().WithOne().HasForeignKey<EmailPreference>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        // Written by the notifier (one row per alert to e-mail); here only for the schema and its migrations.
        b.Entity<Notification>(e =>
        {
            e.Property(x => x.AlertId).HasMaxLength(64);
            e.HasIndex(x => x.AlertId).IsUnique();
            e.Property(x => x.Frequency).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Kind).HasMaxLength(10);
            e.Property(x => x.Asset).HasMaxLength(12);
            e.Property(x => x.Price).HasPrecision(18, 4);
            e.Property(x => x.Description).HasMaxLength(300);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.LastError).HasMaxLength(500);
            // The dispatcher's query: pending rows that are due.
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
            e.HasIndex(x => x.UserId);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
