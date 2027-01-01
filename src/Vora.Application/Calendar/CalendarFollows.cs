using Vora.Application.Books;
using Vora.Application.Books.Import;
using Vora.Application.Media;
using Vora.Application.Requests;
using Vora.Application.Requests.Approval;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Discovery;
using Vora.Plugins.Dtos;
using BookFormat = Vora.Domain.Enums.BookFormat;

namespace Vora.Application.Calendar;

public sealed record ComicSeriesOnShelf(Guid Id, string ComicVineId, bool IsBeingRead, bool IsFavorite);

public sealed record BookSeriesOnShelf(Guid Id, string Name, string? Authors, bool IsFavorite);

public interface ICalendarFollowsRepository
{
    Task<List<UserWatchlistItem>> GetWatchlistAsync(Guid profileId, CancellationToken cancellationToken = default);
    Task<HashSet<Guid>> GetShowsBeingWatchedAsync(Guid profileId, IReadOnlyCollection<Guid> showIds, CancellationToken cancellationToken = default);
    Task<List<ComicSeriesOnShelf>> GetComicSeriesAsync(Guid profileId, IReadOnlyCollection<string> comicVineIds, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<BookSeriesOnShelf>> GetBookSeriesAsync(Guid profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<string>> GetFavoritePeopleAsync(Guid profileId, CancellationToken cancellationToken = default);
}

public interface ICalendarFollows
{
    Task<List<CalendarEventDto>> MarkAsync(Guid profileId, List<CalendarEventDto> events, MediaAccessFilter access, CancellationToken cancellationToken = default);
}

public sealed class CalendarFollows(
    ICalendarFollowsRepository follows,
    IReadingImportRepository library,
    IReadingApprovalRepository reading) : ICalendarFollows
{
    public async Task<List<CalendarEventDto>> MarkAsync(Guid profileId, List<CalendarEventDto> events, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (events.Count == 0) return events;

        var wanted = await follows.GetWatchlistAsync(profileId, cancellationToken);
        await MarkTitlesAsync(profileId, events.Where(entry => !RequestTypes.IsReading(entry.MediaType)).ToList(), wanted, cancellationToken);
        await MarkBooksAsync(profileId, events.Where(entry => RequestTypes.IsBook(entry.MediaType)).ToList(), wanted, access, cancellationToken);
        await MarkComicsAsync(profileId, events.Where(entry => RequestTypes.Canonical(entry.MediaType) == RequestTypes.Comic).ToList(), wanted, access, cancellationToken);
        return events;
    }

    private async Task MarkTitlesAsync(Guid profileId, List<CalendarEventDto> titles, List<UserWatchlistItem> wanted, CancellationToken cancellationToken)
    {
        var shows = titles.Where(title => !IsMovie(title.MediaType)).Select(title => title.LibraryItemId).OfType<Guid>().ToHashSet();
        var watching = shows.Count == 0 ? [] : await follows.GetShowsBeingWatchedAsync(profileId, shows, cancellationToken);
        var items = wanted.Select(entry => entry.MediaItemId).OfType<Guid>().ToHashSet();
        var ids = wanted.Where(entry => entry.ExternalId.Length > 0 && !RequestTypes.IsReading(entry.Type)).Select(entry => (IsMovie(entry.Type), entry.ProviderId, entry.ExternalId)).ToHashSet();

        foreach (var title in titles)
        {
            title.IsFollowed = title.LibraryItemId is { } id && (watching.Contains(id) || items.Contains(id))
                || title.ExternalId is { } externalId && ids.Contains((IsMovie(title.MediaType), title.ExternalProviderId ?? string.Empty, externalId));
        }
    }

    private async Task MarkBooksAsync(Guid profileId, List<CalendarEventDto> books, List<UserWatchlistItem> wanted, MediaAccessFilter access, CancellationToken cancellationToken)
    {
        if (books.Count == 0) return;

        var shelf = new ShelfMatcher(await library.GetShelfAsync(access, cancellationToken));
        var series = (await reading.GetSeriesBeingReadAsync(profileId, cancellationToken)).ToLookup(known => BookNames.TitleKey(known.Name), known => People(known.Authors));
        var shelved = (await follows.GetBookSeriesAsync(profileId, access, cancellationToken)).ToLookup(known => BookNames.TitleKey(known.Name));
        var favoritePeople = (await follows.GetFavoritePeopleAsync(profileId, cancellationToken)).Select(BookNames.Key).Where(key => key.Length > 0).ToHashSet(StringComparer.Ordinal);
        var entries = wanted.Where(entry => RequestTypes.IsBook(entry.Type)).ToList();
        var items = entries.Select(entry => entry.MediaItemId).OfType<Guid>().ToHashSet();

        foreach (var book in books)
        {
            var type = RequestTypes.Canonical(book.MediaType);
            var format = type == RequestTypes.EBook ? BookFormat.EBook : BookFormat.Audiobook;
            var authors = BookNames.SplitPeople(book.SubTitle);
            if (shelf.Find(new ExportedBook { Title = book.Title, Authors = authors, Format = format }).FirstOrDefault(edition => edition.Format == format) is { } edition)
            {
                book.LibraryItemId = edition.Id;
                book.IsInLibrary = true;
            }

            var names = WantedBook.WorkKeys(book.Title, authors).ToHashSet(StringComparer.Ordinal);
            book.IsWatchlisted = book.LibraryItemId is { } id && items.Contains(id)
                || entries.Exists(entry => RequestTypes.Canonical(entry.Type) == type
                    && (entry.ExternalId.Length > 0 && entry.ProviderId == book.ExternalProviderId && entry.ExternalId == book.ExternalId || WantedBook.WorkKeys(entry).Any(names.Contains)));

            var people = People(book.SubTitle);
            var seriesKeys = book.SeriesNames.Select(BookNames.TitleKey).Where(key => key.Length > 0).ToList();
            var ofBook = seriesKeys.SelectMany(key => shelved[key]).Where(known => People(known.Authors).Overlaps(people)).OrderByDescending(known => known.IsFavorite).FirstOrDefault();
            book.BookSeriesId = ofBook?.Id;
            book.IsFollowed = book.IsWatchlisted
                || ofBook?.IsFavorite == true
                || favoritePeople.Overlaps(people)
                || seriesKeys.Exists(key => series[key].Any(known => known.Overlaps(people)));
        }
    }

    private async Task MarkComicsAsync(Guid profileId, List<CalendarEventDto> issues, List<UserWatchlistItem> wanted, MediaAccessFilter access, CancellationToken cancellationToken)
    {
        var ids = issues.Select(issue => issue.ExternalId).OfType<string>().Distinct().ToList();
        if (ids.Count == 0) return;

        var series = (await follows.GetComicSeriesAsync(profileId, ids, access, cancellationToken)).ToLookup(known => known.ComicVineId);
        var entries = wanted.Where(WantedComic.IsComic).ToList();
        foreach (var issue in issues)
        {
            var known = series[issue.ExternalId ?? string.Empty].OrderByDescending(copy => copy.IsFavorite).ThenByDescending(copy => copy.IsBeingRead).FirstOrDefault();
            issue.LibraryItemId = known?.Id;
            issue.IsWatchlisted = entries.Exists(entry => entry.MediaItemId is { } wantedId && wantedId == known?.Id || WantedComic.ComicVineId(entry) is { } id && id == issue.ExternalId);
            issue.IsFollowed = issue.IsWatchlisted || known is { IsBeingRead: true } or { IsFavorite: true };
        }
    }

    private static bool IsMovie(string type) => type.Equals("Movie", StringComparison.OrdinalIgnoreCase);

    private static HashSet<string> People(string? people) =>
        BookNames.SplitPeople(people).Select(BookNames.Key).Where(key => key.Length > 0).ToHashSet(StringComparer.Ordinal);
}
