using System.Threading.RateLimiting;
using Vora.Application.Books.Activity;

namespace Vora.Api.Extensions;

/// <summary>A device that fails on every page must not fill the log, and neither must one that makes up a new device id each time.</summary>
public sealed class ReaderErrorLimiter : IReaderErrorLimiter, IDisposable
{
    public const int PerDevice = 6;
    public const int PerProfile = 30;

    private readonly PartitionedRateLimiter<(Guid Profile, string Device)> _limiter = PartitionedRateLimiter.CreateChained(
        PartitionedRateLimiter.Create<(Guid Profile, string Device), (Guid, string)>(from => RateLimitPartition.GetFixedWindowLimiter(from, _ => AMinute(PerDevice))),
        PartitionedRateLimiter.Create<(Guid Profile, string Device), Guid>(from => RateLimitPartition.GetFixedWindowLimiter(from.Profile, _ => AMinute(PerProfile))));

    public bool Allows(Guid profileId, string device)
    {
        using var lease = _limiter.AttemptAcquire((profileId, device));
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();

    private static FixedWindowRateLimiterOptions AMinute(int permits) => new() { PermitLimit = permits, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 };
}
