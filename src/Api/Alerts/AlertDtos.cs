using System.Text.Json;
using Api.Data;

namespace Api.Alerts;

/// <summary>An alert as the browser sees it, over HTTP and SignalR. Id is the deterministic alert id.</summary>
public sealed record AlertResponse(
    string Id,
    string Kind,
    Guid SubscriptionId,
    string Asset,
    decimal Price,
    string QuoteId,
    DateTimeOffset Timestamp,
    string Source,
    JsonElement Details,
    DateTimeOffset ReceivedAt,
    DateTimeOffset? ReadAt)
{
    public static AlertResponse From(Alert a) =>
        new(a.AlertId, a.Kind, a.SubscriptionId, a.Asset, a.Price, a.QuoteId, a.QuoteTimestamp, a.Source,
            JsonSerializer.Deserialize<JsonElement>(a.Details), a.ReceivedAt, a.ReadAt);
}

public sealed record AlertPage(IReadOnlyList<AlertResponse> Items, int Page, int PageSize, int Total);

public sealed record UnreadCount(int Count);
