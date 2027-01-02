using Vora.Domain.Entities.Streaming;
using Vora.Domain.Enums;

namespace Vora.Application.Downloads.Copies;

public static class OfflineCopyUpkeep
{
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(7);
    public static readonly TimeSpan KeptOnceCollected = TimeSpan.FromHours(1);
    public static readonly TimeSpan FailureStands = TimeSpan.FromHours(1);

    public static bool IsDone(OfflineCopy copy, DateTime now) => copy.Status switch
    {
        _ when copy.Requests.Count == 0 => true,
        OfflineCopyStatus.Ready => IsCollected(copy) && copy.Requests.Max(r => r.CollectedAt) < now - KeptOnceCollected || copy.FinishedAt < now - KeptFor,
        OfflineCopyStatus.Failed => copy.FinishedAt < now - KeptFor,
        _ => copy.Requests.Max(r => r.RequestedAt) < now - KeptFor
    };

    public static bool IsCollected(OfflineCopy copy) => copy.Requests.All(r => r.CollectedAt != null);

    public static OfflineCopy? Next(IReadOnlyCollection<OfflineCopy> copies, long limitBytes, long? freeBytes, long keepFree)
    {
        var used = copies.Where(copy => copy.Status == OfflineCopyStatus.Ready).Sum(copy => copy.SizeBytes ?? 0);
        return copies
            .Where(copy => copy.Status == OfflineCopyStatus.Waiting)
            .Where(copy => used + copy.EstimatedBytes <= limitBytes && (freeBytes is not { } free || copy.EstimatedBytes + keepFree <= free))
            .OrderBy(copy => copy.CreatedAt)
            .ThenBy(copy => copy.Id)
            .FirstOrDefault();
    }
}
