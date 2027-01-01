using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vora.Application.Artwork.Drawn;
using Vora.Application.Discovery;
using Vora.Application.Media;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class ReadingDiscoveryRepository(VoraDbContext context) : IReadingDiscoveryRepository
{
    private static readonly Expression<Func<Book, ServerTitle>> AsTitle = book => new ServerTitle(
        book.Id, book.Title, book.Authors, book.ReleaseDate == null ? null : book.ReleaseDate.Value.Year, book.PosterUrl ?? DrawnCoverAddress.For(book.Id, book.Title));

    public Task<List<SeriesTitle>> GetComicSeriesAsync(MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        context.MediaItems.AsNoTracking()
            .Where(MediaAccessRules.Openable(access))
            .OfType<ComicSeries>()
            .OrderBy(series => series.Id)
            .Select(series => new SeriesTitle(series.Id, series.Title))
            .ToListAsync(cancellationToken);

    public async Task<List<ServerTitle>> GetPopularBooksAsync(BookFormat format, MediaAccessFilter access, int count, CancellationToken cancellationToken = default)
    {
        var books = Openable(access).Where(book => book.Format == format);
        var ids = await context.UserReadingStates.AsNoTracking()
            .Where(state => state.Progress > 0 || state.TimesFinished > 0)
            .Join(books, state => state.MediaItemId, book => book.Id, (state, book) => new { book.Id, state.UpdatedAt })
            .GroupBy(read => read.Id)
            .OrderByDescending(reads => reads.Count())
            .ThenByDescending(reads => reads.Max(read => read.UpdatedAt))
            .Select(reads => reads.Key)
            .Take(count)
            .ToListAsync(cancellationToken);
        return InOrder(ids, await books.Where(book => ids.Contains(book.Id)).OrderBy(book => book.Id).Select(AsTitle).ToListAsync(cancellationToken));
    }

    public async Task<List<ServerTitle>> GetPopularComicsAsync(MediaAccessFilter access, int count, CancellationToken cancellationToken = default)
    {
        var series = context.MediaItems.AsNoTracking().Where(MediaAccessRules.Openable(access)).OfType<ComicSeries>();
        var ids = await context.UserReadingStates.AsNoTracking()
            .Where(state => state.Progress > 0 || state.TimesFinished > 0)
            .Join(context.MediaItems.OfType<ComicIssue>(), state => state.MediaItemId, issue => issue.Id, (state, issue) => new { issue.ComicSeriesId, state.ProfileId, state.UpdatedAt })
            .Where(read => series.Any(known => known.Id == read.ComicSeriesId))
            .GroupBy(read => read.ComicSeriesId)
            .OrderByDescending(reads => reads.Select(read => read.ProfileId).Distinct().Count())
            .ThenByDescending(reads => reads.Max(read => read.UpdatedAt))
            .Select(reads => reads.Key)
            .Take(count)
            .ToListAsync(cancellationToken);
        return InOrder(ids, await series
            .Where(known => ids.Contains(known.Id))
            .OrderBy(known => known.Id)
            .Select(known => new ServerTitle(known.Id, known.Title, null, known.StartYear, known.PosterUrl ?? DrawnCoverAddress.For(known.Id, known.Title)))
            .ToListAsync(cancellationToken));
    }

    public async Task<List<ServerTitle>> GetNextInSeriesAsync(Guid profileId, BookFormat format, MediaAccessFilter access, int count, CancellationToken cancellationToken = default)
    {
        var finished = await context.UserReadingStates.AsNoTracking()
            .Where(state => state.ProfileId == profileId && (state.IsFinished || state.TimesFinished > 0))
            .Join(context.Books, state => state.MediaItemId, book => book.Id, (state, book) => new { book.SeriesId, book.SeriesPosition, state.UpdatedAt })
            .Where(read => read.SeriesId != null && read.SeriesPosition != null)
            .GroupBy(read => read.SeriesId)
            .Select(reads => new { Series = reads.Key, Last = reads.Max(read => read.SeriesPosition), ReadAt = reads.Max(read => read.UpdatedAt) })
            .ToListAsync(cancellationToken);
        if (finished.Count == 0) return [];

        var seriesIds = finished.Select(series => series.Series).ToList();
        var candidates = await Openable(access)
            .Unfinished(context, profileId)
            .Where(book => book.Format == format && seriesIds.Contains(book.SeriesId) && book.SeriesPosition != null)
            .Where(book => !context.UserReadingStates.Any(state => state.ProfileId == profileId && state.MediaItemId == book.Id && (state.Progress > 0 || state.TimesFinished > 0)))
            .OrderBy(book => book.SeriesPosition).ThenBy(book => book.Id)
            .Select(book => new { book.Id, book.SeriesId, book.SeriesPosition })
            .ToListAsync(cancellationToken);

        var ids = finished
            .OrderByDescending(series => series.ReadAt)
            .Select(series => candidates.FirstOrDefault(book => book.SeriesId == series.Series && book.SeriesPosition > series.Last)?.Id)
            .OfType<Guid>()
            .Take(count)
            .ToList();
        return InOrder(ids, await context.Books.AsNoTracking().Where(book => ids.Contains(book.Id)).OrderBy(book => book.Id).Select(AsTitle).ToListAsync(cancellationToken));
    }

    public Task<List<string>> GetAuthorsReadAsync(Guid profileId, int books, CancellationToken cancellationToken = default) =>
        context.UserReadingStates.AsNoTracking()
            .Where(state => state.ProfileId == profileId && (state.Progress > 0 || state.TimesFinished > 0))
            .Join(context.Books, state => state.MediaItemId, book => book.Id, (state, book) => new { book.Authors, state.UpdatedAt })
            .Where(read => read.Authors != null)
            .OrderByDescending(read => read.UpdatedAt)
            .Take(books)
            .Select(read => read.Authors ?? string.Empty)
            .ToListAsync(cancellationToken);

    private IQueryable<Book> Openable(MediaAccessFilter access) =>
        context.MediaItems.AsNoTracking().Where(MediaAccessRules.Openable(access)).OfType<Book>();

    private static List<ServerTitle> InOrder(List<Guid> ids, List<ServerTitle> titles) =>
        ids.Select(id => titles.Find(title => title.Id == id)).OfType<ServerTitle>().ToList();
}
