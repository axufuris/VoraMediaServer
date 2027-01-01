using Microsoft.Extensions.Logging;
using Vora.Application.Books.Reading;
using Vora.Application.Books.Files;
using Vora.Application.Books.ReadAlong;
using Vora.Application.Books.ViewModels;
using Vora.Application.Logging;
using Vora.Application.Media;
using Vora.Application.Tasks;
using Vora.Domain.Enums;

namespace Vora.Application.Books;

public interface IEditionRepository
{
    Task<bool> LinkAsync(Guid bookId, Guid otherId, CancellationToken cancellationToken = default);
    Task<bool> UnlinkAsync(Guid bookId, CancellationToken cancellationToken = default);
}

public interface IEditionManager
{
    Task<bool> LinkAsync(Guid bookId, Guid otherId, CancellationToken cancellationToken = default);
    Task<bool> UnlinkAsync(Guid bookId, CancellationToken cancellationToken = default);
    Task<BookPlaceVM?> FindPlaceAsync(Guid profileId, Guid bookId, Guid fromId, MediaAccessFilter access, CancellationToken cancellationToken = default);
}

public sealed class EditionManager(
    IEditionRepository editions,
    IBookRepository books,
    IReadingStateRepository reading,
    IReadAlongManager readAlong,
    IEbookOpener opener,
    ITaskQueueManager tasks,
    ILogger<EditionManager> logger) : IEditionManager
{
    public async Task<bool> LinkAsync(Guid bookId, Guid otherId, CancellationToken cancellationToken = default)
    {
        if (bookId == otherId || !await editions.LinkAsync(bookId, otherId, cancellationToken)) return false;
        tasks.QueueFindReadAlong();
        return true;
    }

    public Task<bool> UnlinkAsync(Guid bookId, CancellationToken cancellationToken = default) => editions.UnlinkAsync(bookId, cancellationToken);

    public async Task<BookPlaceVM?> FindPlaceAsync(Guid profileId, Guid bookId, Guid fromId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (bookId == fromId
            || await books.GetFactsAsync(bookId, access, cancellationToken) is not { WorkId: { } work } book
            || await books.GetFactsAsync(fromId, access, cancellationToken) is not { } from || from.WorkId != work
            || await reading.GetStateAsync(profileId, fromId, cancellationToken) is not { } state) return null;

        var place = new BookPlaceVM { Progress = state.Progress, PositionSeconds = book.LengthSeconds * state.Progress, ReadAt = state.LastReadAt };
        if (book.Format == from.Format) return place;

        var (ebookId, audiobookId) = book.Format == BookFormat.EBook ? (bookId, fromId) : (fromId, bookId);
        if ((await opener.FindReadableFileAsync(ebookId, cancellationToken)).FileId is not { } fileId
            || await readAlong.FindMapAsync(ebookId, fileId, audiobookId, cancellationToken) is not { } map
            || await opener.OpenAsync(ebookId, fileId, cancellationToken) is not { } ebook) return place;

        using var inBook = logger.BeginScope(new LogSubject { Item = Path.GetFileName(ebook.FilePath), ItemId = ebookId, Job = ReadingJobs.ReadAlong });
        try
        {
            var pages = await Task.Run(() => ebook.Sentences(cancellationToken), cancellationToken);
            if (book.Format == BookFormat.EBook)
            {
                if (ReadAlongPlaces.PlaceAt(state.PositionSeconds ?? 0, pages, map, ebook.Positions) is not { } found) return place;
                place.Locator = found.Locator;
                place.Progress = found.Progress;
                place.IsExact = true;
            }
            else if (state.Locator is { } locator && ReadAlongPlaces.SecondOf(locator, pages, map) is { } second)
            {
                place.PositionSeconds = Math.Clamp(second.Seconds, 0, book.LengthSeconds);
                place.Progress = ListeningRules.ProgressAt(book, place.PositionSeconds);
                place.IsExact = second.IsExact;
            }
        }
        catch (Exception ex) when (ex is BookFileException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not find the place of a book in its other edition.");
        }
        return place;
    }
}
