using System.Threading.RateLimiting;

namespace Vora.Api.Hubs;

public sealed class WorkerJoinAttempts : IDisposable
{
    public const int PermitLimit = 10;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    private readonly PartitionedRateLimiter<string> _failures = PartitionedRateLimiter.Create<string, string>(address =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: address,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = PermitLimit,
                Window = Window,
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    public bool IsBlocked(string address) => _failures.GetStatistics(address)?.CurrentAvailablePermits <= 0;

    public bool Failed(string address)
    {
        using var lease = _failures.AttemptAcquire(address);
        return IsBlocked(address);
    }

    public void Dispose() => _failures.Dispose();
}
