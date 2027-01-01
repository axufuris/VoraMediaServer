using Microsoft.EntityFrameworkCore;
using Vora.Application.Books.Import;
using Vora.Application.Media;
using Vora.Application.Requests;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Discovery;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class ReadingImportRepository(VoraDbContext context) : IReadingImportRepository
{
    public Task<List<ShelfBook>> GetShelfAsync(MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        context.MediaItems
            .AsNoTracking()
            .Where(MediaAccessRules.Openable(access))
            .OfType<Book>()
            .OrderBy(b => b.Id)
            .Select(b => new ShelfBook(b.Id, b.Format, b.Title, b.Authors, b.Isbn, b.WorkId, b.Asin, b.LengthSeconds))
            .ToListAsync(cancellationToken);

    public Task<List<ShelfComic>> GetComicShelfAsync(MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        context.MediaItems
            .AsNoTracking()
            .Where(MediaAccessRules.Openable(access))
            .OfType<ComicIssue>()
            .OrderBy(i => i.Id)
            .Select(i => new ShelfComic(i.Id, i.ComicSeriesId, i.ComicSeries.SeriesKey, i.ComicSeries.StartYear, i.ComicRun.StartYear, i.IssueKey, i.Number, i.VolumeNumber, i.ComicVineId, i.PageCount) { OtherSeriesKeys = i.ComicSeries.OtherNames.Select(name => name.SeriesKey).ToList() })
            .ToListAsync(cancellationToken);

    public Task<List<ShelfFile>> GetFilesAsync(CancellationToken cancellationToken = default) =>
        context.Set<MediaPart>()
            .AsNoTracking()
            .Where(p => p.FileSizeBytes != null && (p.MediaItem is Book || p.MediaItem is ComicIssue))
            .Select(p => new ShelfFile(p.MediaItemId ?? Guid.Empty, p.FilePath, p.FileSizeBytes ?? 0))
            .ToListAsync(cancellationToken);

    public Task<List<UserReadingState>> GetStatesAsync(Guid profileId, IReadOnlyCollection<Guid> bookIds, CancellationToken cancellationToken = default) =>
        context.UserReadingStates.Where(s => s.ProfileId == profileId && bookIds.Contains(s.MediaItemId)).ToListAsync(cancellationToken);

    public Task<List<ReadingHistoryEntry>> GetFinishedReadsAsync(Guid profileId, IReadOnlyCollection<Guid> bookIds, CancellationToken cancellationToken = default) =>
        context.ReadingHistory
            .AsNoTracking()
            .Where(h => h.ProfileId == profileId && h.FinishedAt != null && bookIds.Contains(h.MediaItemId))
            .ToListAsync(cancellationToken);

    public Task<List<UserMediaRating>> GetRatingsAsync(Guid profileId, IReadOnlyCollection<Guid> bookIds, CancellationToken cancellationToken = default) =>
        context.UserMediaRatings.Where(r => r.ProfileId == profileId && bookIds.Contains(r.MediaItemId)).ToListAsync(cancellationToken);

    public Task<List<UserWatchlistItem>> GetWantedAsync(Guid profileId, CancellationToken cancellationToken = default) =>
        context.UserWatchlistItems.Where(w => w.ProfileId == profileId && (w.Type == RequestTypes.EBook || w.Type == RequestTypes.Audiobook)).ToListAsync(cancellationToken);

    public void Add(UserReadingState state) => context.UserReadingStates.Add(state);

    public void Add(ReadingHistoryEntry entry) => context.ReadingHistory.Add(entry);

    public void Add(UserMediaRating rating) => context.UserMediaRatings.Add(rating);

    public void Add(UserWatchlistItem entry) => context.UserWatchlistItems.Add(entry);

    public void Remove(UserWatchlistItem entry) => context.UserWatchlistItems.Remove(entry);

    public void Discard() => context.ChangeTracker.Clear();

    public async Task<bool> TrySaveAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            return false;
        }
    }
}
