using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Shared.Contracts;

namespace Ingestor.PriceSources;

/// <summary>Quotes from https://brapi.dev (one request per asset and interval).</summary>
public sealed class BrapiPriceSource : IPriceSource
{
    public static readonly Uri BaseAddress = new("https://brapi.dev/");

    private readonly HttpClient _http;
    private readonly IngestorOptions _options;

    public BrapiPriceSource(HttpClient http, IngestorOptions options)
    {
        _http = http;
        _options = options;
        _http.BaseAddress ??= BaseAddress;
        // Header instead of ?token= so the token never shows up in logged URLs.
        if (options.BrapiToken is not null)
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.BrapiToken);
    }

    public string Name => QuoteSources.Brapi;

    public TimeSpan Interval => _options.BrapiInterval;

    public bool IsAvailableAt(DateTimeOffset now) =>
        !_options.BrapiMarketHoursOnly || B3Session.IsOpen(now, _options.BrapiMarketOpen, _options.BrapiMarketClose);

    public async Task<decimal> GetPriceAsync(string asset, CancellationToken ct)
    {
        using var response = await _http.GetAsync($"api/quote/{Uri.EscapeDataString(asset)}", ct);
        if (!response.IsSuccessStatusCode)
        {
            var code = (int)response.StatusCode;
            var transient = code >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests;
            throw new PriceSourceException($"brapi answered HTTP {code} for {asset}", transient);
        }

        BrapiResponse? body;
        try
        {
            body = await response.Content.ReadFromJsonAsync<BrapiResponse>(ct);
        }
        catch (JsonException)
        {
            throw new PriceSourceException("brapi answered with unreadable JSON", transient: true);
        }

        var price = body?.Results?.FirstOrDefault(r => string.Equals(r.Symbol, asset, StringComparison.OrdinalIgnoreCase))?.RegularMarketPrice;
        if (price is not > 0)
            throw new PriceSourceException($"brapi returned no price for {asset}", transient: false);
        return Math.Round(price.Value, 2, MidpointRounding.AwayFromZero);
    }

    private sealed record BrapiResponse(List<BrapiResult>? Results);

    private sealed record BrapiResult(string? Symbol, decimal? RegularMarketPrice);
}
