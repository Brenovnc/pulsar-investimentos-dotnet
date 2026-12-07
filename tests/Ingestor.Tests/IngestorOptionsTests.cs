using Microsoft.Extensions.Configuration;

namespace Ingestor.Tests;

public class IngestorOptionsTests
{
    private static IngestorOptions Read(string? failureRate) =>
        IngestorOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["SIMULATED_FAILURE_RATE"] = failureRate })
            .Build());

    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("0", 0)]
    [InlineData("0.25", 0.25)]
    [InlineData("1", 1)]
    public void Failure_rate_defaults_to_zero_and_reads_a_fraction(string? text, double expected) =>
        Assert.Equal(expected, Read(text).SimulatedFailureRate);

    [Theory]
    [InlineData("-0.1")]
    [InlineData("1.5")]
    [InlineData("0,5")]
    [InlineData("metade")]
    public void Failure_rate_outside_zero_to_one_is_refused(string text) =>
        Assert.Throws<InvalidOperationException>(() => Read(text));
}
