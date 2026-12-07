using System.Security.Claims;
using Api.Config;
using Api.Data;
using Api.Realtime;
using Api.Subscriptions;
using Microsoft.EntityFrameworkCore;
using Shared;
using Shared.Contracts;
using Shared.Quotes;

namespace Api.Quotes;

public record SimulateQuoteRequest(string? Asset, decimal? Price);
public record RecentQuotesResponse(string Asset, IReadOnlyList<RecentPrice> Prices);

public static class QuoteEndpoints
{
    public const string SimulateRateLimitPolicy = "simulate-quote";

    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(10);

    public static void MapQuoteEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/quotes").RequireAuthorization();

        // Last known quote of each asset the user monitors (assets without any quote yet are left out), to fill the
        // screen before the first live price arrives over SignalR.
        group.MapGet("/latest", async (ClaimsPrincipal user, AppDbContext db, LastQuoteTracker tracker, CancellationToken ct) =>
        {
            var assets = await MonitoredAssets.ForUserAsync(db, user.FindFirstValue(ClaimTypes.NameIdentifier)!, ct);
            return assets.Select(tracker.Get).OfType<Quote>().ToList();
        });

        // Recent prices of each monitored asset (oldest first), for the small charts of the pattern cards.
        group.MapGet("/recent", async (ClaimsPrincipal user, AppDbContext db, RecentQuotes recent, CancellationToken ct) =>
        {
            var assets = await MonitoredAssets.ForUserAsync(db, user.FindFirstValue(ClaimTypes.NameIdentifier)!, ct);
            return assets.Select(a => new RecentQuotesResponse(a, recent.Get(a))).ToList();
        });

        // Not mapped when turned off, so the route answers 404 as if the feature did not exist.
        if (!ConfigEndpoints.QuoteSimulationEnabled(app.ServiceProvider.GetRequiredService<IConfiguration>())) return;

        // "Simular cotação": publishes a manual quote that goes through the same pipeline as real ones. The quote is
        // shared: the Functions and pattern rules of every user of the asset evaluate it, and it becomes the previous
        // price of the next real quote. Hence ENABLE_QUOTE_SIMULATION (off outside a local demo).
        group.MapPost("/simulate", async (SimulateQuoteRequest req, ClaimsPrincipal user, AppDbContext db,
            IQuotePublisher publisher, CancellationToken ct) =>
        {
            var asset = Tickers.Normalize(req.Asset);
            var errors = new Dictionary<string, string[]>();
            if (!Tickers.IsValid(asset))
                errors["asset"] = ["Asset must be a B3 ticker such as PETR4 or BOVA11."];
            if (req.Price is not > 0 or > SubscriptionValidator.MaxPrice)
                errors["price"] = [$"Price must be greater than 0 and at most {SubscriptionValidator.MaxPrice:0}."];
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var monitored = await db.PriceSubscriptions.AnyAsync(s => s.UserId == userId && s.Asset == asset, ct)
                            || await db.PatternSubscriptions.AnyAsync(s => s.UserId == userId && s.Asset == asset, ct);
            if (!monitored)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["asset"] = ["You can only simulate quotes for assets you monitor."],
                });

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(PublishTimeout);
            try
            {
                var price = Math.Round(req.Price!.Value, 2, MidpointRounding.AwayFromZero);
                var quote = await publisher.PublishAsync(asset, price, QuoteSources.Manual, timeout.Token);
                return Results.Accepted(value: quote);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return Results.Problem("The message broker is unavailable. Try again in a moment.",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        }).RequireRateLimiting(SimulateRateLimitPolicy);
    }
}
