using Vora.Transcoding.Workers;

namespace Vora.Worker.Connection;

internal sealed record RunTimings(TimeSpan Heartbeat, TimeSpan FirstRetry, TimeSpan MaxRetry, TimeSpan ConnectTimeout, TimeSpan StopTimeout)
{
    public static RunTimings Default { get; } = new(
        WorkerProtocol.HeartbeatInterval,
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(5));

    public TimeSpan RetryDelay(int failures)
    {
        var doublings = Math.Clamp(failures - 1, 0, 20);
        var delay = FirstRetry * Math.Pow(2, doublings);
        return delay < MaxRetry ? delay : MaxRetry;
    }
}
