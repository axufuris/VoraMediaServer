using Microsoft.Extensions.Logging;

namespace Vora.Transcoding.Hosting;

public static class KeepAwake
{
    public const string Reason = "Vora is streaming, recording or transcoding.";
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    public static async Task RunAsync(ISleepBlocker blocker, Func<CancellationToken, Task<bool>> busyAsync, TimeSpan interval, ILogger logger, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await CheckAsync(blocker, busyAsync, logger, cancellationToken);
                await Task.Delay(interval, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            blocker.Hold(false);
        }
    }

    public static async Task CheckAsync(ISleepBlocker blocker, Func<CancellationToken, Task<bool>> busyAsync, ILogger logger, CancellationToken cancellationToken)
    {
        bool busy;
        try
        {
            busy = await busyAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not tell whether anything is playing; keeping the sleep setting as it was.");
            return;
        }

        var was = blocker.Holding;
        blocker.Hold(busy);
        if (blocker.Holding != was)
        {
            logger.LogInformation(blocker.Holding
                ? "Keeping this PC awake while Vora is streaming, recording or transcoding."
                : "Nothing is streaming, recording or transcoding; this PC may sleep again.");
        }
    }
}
