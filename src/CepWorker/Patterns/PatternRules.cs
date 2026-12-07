using Shared.Contracts;

namespace CepWorker.Patterns;

/// <summary>One quote in an asset's history.</summary>
public sealed record PricePoint(string QuoteId, DateTimeOffset Timestamp, decimal Price);

/// <summary>
/// The three CEP patterns as pure functions over an asset's history (oldest first, the current quote last).
/// </summary>
public static class PatternRules
{
    /// <summary>
    /// True when the last <paramref name="count"/> moves are all strictly in the same direction: "3 drops in a row"
    /// needs 4 prices, each lower than the one before. An unchanged price breaks the sequence.
    /// </summary>
    public static bool HasConsecutiveMoves(ReadOnlySpan<PricePoint> history, int count, bool rising)
    {
        if (count < 1 || history.Length < count + 1) return false;
        for (var i = history.Length - count; i < history.Length; i++)
        {
            var moved = rising ? history[i].Price > history[i - 1].Price : history[i].Price < history[i - 1].Price;
            if (!moved) return false;
        }
        return true;
    }

    /// <summary>
    /// Drop in percent from the oldest price inside the window that ends at the current quote to the current price
    /// (negative when the price rose). Null with fewer than two quotes in the window.
    /// </summary>
    public static decimal? PercentDropInWindow(ReadOnlySpan<PricePoint> history, TimeSpan window)
    {
        if (history.Length < 2) return null;
        var first = WindowStart(history, window);
        if (first == history.Length - 1 || history[first].Price == 0) return null;

        return (history[first].Price - history[^1].Price) / history[first].Price * 100;
    }

    /// <summary>Index of the oldest quote at most <paramref name="window"/> older than the current (last) one.</summary>
    public static int WindowStart(ReadOnlySpan<PricePoint> history, TimeSpan window)
    {
        var cutoff = history[^1].Timestamp - window;
        var first = history.Length - 1;
        while (first > 0 && history[first - 1].Timestamp >= cutoff) first--;
        return first;
    }

    /// <summary>Whether the subscription's pattern holds at the end of this history.</summary>
    public static bool Matches(CepSubscriptionMessage s, ReadOnlySpan<PricePoint> history) => s.Pattern switch
    {
        CepPatterns.ConsecutiveDrops => HasConsecutiveMoves(history, s.Count ?? 0, rising: false),
        CepPatterns.ConsecutiveRises => HasConsecutiveMoves(history, s.Count ?? 0, rising: true),
        CepPatterns.PercentDrop => s is { Pct: { } pct, WindowSecs: { } secs }
                                   && PercentDropInWindow(history, TimeSpan.FromSeconds(secs)) >= pct,
        _ => false,
    };

    /// <summary>
    /// No-repeat rule: a pattern fires only on the quote that makes it hold, i.e. it holds now and did not hold one
    /// quote earlier. While the sequence goes on (a 4th drop after "3 drops", or the price staying down in the
    /// window) it does not fire again; only after a quote that breaks it (a rise or an unchanged price, or the drop
    /// falling below the threshold) can it fire again.
    /// </summary>
    public static bool Fires(CepSubscriptionMessage s, ReadOnlySpan<PricePoint> history) =>
        history.Length > 0 && Matches(s, history) && !Matches(s, history[..^1]);
}
