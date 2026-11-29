using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Vora.Application.Iptv;

public static class LiveInputFeed
{
    public static void Start(Process process, Func<Stream, CancellationToken, Task> copyAsync, ILogger logger)
    {
        Stream destination;
        try
        {
            destination = process.StandardInput.BaseStream;
        }
        catch (InvalidOperationException)
        {
            return;
        }
        _ = Task.Run(() => RunAsync(process, destination, copyAsync, logger));
    }

    private static async Task RunAsync(Process process, Stream destination, Func<Stream, CancellationToken, Task> copyAsync, ILogger logger)
    {
        using var stop = new CancellationTokenSource();
        _ = StopWhenExitedAsync(process, stop);
        try
        {
            await copyAsync(destination, stop.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
            logger.LogDebug("The live stream fed to FFmpeg ended ({Reason}).", ex.GetType().Name);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The live stream fed to FFmpeg stopped.");
        }
        finally
        {
            try
            {
                destination.Dispose();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                logger.LogDebug("FFmpeg's input was already closed.");
            }
            await stop.CancelAsync();
        }
    }

    private static async Task StopWhenExitedAsync(Process process, CancellationTokenSource stop)
    {
        try
        {
            await process.WaitForExitAsync(stop.Token);
            await stop.CancelAsync();
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or ObjectDisposedException)
        {
            return;
        }
    }
}
