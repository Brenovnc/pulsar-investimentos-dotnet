using System.Text.RegularExpressions;

namespace Shared;

/// <summary>B3 tickers without the Yahoo-style ".SA" suffix: PETR4, BOVA11.</summary>
public static partial class Tickers
{
    // Four letters + one or two digits.
    [GeneratedRegex(@"^[A-Z]{4}\d{1,2}$")]
    private static partial Regex B3Pattern();

    /// <summary>Trims, upper-cases and drops a trailing ".SA" ("petr4.sa" -> "PETR4").</summary>
    public static string Normalize(string? input)
    {
        var ticker = (input ?? "").Trim().ToUpperInvariant();
        return ticker.EndsWith(".SA", StringComparison.Ordinal) ? ticker[..^3] : ticker;
    }

    /// <summary>True for an already normalized B3 ticker.</summary>
    public static bool IsValid(string ticker) => B3Pattern().IsMatch(ticker);
}
