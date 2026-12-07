using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Subscriptions;

public static class MonitoredAssets
{
    /// <summary>Distinct assets the user has a price or pattern subscription for, sorted.</summary>
    public static Task<List<string>> ForUserAsync(AppDbContext db, string userId, CancellationToken ct) =>
        db.PriceSubscriptions.Where(s => s.UserId == userId).Select(s => s.Asset)
            .Union(db.PatternSubscriptions.Where(s => s.UserId == userId).Select(s => s.Asset))
            .OrderBy(a => a)
            .ToListAsync(ct);
}
