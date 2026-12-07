using System.Security.Claims;
using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Subscriptions;

public static class SubscriptionEndpoints
{
    public static void MapSubscriptionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/subscriptions").RequireAuthorization();

        // Listing is a pure read: no deploys, no publishing, no writes.
        group.MapGet("/price", async (ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
            await db.PriceSubscriptions.AsNoTracking()
                .Where(s => s.UserId == UserId(user))
                .OrderBy(s => s.CreatedAt)
                .Select(s => ToResponse(s))
                .ToListAsync(ct));

        group.MapPost("/price", async (CreatePriceSubscriptionRequest req, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var errors = SubscriptionValidator.Validate(req);
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            SubscriptionValidator.TryParseRule(req.Rule, out var rule);
            var id = Guid.CreateVersion7();
            var sub = new PriceSubscription
            {
                Id = id,
                UserId = UserId(user),
                Asset = SubscriptionValidator.NormalizeAsset(req.Asset),
                Rule = rule,
                TargetPrice = req.TargetPrice!.Value,
                FunctionName = $"price-{id:N}",
                CreatedAt = DateTimeOffset.UtcNow,
            };
            db.PriceSubscriptions.Add(sub);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/subscriptions/price/{id}", ToResponse(sub));
        });

        group.MapDelete("/price/{id:guid}", async (Guid id, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var deleted = await db.PriceSubscriptions
                .Where(s => s.Id == id && s.UserId == UserId(user))
                .ExecuteDeleteAsync(ct);
            return deleted == 0 ? Results.NotFound() : Results.NoContent();
        });

        group.MapGet("/pattern", async (ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
            await db.PatternSubscriptions.AsNoTracking()
                .Where(s => s.UserId == UserId(user))
                .OrderBy(s => s.CreatedAt)
                .Select(s => ToResponse(s))
                .ToListAsync(ct));

        group.MapPost("/pattern", async (CreatePatternSubscriptionRequest req, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var errors = SubscriptionValidator.Validate(req);
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            var sub = new PatternSubscription
            {
                Id = Guid.CreateVersion7(),
                UserId = UserId(user),
                Asset = SubscriptionValidator.NormalizeAsset(req.Asset),
                Pattern = req.Pattern!,
                Count = req.Count,
                Pct = req.Pct,
                WindowSecs = req.WindowSecs,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            db.PatternSubscriptions.Add(sub);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/subscriptions/pattern/{sub.Id}", ToResponse(sub));
        });

        group.MapDelete("/pattern/{id:guid}", async (Guid id, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var deleted = await db.PatternSubscriptions
                .Where(s => s.Id == id && s.UserId == UserId(user))
                .ExecuteDeleteAsync(ct);
            return deleted == 0 ? Results.NotFound() : Results.NoContent();
        });
    }

    private static string UserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private static PriceSubscriptionResponse ToResponse(PriceSubscription s) =>
        new(s.Id, s.Asset, s.Rule.ToString().ToLowerInvariant(), s.TargetPrice, s.FunctionName, s.CreatedAt);

    private static PatternSubscriptionResponse ToResponse(PatternSubscription s) =>
        new(s.Id, s.Asset, s.Pattern, s.Count, s.Pct, s.WindowSecs, s.CreatedAt);
}
