using Vora.Application.Media;
using Vora.Domain.Enums;

namespace Vora.Application.Books.UpNext;

public sealed record BookPlace(BookFormat Format, string? Authors, Guid? SeriesId, string? SeriesName, decimal? Position);

public sealed record SeriesOnShelf(Guid Id, string Name, Guid? FirstUnreadBookId);

public interface IBookUpNextRepository
{
    Task<BookPlace?> GetPlaceAsync(Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<Guid?> FindNextInSeriesAsync(BookPlace place, Guid profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<SeriesOnShelf?> FindSeriesAsync(IReadOnlyCollection<string> matchKeys, BookFormat format, Guid profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
}
