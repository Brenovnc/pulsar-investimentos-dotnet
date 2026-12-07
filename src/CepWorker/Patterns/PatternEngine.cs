using System.Runtime.InteropServices;
using Shared.Alerts;
using Shared.Contracts;

namespace CepWorker.Patterns;

/// <summary>
/// Keeps the recent quotes of each asset this instance receives and turns each new quote into the alerts it fires.
/// No I/O and not thread-safe: one consumer loop owns it.
/// </summary>
public sealed class PatternEngine
{
    // Enough for the longest window and the longest run (count + 1 prices, plus one for the no-repeat check).
    private static readonly TimeSpan KeepFor = TimeSpan.FromSeconds(CepPatterns.MaxWindowSecs);
    private const int MinPoints = CepPatterns.MaxCount + 2;
    private const int MaxPoints = 50_000; // safety cap (a quote every second for ~14 h)

    private readonly Dictionary<string, List<PricePoint>> _history = [];

    /// <summary>
    /// Adds the quote to its asset's history and returns the alerts it fires for <paramref name="subscriptions"/>.
    /// A quote already seen (a redelivery) is evaluated again at its original position: same alerts, same ids,
    /// history unchanged.
    /// </summary>
    public IReadOnlyList<CepAlert> Process(Quote quote, IEnumerable<CepSubscriptionMessage> subscriptions)
    {
        if (!_history.TryGetValue(quote.Asset, out var history))
            _history[quote.Asset] = history = [];

        var index = history.FindLastIndex(p => p.QuoteId == quote.QuoteId);
        if (index < 0)
        {
            history.Add(new PricePoint(quote.QuoteId, quote.Timestamp, quote.Price));
            Trim(history);
            index = history.Count - 1;
        }
        var upToQuote = CollectionsMarshal.AsSpan(history)[..(index + 1)];

        var alerts = new List<CepAlert>();
        foreach (var subscription in subscriptions)
        {
            if (subscription.Asset == quote.Asset && PatternRules.Fires(subscription, upToQuote))
                alerts.Add(BuildAlert(subscription, quote, upToQuote));
        }
        return alerts;
    }

    private static void Trim(List<PricePoint> history)
    {
        var newest = history[^1].Timestamp;
        var remove = 0;
        while (history.Count - remove > MinPoints &&
               (history.Count - remove > MaxPoints || newest - history[remove].Timestamp > KeepFor))
            remove++;
        if (remove > 0) history.RemoveRange(0, remove);
    }

    private static CepAlert BuildAlert(CepSubscriptionMessage s, Quote quote, ReadOnlySpan<PricePoint> history)
    {
        decimal[] prices;
        decimal? dropPct = null;
        if (s.Pattern == CepPatterns.PercentDrop)
        {
            var window = TimeSpan.FromSeconds(s.WindowSecs!.Value);
            prices = [history[PatternRules.WindowStart(history, window)].Price, quote.Price];
            dropPct = Math.Round(PatternRules.PercentDropInWindow(history, window)!.Value, 2);
        }
        else
        {
            var run = history[^(s.Count!.Value + 1)..];
            prices = new decimal[run.Length];
            for (var i = 0; i < run.Length; i++) prices[i] = run[i].Price;
        }

        return new CepAlert(
            AlertId: AlertIds.For(s.SubscriptionId, quote.QuoteId),
            UserId: s.UserId,
            SubscriptionId: s.SubscriptionId,
            Asset: s.Asset,
            Price: quote.Price,
            QuoteId: quote.QuoteId,
            Timestamp: quote.Timestamp,
            Source: quote.Source,
            Pattern: s.Pattern,
            Count: s.Count,
            Pct: s.Pct,
            WindowSecs: s.WindowSecs,
            Prices: prices,
            DropPct: dropPct);
    }
}
