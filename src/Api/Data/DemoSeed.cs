using Api.Pulsar;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Shared.Contracts;

namespace Api.Data;

/// <summary>
/// Demo data for a first look (SEED_DEMO=true): a confirmed user with a few subscriptions. Only rows are written; the
/// reconciliation that runs when the API starts deploys the Functions and publishes to the topics, like for any other
/// subscription whose broker step was missed. A public, throw-away account: never turn this on outside a demo.
/// </summary>
public static class DemoSeed
{
    public const string Email = "demo@pulsar.example";
    public const string Password = "demo12345";

    /// <summary>Creates the demo user once; if it exists, nothing changes (what the user deleted stays deleted).</summary>
    public static async Task<bool> EnsureAsync(IServiceProvider services, ILogger logger, CancellationToken ct = default)
    {
        var users = services.GetRequiredService<UserManager<AppUser>>();
        var db = services.GetRequiredService<AppDbContext>();

        if (await users.FindByEmailAsync(Email) is not null) return false;

        var user = new AppUser { UserName = Email, Email = Email, EmailConfirmed = true };
        var created = await users.CreateAsync(user, Password);
        if (!created.Succeeded)
        {
            logger.LogError("Could not create the demo user: {Errors}", string.Join("; ", created.Errors.Select(e => e.Description)));
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        // Targets close to the simulator's base prices (PETR4 38.50, VALE3 61.20), so crossings are easy to provoke.
        foreach (var (asset, rule, target) in new[] { ("PETR4", PriceRule.Gte, 40m), ("VALE3", PriceRule.Lte, 58m) })
        {
            var id = Guid.CreateVersion7();
            db.PriceSubscriptions.Add(new PriceSubscription
            {
                Id = id, UserId = user.Id, Asset = asset, Rule = rule, TargetPrice = target,
                FunctionName = PriceFunction.NameFor(id), CreatedAt = now,
            });
        }
        db.PatternSubscriptions.Add(new PatternSubscription
        {
            Id = Guid.CreateVersion7(), UserId = user.Id, Asset = "VALE3", Pattern = CepPatterns.ConsecutiveDrops, Count = 3, CreatedAt = now,
        });
        db.PatternSubscriptions.Add(new PatternSubscription
        {
            Id = Guid.CreateVersion7(), UserId = user.Id, Asset = "PETR4", Pattern = CepPatterns.PercentDrop, Pct = 1.5m, WindowSecs = 300, CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Demo user {Email} created with 4 subscriptions (SEED_DEMO)", Email);
        return true;
    }
}
