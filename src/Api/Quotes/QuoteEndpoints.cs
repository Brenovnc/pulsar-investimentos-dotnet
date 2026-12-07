using System.Security.Claims;
using Api.Data;
using Api.Subscriptions;
using Microsoft.EntityFrameworkCore;
using Shared;
using Shared.Contracts;
using Shared.Quotes;

namespace Api.Quotes;

public record SimulateQuoteRequest(string? Asset, decimal? Price);

public static class QuoteEndpoints
{
    public const string SimulateRateLimitPolicy = "simulate-quote";

    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(10);

    public static void MapQuoteEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/quotes").RequireAuthorization();

        // "Simular cotação": publishes a manual quote that goes through the same pipeline as real ones.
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
