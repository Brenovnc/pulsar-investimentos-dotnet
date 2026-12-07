using DotPulsar;
using DotPulsar.Abstractions;
using DotPulsar.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Shared.Pulsar;

/// <summary>
/// Opens a reader on system-status (at the latest position, so nothing is consumed)
/// only to prove and log the connection to the broker.
/// </summary>
public sealed class PulsarConnectionLogger(IPulsarClient client, ILogger<PulsarConnectionLogger> logger, string serviceName)
    : BackgroundService
{
    /// <summary>Workers have no HTTP port; the Docker healthcheck tests for this file.</summary>
    public static readonly string HealthFile = Path.Combine(Path.GetTempPath(), "healthy");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("{Service} connecting to Pulsar...", serviceName);

        await using var reader = client.NewReader(DotPulsar.Schema.ByteArray)
            .StartMessageId(MessageId.Latest)
            .Topic(Topics.SystemStatus)
            .Create();

        var state = ReaderState.Disconnected;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var change = await reader.StateChangedFrom(state, stoppingToken);
                state = change.ReaderState;
                if (state == ReaderState.Connected)
                {
                    logger.LogInformation("{Service} connected to Pulsar", serviceName);
                    File.WriteAllText(HealthFile, "ok");
                }
                else
                {
                    logger.LogWarning("{Service} Pulsar connection state: {State}", serviceName, state);
                    File.Delete(HealthFile);
                }
                if (state is ReaderState.Closed or ReaderState.Faulted) break;
            }
        }
        catch (OperationCanceledException) { }
    }
}
