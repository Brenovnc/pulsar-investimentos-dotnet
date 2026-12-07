using Shared.Contracts;
using static Notifier.BrazilFormat;

namespace Notifier.Alerts;

/// <summary>An alert from alerts-price or alerts-cep, reduced to what an e-mail needs.</summary>
public sealed record IncomingAlert(
    string AlertId,
    string UserId,
    Guid SubscriptionId,
    string Kind,
    string Asset,
    decimal Price,
    DateTimeOffset QuoteTimestamp,
    string Description)
{
    public const int MaxDescriptionLength = 300;

    public static IncomingAlert? From(PriceAlert? a)
    {
        if (a is null) return null;
        var direction = a.Rule == PriceRules.Gte ? "subiu" : "caiu";
        return Create(a.AlertId, a.UserId, a.SubscriptionId, AlertKinds.Price, a.Asset, a.Price, a.Timestamp,
            $"{direction} até o alvo de {Money(a.TargetPrice)} ({Money(a.PreviousPrice)} → {Money(a.Price)})");
    }

    public static IncomingAlert? From(CepAlert? a)
    {
        if (a is null) return null;
        var prices = string.Join(" → ", (a.Prices ?? []).Select(Money));
        var description = a.Pattern switch
        {
            CepPatterns.ConsecutiveDrops => $"{a.Count} quedas seguidas ({prices})",
            CepPatterns.ConsecutiveRises => $"{a.Count} altas seguidas ({prices})",
            CepPatterns.PercentDrop =>
                $"queda de {Number(a.DropPct ?? 0)}% em {Duration(a.WindowSecs ?? 0)}, limite de {Number(a.Pct ?? 0)}% ({prices})",
            _ => $"padrão {a.Pattern} ({prices})",
        };
        return Create(a.AlertId, a.UserId, a.SubscriptionId, AlertKinds.Pattern, a.Asset, a.Price, a.Timestamp, description);
    }

    // Checked against the column sizes: a row Postgres would reject is dropped here, with a clear log line.
    private static IncomingAlert? Create(string? alertId, string? userId, Guid subscriptionId, string kind, string? asset,
        decimal price, DateTimeOffset timestamp, string description)
    {
        if (alertId is not { Length: > 0 and <= 64 } || userId is not { Length: > 0 } || subscriptionId == Guid.Empty
            || asset is not { Length: > 0 and <= 12 })
            return null;
        if (description.Length > MaxDescriptionLength) description = description[..(MaxDescriptionLength - 1)] + "…";
        return new IncomingAlert(alertId, userId, subscriptionId, kind, asset, price, timestamp, description);
    }
}
