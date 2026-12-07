using Ingestor.PriceSources;

namespace Ingestor.Tests;

public class PriceSimulatorTests
{
    private static List<decimal> Run(PriceSimulator simulator, string asset, int count) =>
        Enumerable.Range(0, count).Select(_ => simulator.Next(asset)).ToList();

    [Fact]
    public void Same_seed_gives_the_same_sequence()
    {
        Assert.Equal(Run(new PriceSimulator(42), "PETR4", 500), Run(new PriceSimulator(42), "PETR4", 500));
    }

    [Fact]
    public void Different_seeds_give_different_sequences()
    {
        Assert.NotEqual(Run(new PriceSimulator(1), "PETR4", 100), Run(new PriceSimulator(2), "PETR4", 100));
    }

    [Fact]
    public void An_assets_sequence_does_not_depend_on_other_assets()
    {
        var alone = Run(new PriceSimulator(7), "PETR4", 200);

        var mixed = new PriceSimulator(7);
        var interleaved = new List<decimal>();
        for (var i = 0; i < 200; i++)
        {
            mixed.Next("VALE3");
            interleaved.Add(mixed.Next("PETR4"));
            mixed.Next("ABCD3");
        }

        Assert.Equal(alone, interleaved);
    }

    [Fact]
    public void Known_tickers_start_at_their_table_price()
    {
        var simulator = new PriceSimulator(1);
        foreach (var (asset, price) in PriceSimulator.BasePrices)
            Assert.Equal(price, simulator.Next(asset));
    }

    [Fact]
    public void Continues_from_the_last_published_price_instead_of_the_base_price()
    {
        var simulator = new PriceSimulator(11);

        var first = simulator.Next("PETR4", lastPublished: 45.00m);
        Assert.NotEqual(45.00m, first); // one step of the walk, not a repeat of the last quote
        Assert.True(Math.Abs(first - 45.00m) <= 45.00m * (decimal)PriceSimulator.TrendStepMax + 0.01m);

        // Once the asset is known its own state rules; later "last published" values are ignored.
        var second = simulator.Next("PETR4", lastPublished: 10m);
        Assert.True(Math.Abs(second - first) <= first * (decimal)PriceSimulator.TrendStepMax + 0.01m);

        // Same seed and same starting point: the continuation is reproducible.
        Assert.Equal(first, new PriceSimulator(11).Next("PETR4", 45.00m));
    }

    [Fact]
    public void Base_price_is_used_only_without_a_previous_quote()
    {
        Assert.Equal(38.50m, new PriceSimulator(1).Next("PETR4", lastPublished: null));
    }

    [Fact]
    public void A_last_price_far_outside_the_band_is_pulled_back_to_its_edge()
    {
        var max = Math.Round(PriceSimulator.BasePriceOf("PETR4") * (1 + PriceSimulator.Band), 2);
        var first = new PriceSimulator(1).Next("PETR4", lastPublished: 1000m); // e.g. an absurd manual quote
        Assert.True(first <= max && first >= max * (1 - (decimal)PriceSimulator.TrendStepMax) - 0.01m);
    }

    [Theory]
    [InlineData("ABCD3")]
    [InlineData("WXYZ11")]
    [InlineData("BOVA11")]
    public void Unknown_tickers_get_a_deterministic_base_price_from_the_name(string asset)
    {
        var price = PriceSimulator.BasePriceOf(asset);
        Assert.Equal(price, PriceSimulator.BasePriceOf(asset));
        Assert.InRange(price, 5m, 99.99m);
        Assert.Equal(price, Math.Round(price, 2));
        Assert.Equal(price, new PriceSimulator().Next(asset)); // same base even without a seed
    }

    [Fact]
    public void Different_unknown_tickers_usually_get_different_base_prices()
    {
        var prices = new[] { "ABCD3", "EFGH4", "IJKL5", "MNOP6", "QRST11" }.Select(PriceSimulator.BasePriceOf);
        Assert.True(prices.Distinct().Count() >= 4);
    }

    [Theory]
    [InlineData("PETR4", 1)]
    [InlineData("MGLU3", 2)]
    [InlineData("ABCD3", 3)]
    public void Every_step_stays_within_the_limits(string asset, int seed)
    {
        var prices = Run(new PriceSimulator(seed), asset, 5000);
        var basePrice = PriceSimulator.BasePriceOf(asset);

        for (var i = 1; i < prices.Count; i++)
        {
            var change = Math.Abs(prices[i] - prices[i - 1]);
            // Largest step: a trend step, plus one cent of rounding.
            Assert.True(change <= prices[i - 1] * (decimal)PriceSimulator.TrendStepMax + 0.01m,
                $"step {i}: {prices[i - 1]} -> {prices[i]}");
            Assert.InRange(prices[i], basePrice * (1 - PriceSimulator.Band) - 0.01m, basePrice * (1 + PriceSimulator.Band) + 0.01m);
            Assert.Equal(prices[i], Math.Round(prices[i], 2));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(99)]
    public void Trends_of_several_drops_and_rises_in_a_row_happen(int seed)
    {
        var prices = Run(new PriceSimulator(seed), "PETR4", 5000);

        // A plain random-walk step rarely moves this much, and almost never six times in a row in the same
        // direction (about 0.03% of the time); a trend of maximum length always does.
        var strong = (double)PriceSimulator.TrendStepMin * 0.9;
        int StrongRuns(int direction)
        {
            int runs = 0, length = 0;
            for (var i = 1; i < prices.Count; i++)
            {
                var relative = (double)((prices[i] - prices[i - 1]) / prices[i - 1]) * direction;
                length = relative >= strong ? length + 1 : 0;
                if (length == PriceSimulator.TrendLengthMax) runs++;
            }
            return runs;
        }

        Assert.True(StrongRuns(-1) >= 10, $"strong drop runs: {StrongRuns(-1)}");
        Assert.True(StrongRuns(+1) >= 10, $"strong rise runs: {StrongRuns(+1)}");
    }

    [Fact]
    public void Trend_steps_always_move_the_price_even_for_cheap_tickers()
    {
        // At 5.00 a 0.2% step is one cent; rounding must never turn a trend step into "no change".
        var prices = Run(new PriceSimulator(5), "MGLU3", 3000);
        var longestDrop = 0;
        for (int i = 1, length = 0; i < prices.Count; i++)
        {
            length = prices[i] < prices[i - 1] ? length + 1 : 0;
            longestDrop = Math.Max(longestDrop, length);
        }
        Assert.True(longestDrop >= PriceSimulator.TrendLengthMin);
    }
}
