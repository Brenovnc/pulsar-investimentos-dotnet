using System.Text.RegularExpressions;
using Api.Data;
using Shared.Contracts;

namespace Api.Subscriptions;

/// <summary>Pure validation (no I/O). Returns field -> messages, empty when valid.</summary>
public static partial class SubscriptionValidator
{
    public const decimal MaxPrice = 1_000_000m;

    // B3 tickers: four letters + one or two digits (PETR4, BOVA11).
    [GeneratedRegex(@"^[A-Z]{4}\d{1,2}$")]
    private static partial Regex TickerPattern();

    public static string NormalizeAsset(string? asset) => (asset ?? "").Trim().ToUpperInvariant();

    public static bool TryParseRule(string? rule, out PriceRule parsed)
    {
        switch (rule?.Trim().ToLowerInvariant())
        {
            case "gte": parsed = PriceRule.Gte; return true;
            case "lte": parsed = PriceRule.Lte; return true;
            default: parsed = default; return false;
        }
    }

    public static Dictionary<string, string[]> Validate(CreatePriceSubscriptionRequest r)
    {
        var errors = new Dictionary<string, string[]>();
        ValidateAsset(r.Asset, errors);
        if (!TryParseRule(r.Rule, out _))
            errors["rule"] = ["Use 'gte' (price at or above) or 'lte' (price at or below)."];
        if (r.TargetPrice is not > 0 or > MaxPrice)
            errors["targetPrice"] = [$"Target price must be greater than 0 and at most {MaxPrice:0}."];
        return errors;
    }

    public static Dictionary<string, string[]> Validate(CreatePatternSubscriptionRequest r)
    {
        var errors = new Dictionary<string, string[]>();
        ValidateAsset(r.Asset, errors);

        switch (r.Pattern)
        {
            case CepPatterns.ConsecutiveDrops or CepPatterns.ConsecutiveRises:
                if (r.Count is not (>= 2 and <= 20))
                    errors["count"] = ["Count must be between 2 and 20."];
                if (r.Pct is not null) errors["pct"] = ["Not used by this pattern."];
                if (r.WindowSecs is not null) errors["windowSecs"] = ["Not used by this pattern."];
                break;
            case CepPatterns.PercentDrop:
                if (r.Pct is not (> 0 and <= 100))
                    errors["pct"] = ["Percentage must be greater than 0 and at most 100."];
                if (r.WindowSecs is not (>= 10 and <= 86_400))
                    errors["windowSecs"] = ["Window must be between 10 and 86400 seconds."];
                if (r.Count is not null) errors["count"] = ["Not used by this pattern."];
                break;
            default:
                errors["pattern"] =
                    [$"Use '{CepPatterns.ConsecutiveDrops}', '{CepPatterns.ConsecutiveRises}' or '{CepPatterns.PercentDrop}'."];
                break;
        }
        return errors;
    }

    private static void ValidateAsset(string? asset, Dictionary<string, string[]> errors)
    {
        if (!TickerPattern().IsMatch(NormalizeAsset(asset)))
            errors["asset"] = ["Asset must be a B3 ticker such as PETR4 or BOVA11."];
    }
}
