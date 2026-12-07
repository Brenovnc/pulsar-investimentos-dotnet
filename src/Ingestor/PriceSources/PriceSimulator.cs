namespace Ingestor.PriceSources;

/// <summary>
/// Random walk per asset with occasional trends (several drops or rises in a row) so the CEP patterns happen.
/// Each asset has its own random generator, so with a seed its sequence does not depend on other assets or timing.
/// </summary>
public sealed class PriceSimulator(int? seed = null)
{
    public static readonly IReadOnlyDictionary<string, decimal> BasePrices = new Dictionary<string, decimal>
    {
        ["PETR4"] = 38.50m,
        ["VALE3"] = 61.20m,
        ["ITUB4"] = 35.80m,
        ["MGLU3"] = 9.40m,
    };

    /// <summary>Largest relative change of a plain random-walk step.</summary>
    public const double WalkStepMax = 0.004;
    /// <summary>Relative change of each step inside a trend.</summary>
    public const double TrendStepMin = 0.002, TrendStepMax = 0.008;
    public const int TrendLengthMin = 3, TrendLengthMax = 6;
    /// <summary>Chance, per step outside a trend, that a trend starts.</summary>
    public const double TrendProbability = 0.08;
    /// <summary>Prices stay within base * (1 ± Band).</summary>
    public const decimal Band = 0.5m;

    private readonly Dictionary<string, AssetState> _assets = [];
    private readonly Lock _lock = new();

    /// <summary>
    /// Next price of the asset. The first call for an asset continues the walk from <paramref name="lastPublished"/>
    /// (the asset's last quote on the topic, e.g. before a restart), or returns the base price when there is none.
    /// Later calls ignore <paramref name="lastPublished"/>.
    /// </summary>
    public decimal Next(string asset, decimal? lastPublished = null)
    {
        lock (_lock)
        {
            if (!_assets.TryGetValue(asset, out var state))
            {
                var random = seed is { } s ? new Random(unchecked(s * 397 ^ (int)StableHash(asset))) : new Random();
                state = new AssetState(BasePriceOf(asset), random, lastPublished is > 0 ? lastPublished : null);
                _assets[asset] = state;
                if (lastPublished is not > 0) return state.Price;
            }
            return state.Step();
        }
    }

    /// <summary>From the table, or derived from the ticker (deterministic, between 5.00 and 99.99).</summary>
    public static decimal BasePriceOf(string asset) =>
        BasePrices.TryGetValue(asset, out var price) ? price : 5m + StableHash(asset) % 9500 / 100m;

    // string.GetHashCode is randomized per process; FNV-1a is stable.
    private static uint StableHash(string text)
    {
        var hash = 2166136261u;
        foreach (var c in text) hash = unchecked((hash ^ c) * 16777619u);
        return hash;
    }

    private sealed class AssetState
    {
        private readonly Random _random;
        private readonly decimal _min, _max;
        private int _trendLeft, _direction;

        public AssetState(decimal basePrice, Random random, decimal? start)
        {
            _random = random;
            _min = Round(basePrice * (1 - Band));
            _max = Round(basePrice * (1 + Band));
            // The band stays around the base price: an absurd manual quote is pulled back to its edge.
            Price = start is { } p ? Math.Clamp(Round(p), _min, _max) : basePrice;
        }

        public decimal Price { get; private set; }

        public decimal Step()
        {
            if (_trendLeft == 0 && _random.NextDouble() < TrendProbability)
            {
                _trendLeft = _random.Next(TrendLengthMin, TrendLengthMax + 1);
                _direction = _random.Next(2) == 0 ? -1 : 1;
            }

            decimal next;
            if (_trendLeft > 0)
            {
                _trendLeft--;
                var change = _direction * Uniform(TrendStepMin, TrendStepMax);
                next = Round(Price * (1 + (decimal)change));
                // A trend step must really move, or rounding would break "N drops in a row".
                if (next == Price) next = Price + _direction * 0.01m;
            }
            else
            {
                next = Round(Price * (1 + (decimal)Uniform(-WalkStepMax, WalkStepMax)));
            }

            Price = Math.Clamp(next, _min, _max);
            return Price;
        }

        private double Uniform(double min, double max) => min + _random.NextDouble() * (max - min);

        private static decimal Round(decimal price) => Math.Round(price, 2, MidpointRounding.AwayFromZero);
    }
}
