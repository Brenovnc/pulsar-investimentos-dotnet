using Microsoft.Extensions.Logging;

namespace Shared.Pulsar;

public static class PulsarLoop
{
    /// <summary>
    /// Runs <paramref name="body"/> until shutdown. DotPulsar reconnects by itself; this covers a consumer or reader
    /// that faulted anyway: it is created again after a pause (unacknowledged messages are delivered again).
    /// </summary>
    public static async Task RunAsync(string what, Func<CancellationToken, Task> body, ILogger logger, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await body(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "{What} failed; starting again in 5 s", what);
                try { await Task.Delay(TimeSpan.FromSeconds(5), ct); }
                catch (OperationCanceledException) { return; }
            }
        }
    }
}
