using Microsoft.EntityFrameworkCore;
using Vora.Application.Books.Activity;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class ReadingActivityRepository(VoraDbContext context) : IReadingActivityRepository
{
    public Task<Dictionary<Guid, string>> GetProfileNamesAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken cancellationToken = default) =>
        context.UserProfiles.AsNoTracking().Where(p => profileIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

    public async Task<Dictionary<Guid, Guid>> GetWorksAsync(IReadOnlyCollection<Guid> bookIds, CancellationToken cancellationToken = default)
    {
        var works = await context.Books.AsNoTracking().Where(b => bookIds.Contains(b.Id) && b.WorkId != null).Select(b => new { b.Id, b.WorkId }).ToListAsync(cancellationToken);
        return works.Where(b => b.WorkId != null).ToDictionary(b => b.Id, b => b.WorkId.GetValueOrDefault());
    }

    public Task<string?> GetChapterTitleAsync(Guid audiobookId, double seconds, CancellationToken cancellationToken = default) =>
        context.MediaChapters
            .AsNoTracking()
            .Where(c => c.MediaItemId == audiobookId && c.StartSeconds <= seconds)
            .OrderByDescending(c => c.StartSeconds)
            .Select(c => c.Title)
            .FirstOrDefaultAsync(cancellationToken);
}
