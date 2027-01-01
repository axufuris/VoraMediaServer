using Microsoft.EntityFrameworkCore;
using Vora.Application.Books.UpNext;
using Vora.Application.Media;
using Vora.Domain.Entities.Books;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class BookUpNextRepository(VoraDbContext context) : IBookUpNextRepository
{
    public Task<BookPlace?> GetPlaceAsync(Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        Openable(access)
            .Where(b => b.Id == bookId)
            .Select(b => new BookPlace(b.Format, b.Authors, b.SeriesId, b.Series == null ? null : b.Series.Name, b.SeriesPosition))
            .FirstOrDefaultAsync(cancellationToken);

    public Task<Guid?> FindNextInSeriesAsync(BookPlace place, Guid profileId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        FirstAsync(Unread(Openable(access), profileId).Where(b => b.SeriesId == place.SeriesId && b.SeriesPosition > place.Position), place.Format, cancellationToken);

    public async Task<SeriesOnShelf?> FindSeriesAsync(IReadOnlyCollection<string> matchKeys, BookFormat format, Guid profileId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var openable = Openable(access);
        var series = await context.BookSeries
            .AsNoTracking()
            .Where(s => matchKeys.Contains(s.MatchKey) && openable.Any(b => b.SeriesId == s.Id))
            .OrderByDescending(s => openable.Count(b => b.SeriesId == s.Id))
            .ThenBy(s => s.Id)
            .Select(s => new { s.Id, s.Name })
            .FirstOrDefaultAsync(cancellationToken);
        return series == null
            ? null
            : new SeriesOnShelf(series.Id, series.Name, await FirstAsync(Unread(openable, profileId).Where(b => b.SeriesId == series.Id), format, cancellationToken));
    }

    private static Task<Guid?> FirstAsync(IQueryable<Book> books, BookFormat format, CancellationToken cancellationToken) =>
        books
            .OrderBy(b => b.SeriesPosition == null)
            .ThenBy(b => b.SeriesPosition)
            .ThenBy(b => b.Format == format ? 0 : 1)
            .ThenBy(b => b.AddedAt)
            .ThenBy(b => b.Id)
            .Select(b => (Guid?)b.Id)
            .FirstOrDefaultAsync(cancellationToken);

    private IQueryable<Book> Unread(IQueryable<Book> books, Guid profileId)
    {
        var finished = context.UserReadingStates.Where(s => s.ProfileId == profileId && s.IsFinished);
        return books.Where(b => !finished.Any(s => s.MediaItemId == b.Id)
            && (b.WorkId == null || !context.Books.Any(o => o.WorkId == b.WorkId && finished.Any(s => s.MediaItemId == o.Id))));
    }

    private IQueryable<Book> Openable(MediaAccessFilter access) =>
        context.MediaItems.AsNoTracking().Where(MediaAccessRules.Openable(access)).OfType<Book>();
}
