using System.Diagnostics;

namespace Vora.Api.Extensions;

public static class DatabaseStartupWait
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    public static async Task<bool> UntilReachableAsync(
        Func<CancellationToken, Task<bool>> canConnectAsync,
        TimeSpan limit,
        TimeSpan interval,
        Action onFirstMiss,
        CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        var missed = false;

        while (true)
        {
            if (await ReachableAsync(canConnectAsync, cancellationToken))
            {
                return true;
            }

            if (Stopwatch.GetElapsedTime(started) + interval > limit)
            {
                return false;
            }

            if (!missed)
            {
                missed = true;
                onFirstMiss();
            }

            await Task.Delay(interval, cancellationToken);
        }
    }

    private static async Task<bool> ReachableAsync(Func<CancellationToken, Task<bool>> canConnectAsync, CancellationToken cancellationToken)
    {
        try
        {
            return await canConnectAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }
}
