using Microsoft.EntityFrameworkCore;
using Vora.Application.Media;
using Vora.Application.Requests;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Discovery;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class ReadingWatchlistRepository(VoraDbContext context) : IReadingWatchlistRepository
{
    public Task<List<UserWatchlistItem>> GetEntriesAsync(Guid profileId, CancellationToken cancellationToken = default) =>
        context.UserWatchlistItems
            .AsNoTracking()
            .Where(w => w.ProfileId == profileId && (w.Type == RequestTypes.EBook || w.Type == RequestTypes.Audiobook || w.Type == RequestTypes.Comic))
            .ToListAsync(cancellationToken);

    public Task<BookOnWatchlist?> GetBookAsync(Guid bookId, CancellationToken cancellationToken = default) =>
        context.Books
            .AsNoTracking()
            .Where(b => b.Id == bookId)
            .Select(b => new BookOnWatchlist(b.Id, b.Format, b.Title, b.Authors, b.PosterUrl, b.Isbn, b.WorkId))
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<BookOnWatchlist>> GetEditionsAsync(Guid bookId, CancellationToken cancellationToken = default) =>
        context.Books
            .AsNoTracking()
            .Where(b => b.Id == bookId || b.WorkId != null && context.Books.Any(known => known.Id == bookId && known.WorkId == b.WorkId))
            .Select(b => new BookOnWatchlist(b.Id, b.Format, b.Title, b.Authors, b.PosterUrl, b.Isbn, b.WorkId))
            .ToListAsync(cancellationToken);

    public async Task<ComicOnWatchlist?> GetComicAsync(Guid seriesOrIssueId, CancellationToken cancellationToken = default)
    {
        var seriesId = await context.ComicIssues.AsNoTracking()
            .Where(issue => issue.Id == seriesOrIssueId)
            .Select(issue => (Guid?)issue.ComicSeriesId)
            .FirstOrDefaultAsync(cancellationToken) ?? seriesOrIssueId;
        return (await ReadAsync(context.ComicSeries.AsNoTracking().Where(series => series.Id == seriesId), cancellationToken)).FirstOrDefault();
    }

    public Task<List<ComicOnWatchlist>> FindComicsAsync(IReadOnlyCollection<string> seriesKeys, IReadOnlyCollection<string> comicVineIds, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        ReadAsync(context.MediaItems.AsNoTracking()
            .Where(MediaAccessRules.Openable(access))
            .OfType<ComicSeries>()
            .Where(series => seriesKeys.Contains(series.SeriesKey) || series.OtherNames.Any(name => seriesKeys.Contains(name.SeriesKey)) || series.Runs.Any(run => run.ComicVineId != null && comicVineIds.Contains(run.ComicVineId))), cancellationToken);

    private async Task<List<ComicOnWatchlist>> ReadAsync(IQueryable<ComicSeries> wanted, CancellationToken cancellationToken)
    {
        var found = await wanted
            .OrderBy(series => series.Id)
            .Select(series => new { series.Id, series.Title, series.SeriesKey, series.PosterUrl, OtherKeys = series.OtherNames.Select(name => name.SeriesKey).ToList() })
            .ToListAsync(cancellationToken);
        if (found.Count == 0) return [];

        var ids = found.Select(series => series.Id).ToList();
        var runs = (await context.ComicRuns.AsNoTracking()
            .Where(run => ids.Contains(run.ComicSeriesId) && run.Issues.Any(issue => issue.MissingSince == null))
            .OrderBy(run => run.Id)
            .Select(run => new
            {
                run.ComicSeriesId,
                run.ComicVineId,
                StartYear = run.StartYear ?? (run.VolumeNumber == null || run.VolumeNumber == 1 ? run.ComicSeries.StartYear : null)
            })
            .ToListAsync(cancellationToken)).ToLookup(run => run.ComicSeriesId, run => new ComicRunOnShelf(run.ComicVineId, run.StartYear));
        return found.Select(series => new ComicOnWatchlist(series.Id, series.Title, series.SeriesKey, series.PosterUrl, runs[series.Id].ToList()) { OtherKeys = series.OtherKeys }).ToList();
    }

    public async Task AddAsync(UserWatchlistItem entry, CancellationToken cancellationToken = default)
    {
        context.UserWatchlistItems.Add(entry);
        await context.SaveChangesAsync(cancellationToken);
    }

    public Task RemoveAsync(IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken = default) =>
        context.UserWatchlistItems.Where(w => entryIds.Contains(w.Id)).ExecuteDeleteAsync(cancellationToken);
}
