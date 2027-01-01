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
        FirstAsync(Openable(access).Unfinished(context, profileId).After(place.SeriesId, place.Position), place.Format, cancellationToken);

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
            : new SeriesOnShelf(series.Id, series.Name, await FirstAsync(openable.Unfinished(context, profileId).Where(b => b.SeriesId == series.Id), format, cancellationToken));
    }

    private static Task<Guid?> FirstAsync(IQueryable<Book> books, BookFormat format, CancellationToken cancellationToken) =>
        books.InSeriesOrder(format).Select(b => (Guid?)b.Id).FirstOrDefaultAsync(cancellationToken);

    private IQueryable<Book> Openable(MediaAccessFilter access) =>
        context.MediaItems.AsNoTracking().Where(MediaAccessRules.Openable(access)).OfType<Book>();
}
