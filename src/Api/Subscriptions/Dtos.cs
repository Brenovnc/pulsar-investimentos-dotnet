namespace Api.Subscriptions;

public record CreatePriceSubscriptionRequest(string? Asset, string? Rule, decimal? TargetPrice);

public record PriceSubscriptionResponse(
    Guid Id, string Asset, string Rule, decimal TargetPrice, string FunctionName, DateTimeOffset CreatedAt);

public record CreatePatternSubscriptionRequest(string? Asset, string? Pattern, int? Count, decimal? Pct, int? WindowSecs);

public record PatternSubscriptionResponse(
    Guid Id, string Asset, string Pattern, int? Count, decimal? Pct, int? WindowSecs, DateTimeOffset CreatedAt);
