using System.Security.Claims;
using Api.Data;
using Api.Pulsar;
using Api.Realtime;
using Microsoft.EntityFrameworkCore;

namespace Api.Subscriptions;

public static class SubscriptionEndpoints
{
    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(5);
    // Registering a Function uploads its code and waits for the functions worker: slower than a publish.
    private static readonly TimeSpan DeployTimeout = TimeSpan.FromSeconds(30);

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

        // A rule already satisfied at creation does not fire: the Function only reacts to crossings.
        group.MapPost("/price", async (CreatePriceSubscriptionRequest req, ClaimsPrincipal user, AppDbContext db,
            IDesiredAssetsPublisher desiredAssets, IPriceFunctions functions, MarketConnections connections, SubscriptionLimits limits,
            ILoggerFactory loggers, CancellationToken ct) =>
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
                FunctionName = PriceFunction.NameFor(id),
                CreatedAt = DateTimeOffset.UtcNow,
            };

            // Counting and inserting under the user lock, in one transaction: simultaneous creations cannot pass the limit.
            await using (var tx = await db.Database.BeginTransactionAsync(ct))
            {
                await SubscriptionLimits.LockUserAsync(db, sub.UserId, ct);
                var used = await db.PriceSubscriptions.CountAsync(s => s.UserId == sub.UserId, ct);
                if (used >= limits.PriceSubscriptions)
                    return LimitReached("Price target", "price", used, limits.PriceSubscriptions);
                db.PriceSubscriptions.Add(sub);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            await connections.SyncUserAsync(sub.UserId, ct);

            var log = Logger(loggers);
            await TryBrokerAsync(t => functions.DeployAsync(sub, t), DeployTimeout, "deploy the Function", id, log, ct);
            await TryBrokerAsync(t => desiredAssets.PublishAsync(id.ToString(), sub.Asset, t), PublishTimeout, "publish to desired-assets", id, log, ct);
            return Results.Created($"/api/subscriptions/price/{id}", ToResponse(sub));
        });

        group.MapDelete("/price/{id:guid}", async (Guid id, ClaimsPrincipal user, AppDbContext db,
            IDesiredAssetsPublisher desiredAssets, IPriceFunctions functions, MarketConnections connections, ILoggerFactory loggers, CancellationToken ct) =>
        {
            var functionName = await db.PriceSubscriptions
                .Where(s => s.Id == id && s.UserId == UserId(user))
                .Select(s => s.FunctionName)
                .FirstOrDefaultAsync(ct);
            if (functionName is null) return Results.NotFound();
            if (await db.PriceSubscriptions.Where(s => s.Id == id).ExecuteDeleteAsync(ct) == 0) return Results.NotFound();
            await connections.SyncUserAsync(UserId(user), ct);

            var log = Logger(loggers);
            await TryBrokerAsync(t => functions.RemoveAsync(functionName, t), DeployTimeout, "delete the Function", id, log, ct);
            await TryBrokerAsync(t => desiredAssets.RemoveAsync(id.ToString(), t), PublishTimeout, "remove from desired-assets", id, log, ct);
            return Results.NoContent();
        });

        group.MapGet("/pattern", async (ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
            await db.PatternSubscriptions.AsNoTracking()
                .Where(s => s.UserId == UserId(user))
                .OrderBy(s => s.CreatedAt)
                .Select(s => ToResponse(s))
                .ToListAsync(ct));

        group.MapPost("/pattern", async (CreatePatternSubscriptionRequest req, ClaimsPrincipal user, AppDbContext db,
            IDesiredAssetsPublisher desiredAssets, ICepSubscriptionsPublisher cepSubscriptions, MarketConnections connections,
            SubscriptionLimits limits, ILoggerFactory loggers, CancellationToken ct) =>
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

            await using (var tx = await db.Database.BeginTransactionAsync(ct))
            {
                await SubscriptionLimits.LockUserAsync(db, sub.UserId, ct);
                var used = await db.PatternSubscriptions.CountAsync(s => s.UserId == sub.UserId, ct);
                if (used >= limits.PatternSubscriptions)
                    return LimitReached("Pattern", "pattern", used, limits.PatternSubscriptions);
                db.PatternSubscriptions.Add(sub);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            await connections.SyncUserAsync(sub.UserId, ct);

            var log = Logger(loggers);
            await TryBrokerAsync(t => cepSubscriptions.PublishAsync(CepSubscriptionMessages.From(sub), t), PublishTimeout, "publish to cep-subscriptions", sub.Id, log, ct);
            await TryBrokerAsync(t => desiredAssets.PublishAsync(sub.Id.ToString(), sub.Asset, t), PublishTimeout, "publish to desired-assets", sub.Id, log, ct);
            return Results.Created($"/api/subscriptions/pattern/{sub.Id}", ToResponse(sub));
        });

        group.MapDelete("/pattern/{id:guid}", async (Guid id, ClaimsPrincipal user, AppDbContext db,
            IDesiredAssetsPublisher desiredAssets, ICepSubscriptionsPublisher cepSubscriptions, MarketConnections connections, ILoggerFactory loggers, CancellationToken ct) =>
        {
            var deleted = await db.PatternSubscriptions
                .Where(s => s.Id == id && s.UserId == UserId(user))
                .ExecuteDeleteAsync(ct);
            if (deleted == 0) return Results.NotFound();
            await connections.SyncUserAsync(UserId(user), ct);

            var log = Logger(loggers);
            await TryBrokerAsync(t => cepSubscriptions.RemoveAsync(id.ToString(), t), PublishTimeout, "remove from cep-subscriptions", id, log, ct);
            await TryBrokerAsync(t => desiredAssets.RemoveAsync(id.ToString(), t), PublishTimeout, "remove from desired-assets", id, log, ct);
            return Results.NoContent();
        });
    }

    /// <summary>
    /// Runs a broker step after the commit. Postgres is the source of truth: if the broker is unreachable the change
    /// is kept and the reconciliation (<see cref="PulsarStartup"/>) applies it later.
    /// </summary>
    private static async Task TryBrokerAsync(Func<CancellationToken, Task> step, TimeSpan timeout, string what,
        Guid subscriptionId, ILogger log, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await step(cts.Token);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            log.LogWarning(ex, "Could not {What} for subscription {SubscriptionId}; the reconciliation will retry", what, subscriptionId);
        }
    }

    // 409 with the numbers, so the interface can show the usage ("10 of 10").
    private static IResult LimitReached(string what, string kind, int used, int limit) =>
        Results.Json(new { title = $"{what} limit reached: {used} of {limit}. Delete one to create another.", kind, used, limit },
            statusCode: StatusCodes.Status409Conflict);

    private static ILogger Logger(ILoggerFactory loggers) => loggers.CreateLogger(typeof(SubscriptionEndpoints));

    private static string UserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private static PriceSubscriptionResponse ToResponse(PriceSubscription s) =>
        new(s.Id, s.Asset, s.Rule.ToString().ToLowerInvariant(), s.TargetPrice, s.FunctionName, s.CreatedAt);

    private static PatternSubscriptionResponse ToResponse(PatternSubscription s) =>
        new(s.Id, s.Asset, s.Pattern, s.Count, s.Pct, s.WindowSecs, s.CreatedAt);
}
