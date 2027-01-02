using Microsoft.EntityFrameworkCore;
using Vora.Application.Downloads.Copies;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class OfflineCopyRepository(VoraDbContext context) : IOfflineCopyRepository
{
    public Task<OfflineCopy?> FindAsync(Guid partId, OfflineQuality quality, string sourceVersion, CancellationToken cancellationToken = default) =>
        context.OfflineCopies.AsNoTracking().FirstOrDefaultAsync(c => c.MediaPartId == partId && c.Quality == quality && c.SourceVersion == sourceVersion, cancellationToken);

    public Task<OfflineCopy?> GetAsync(Guid copyId, CancellationToken cancellationToken = default) =>
        context.OfflineCopies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == copyId, cancellationToken);

    public async Task<OfflineCopy> AddAsync(OfflineCopy copy, CancellationToken cancellationToken = default)
    {
        context.OfflineCopies.Add(copy);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return copy;
        }
        catch (DbUpdateException)
        {
            context.Entry(copy).State = EntityState.Detached;
            if (await FindAsync(copy.MediaPartId, copy.Quality, copy.SourceVersion, cancellationToken) is { } stored) return stored;
            throw;
        }
    }

    public async Task<Guid> RequestAsync(Guid copyId, Guid profileId, Guid? clientDeviceId, CancellationToken cancellationToken = default)
    {
        if (await AskAgainAsync(copyId, profileId, clientDeviceId, cancellationToken) is { } known) return known;

        var request = new OfflineCopyRequest { OfflineCopyId = copyId, ProfileId = profileId, ClientDeviceId = clientDeviceId };
        context.OfflineCopyRequests.Add(request);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return request.Id;
        }
        catch (DbUpdateException)
        {
            context.Entry(request).State = EntityState.Detached;
            if (await AskAgainAsync(copyId, profileId, clientDeviceId, cancellationToken) is { } stored) return stored;
            throw;
        }
    }

    public Task TryAgainAsync(Guid copyId, CancellationToken cancellationToken = default) =>
        context.OfflineCopies.Where(c => c.Id == copyId).ExecuteUpdateAsync(set => set
            .SetProperty(c => c.Status, OfflineCopyStatus.Waiting)
            .SetProperty(c => c.Problem, (string?)null)
            .SetProperty(c => c.FinishedAt, (DateTime?)null), cancellationToken);

    public Task SentAsync(Guid copyId, Guid requestId, bool isWhole, DateTime at, CancellationToken cancellationToken = default) =>
        context.OfflineCopyRequests.Where(r => r.Id == requestId && r.OfflineCopyId == copyId && (isWhole || r.CollectedAt != null)).ExecuteUpdateAsync(set => set.SetProperty(r => r.CollectedAt, at), cancellationToken);

    public Task<List<OfflineCopy>> GetAllAsync(CancellationToken cancellationToken = default) =>
        context.OfflineCopies.AsNoTracking().Include(c => c.Requests).OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).ToListAsync(cancellationToken);

    public Task<MediaPart?> GetPartAsync(Guid partId, CancellationToken cancellationToken = default) =>
        context.MediaParts
            .AsNoTracking()
            .AsSplitQuery()
            .Include(p => p.VideoTracks)
            .Include(p => p.AudioTracks)
            .Include(p => p.SubtitleTracks)
            .OrderBy(p => p.Id)
            .FirstOrDefaultAsync(p => p.Id == partId, cancellationToken);

    public async Task<bool> FinishAsync(Guid copyId, long sizeBytes, DateTime at, CancellationToken cancellationToken = default) =>
        await context.OfflineCopies.Where(c => c.Id == copyId).ExecuteUpdateAsync(set => set
            .SetProperty(c => c.Status, OfflineCopyStatus.Ready)
            .SetProperty(c => c.SizeBytes, sizeBytes)
            .SetProperty(c => c.FinishedAt, at), cancellationToken) > 0;

    public Task FailAsync(Guid copyId, string problem, DateTime at, CancellationToken cancellationToken = default) =>
        context.OfflineCopies.Where(c => c.Id == copyId).ExecuteUpdateAsync(set => set
            .SetProperty(c => c.Status, OfflineCopyStatus.Failed)
            .SetProperty(c => c.Problem, problem)
            .SetProperty(c => c.FinishedAt, at), cancellationToken);

    public Task RemoveAsync(Guid copyId, CancellationToken cancellationToken = default) =>
        context.OfflineCopies.Where(c => c.Id == copyId).ExecuteDeleteAsync(cancellationToken);

    private async Task<Guid?> AskAgainAsync(Guid copyId, Guid profileId, Guid? clientDeviceId, CancellationToken cancellationToken)
    {
        var known = await context.OfflineCopyRequests
            .AsNoTracking()
            .Where(r => r.OfflineCopyId == copyId && r.ProfileId == profileId && r.ClientDeviceId == clientDeviceId)
            .OrderBy(r => r.Id)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (known is not { } id) return null;

        var now = DateTime.UtcNow;
        await context.OfflineCopyRequests.Where(r => r.Id == id).ExecuteUpdateAsync(set => set
            .SetProperty(r => r.RequestedAt, now)
            .SetProperty(r => r.CollectedAt, (DateTime?)null), cancellationToken);
        return id;
    }
}
