using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<AppUser>(options)
{
    public DbSet<PriceSubscription> PriceSubscriptions => Set<PriceSubscription>();
    public DbSet<PatternSubscription> PatternSubscriptions => Set<PatternSubscription>();
    public DbSet<EmailPreference> EmailPreferences => Set<EmailPreference>();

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

        b.Entity<EmailPreference>(e =>
        {
            e.HasKey(x => x.UserId);
            e.Property(x => x.Frequency).HasConversion<string>().HasMaxLength(10);
            e.HasOne<AppUser>().WithOne().HasForeignKey<EmailPreference>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
