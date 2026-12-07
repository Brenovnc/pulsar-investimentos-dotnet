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
                    HealthFile.MarkHealthy();
                }
                else
                {
                    logger.LogWarning("{Service} Pulsar connection state: {State}", serviceName, state);
                    HealthFile.MarkUnhealthy();
                }
                if (state is ReaderState.Closed or ReaderState.Faulted) break;
            }
        }
        catch (OperationCanceledException) { }
    }
}
