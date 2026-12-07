using System.Security.Claims;
using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Alerts;

public static class AlertEndpoints
{
    public const int MaxPageSize = 100;

    public static void MapAlertEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/alerts").RequireAuthorization();

        // The user's alerts, newest first; optionally those of one subscription (price or pattern).
        group.MapGet("/", async (Guid? subscriptionId, int? page, int? pageSize, ClaimsPrincipal user, AppDbContext db,
            CancellationToken ct) =>
        {
            var p = page ?? 1;
            var size = pageSize ?? 20;
            var errors = new Dictionary<string, string[]>();
            if (p < 1) errors["page"] = ["Page must be 1 or greater."];
            if (size is < 1 or > MaxPageSize) errors["pageSize"] = [$"Page size must be between 1 and {MaxPageSize}."];
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            var userId = UserId(user);
            var query = db.Alerts.AsNoTracking().Where(a => a.UserId == userId);
            if (subscriptionId is { } sub) query = query.Where(a => a.SubscriptionId == sub);

            var total = await query.CountAsync(ct);
            var rows = await query
                .OrderByDescending(a => a.ReceivedAt).ThenByDescending(a => a.Id)
                .Skip((p - 1) * size).Take(size)
                .ToListAsync(ct);
            return Results.Ok(new AlertPage(rows.Select(AlertResponse.From).ToList(), p, size, total));
        });

        // All of the user's unread alerts, not only those on one page (the dashboard badge).
        group.MapGet("/unread-count", async (ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var userId = UserId(user);
            var count = await db.Alerts.CountAsync(a => a.UserId == userId && a.ReadAt == null, ct);
            return Results.Ok(new UnreadCount(count));
        });

        // Idempotent: marking an alert already read keeps its first read time.
        group.MapPost("/{alertId}/read", async (string alertId, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var userId = UserId(user);
            var now = DateTimeOffset.UtcNow;
            var updated = await db.Alerts
                .Where(a => a.AlertId == alertId && a.UserId == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.ReadAt, a => a.ReadAt ?? now), ct);
            return updated == 0 ? Results.NotFound() : Results.NoContent();
        });
    }

    private static string UserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;
}
