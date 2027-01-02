using Microsoft.EntityFrameworkCore;
using Npgsql;
using Vora.Application.Libraries.ViewModels;
using Vora.Application.Media;
using Vora.Application.VideoPeople;
using Vora.Application.VideoPeople.ViewModels;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class VideoPeopleRepository(VoraDbContext context) : IVideoPeopleRepository
{
    public async Task<List<VideoPersonVM>> ListAsync(MediaAccessFilter access, Guid? libraryId, bool includeWithoutVideos, CancellationToken cancellationToken = default)
    {
        var videos = OpenableVideos(access);
        if (libraryId is { } id) videos = videos.Where(m => m.LibraryId == id);

        var counts = await context.VideoPersonTags
            .AsNoTracking()
            .Join(videos, t => t.MediaItemId, m => m.Id, (t, _) => t.PersonId)
            .GroupBy(personId => personId)
            .Select(g => new { PersonId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.PersonId, g => g.Count, cancellationToken);

        var people = context.VideoPeople.AsNoTracking();
        if (!includeWithoutVideos)
        {
            var shown = counts.Keys.ToList();
            people = people.Where(p => shown.Contains(p.Id));
        }

        var rows = await people.Select(p => new VideoPersonVM { Id = p.Id, Name = p.Name, PhotoUrl = p.PhotoUrl }).ToListAsync(cancellationToken);
        foreach (var row in rows) row.VideoCount = counts.GetValueOrDefault(row.Id);
        return rows.OrderByDescending(p => p.VideoCount).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public Task<List<LibraryItemVM>> GetVideosAsync(Guid personId, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        OpenableVideos(access)
            .AsSplitQuery()
            .Where(m => context.VideoPersonTags.Any(t => t.PersonId == personId && t.MediaItemId == m.Id))
            .OrderBy(m => m.ReleaseDate == null)
            .ThenByDescending(m => m.ReleaseDate)
            .ThenByDescending(m => m.AddedAt)
            .ThenBy(m => m.Id)
            .Select(LibraryItemVM.ProjectionFor(profileId, context.UserMediaStates, context.UserMediaRatings).Assign(vm => vm.Overview, _ => null))
            .ToListAsync(cancellationToken);

    public Task<VideoPerson?> FindAsync(Guid id, CancellationToken cancellationToken = default) =>
        context.VideoPeople.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public Task<Guid?> FindIdByNameAsync(string name, CancellationToken cancellationToken = default)
    {
        var key = VideoPersonName.KeyOf(name);
        return context.VideoPeople.AsNoTracking().Where(p => p.NameKey == key).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(cancellationToken);
    }

    public Task<bool> AddAsync(VideoPerson person, CancellationToken cancellationToken = default)
    {
        context.VideoPeople.Add(person);
        return SaveAsync(cancellationToken);
    }

    public async Task<bool> SaveAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            context.ChangeTracker.Clear();
            return false;
        }
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await context.VideoPeople.Where(p => p.Id == id).ExecuteDeleteAsync(cancellationToken);
        context.ChangeTracker.Clear();
    }

    public async Task MergeAsync(Guid keptId, Guid duplicateId, CancellationToken cancellationToken = default)
    {
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var kept = await context.VideoPeople.FirstAsync(p => p.Id == keptId, cancellationToken);
        var duplicate = await context.VideoPeople.AsNoTracking().FirstAsync(p => p.Id == duplicateId, cancellationToken);
        kept.PhotoUrl ??= duplicate.PhotoUrl;
        kept.Birthday ??= duplicate.Birthday;
        kept.Note ??= duplicate.Note;
        await context.SaveChangesAsync(cancellationToken);

        var already = context.VideoPersonTags.Where(t => t.PersonId == keptId);
        await context.VideoPersonTags
            .Where(t => t.PersonId == duplicateId && !already.Any(k => k.MediaItemId == t.MediaItemId))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.PersonId, keptId), cancellationToken);
        await context.VideoPeople.Where(p => p.Id == duplicateId).ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        context.ChangeTracker.Clear();
    }

    public async Task<bool> ChangeTagsAsync(IReadOnlyCollection<Guid> mediaItemIds, IReadOnlyCollection<Guid> addPersonIds, IReadOnlyCollection<Guid> removePersonIds, CancellationToken cancellationToken = default)
    {
        var known = await Videos().CountAsync(m => mediaItemIds.Contains(m.Id), cancellationToken);
        if (known != mediaItemIds.Count) return false;
        if (await context.VideoPeople.CountAsync(p => addPersonIds.Contains(p.Id), cancellationToken) != addPersonIds.Count) return false;

        var present = await context.VideoPersonTags
            .Where(t => mediaItemIds.Contains(t.MediaItemId) && (addPersonIds.Contains(t.PersonId) || removePersonIds.Contains(t.PersonId)))
            .ToListAsync(cancellationToken);
        context.VideoPersonTags.RemoveRange(present.Where(t => removePersonIds.Contains(t.PersonId)));

        var tagged = present.Select(t => (t.PersonId, t.MediaItemId)).ToHashSet();
        context.VideoPersonTags.AddRange(
            from personId in addPersonIds
            from mediaItemId in mediaItemIds
            where !tagged.Contains((personId, mediaItemId))
            select new VideoPersonTag { PersonId = personId, MediaItemId = mediaItemId });
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<VideoFrameSource?> GetFrameSourceAsync(Guid mediaItemId, CancellationToken cancellationToken = default)
    {
        var part = await context.MediaParts
            .AsNoTracking()
            .Where(p => p.MediaItemId == mediaItemId && Videos().Any(m => m.Id == p.MediaItemId))
            .OrderBy(p => p.Id)
            .Select(p => new { p.FilePath, p.Duration })
            .FirstOrDefaultAsync(cancellationToken);
        return part == null ? null : new VideoFrameSource(part.FilePath, part.Duration);
    }

    private IQueryable<MediaItem> Videos() =>
        context.MediaItems.AsNoTracking().Where(m => m is Movie && m.Library.Type == LibraryType.HomeVideo);

    private IQueryable<MediaItem> OpenableVideos(MediaAccessFilter access) => Videos().Where(MediaAccessRules.Openable(access));
}
