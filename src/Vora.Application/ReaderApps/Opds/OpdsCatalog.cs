using System.Globalization;
using Vora.Application.Books;
using Vora.Application.Books.ViewModels;
using Vora.Application.Comics;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Media;
using Vora.Domain.Enums;

namespace Vora.Application.ReaderApps.Opds;

public sealed record OpdsReader(Guid ProfileId, MediaAccessFilter Access, bool CanDownload);

public interface IOpdsCatalog
{
    Task<OpdsFeed> HomeAsync(OpdsReader reader, CancellationToken cancellationToken = default);
    Task<OpdsFeed> ContinueAsync(OpdsReader reader, CancellationToken cancellationToken = default);
    Task<OpdsFeed> BooksAsync(OpdsReader reader, bool newestFirst, int page, CancellationToken cancellationToken = default);
    Task<OpdsFeed> AuthorsAsync(OpdsReader reader, int page, CancellationToken cancellationToken = default);
    Task<OpdsFeed?> AuthorAsync(OpdsReader reader, Guid authorId, int page, CancellationToken cancellationToken = default);
    Task<OpdsFeed> SeriesAsync(OpdsReader reader, int page, CancellationToken cancellationToken = default);
    Task<OpdsFeed?> OneSeriesAsync(OpdsReader reader, Guid seriesId, int page, CancellationToken cancellationToken = default);
    Task<OpdsFeed> ComicsAsync(OpdsReader reader, bool newestFirst, int page, CancellationToken cancellationToken = default);
    Task<OpdsFeed?> ComicSeriesAsync(OpdsReader reader, Guid seriesId, int page, CancellationToken cancellationToken = default);
    Task<OpdsFeed> SearchAsync(OpdsReader reader, string words, int page, CancellationToken cancellationToken = default);
}

public sealed class OpdsCatalog(IBookRepository books, IComicRepository comics, IReaderAppRepository repository, TimeProvider clock) : IOpdsCatalog
{
    public const int PageSize = 50;

    private const int ContinueSize = 20;

    public async Task<OpdsFeed> HomeAsync(OpdsReader reader, CancellationToken cancellationToken = default)
    {
        var doors = new List<OpdsDoor> { new("Continue reading", "continue", "What you have started") };
        var shelf = reader.CanDownload ? await books.ListAsync(Ebooks(1) with { Take = 1 }, reader.ProfileId, reader.Access, cancellationToken) : new BookPageVM();
        if (shelf.Total > 0)
        {
            doors.Add(new OpdsDoor("New e-books", "books/new", "The latest additions first"));
            doors.Add(new OpdsDoor("All e-books", "books", "By title", shelf.Total));
            doors.Add(new OpdsDoor("E-books by author", "authors", "Every author", LeadsToBooks: false));
            doors.Add(new OpdsDoor("E-books by series", "series", "Every series", LeadsToBooks: false));
        }

        var boxes = await comics.ListSeriesAsync(new ComicSeriesQuery { Take = 1 }, reader.ProfileId, reader.Access, cancellationToken);
        if (boxes.Total > 0)
        {
            doors.Add(new OpdsDoor("New comics", "comics/new", "The latest additions first", LeadsToBooks: false));
            doors.Add(new OpdsDoor("All comics", "comics", "By series", boxes.Total, LeadsToBooks: false));
        }
        return Doors("home", "Vora", string.Empty, doors);
    }

    public async Task<OpdsFeed> ContinueAsync(OpdsReader reader, CancellationToken cancellationToken = default)
    {
        var ebooks = reader.CanDownload ? await books.GetUnreadAsync(reader.ProfileId, reader.Access, ContinueSize, cancellationToken) : [];
        var issues = await comics.GetContinueReadingAsync(reader.ProfileId, reader.Access, ContinueSize, cancellationToken);
        var items = await repository.GetItemsAsync([.. ebooks.Select(book => book.Id), .. issues.Select(comic => comic.Issue.Id)], cancellationToken);

        var publications = ebooks.Select(book => (At: book.LastReadAt, Publication: new OpdsPublication
            {
                Id = book.Id,
                Title = book.Title,
                Authors = Names(book.Authors),
                Summary = items.GetValueOrDefault(book.Id)?.Overview,
                Language = items.GetValueOrDefault(book.Id)?.Language,
                Publisher = items.GetValueOrDefault(book.Id)?.Publisher,
                SeriesName = book.SeriesName,
                SeriesPosition = book.SeriesPosition,
                CoverUrl = book.CoverUrl,
                Updated = book.LastReadAt,
                Files = FilesOf(items.GetValueOrDefault(book.Id), reader)
            }))
            .Concat(issues.Select(comic => (At: comic.LastReadAt, Publication: Describe(comic.Issue, items.GetValueOrDefault(comic.Issue.Id), reader, comic.LastReadAt))))
            .OrderByDescending(entry => entry.At)
            .Select(entry => entry.Publication)
            .ToList();
        return Shelf("continue", "Continue reading", "continue", 1, null, publications);
    }

    public async Task<OpdsFeed> BooksAsync(OpdsReader reader, bool newestFirst, int page, CancellationToken cancellationToken = default)
    {
        var path = newestFirst ? "books/new" : "books";
        return await BookShelfAsync(reader, path, newestFirst ? "New e-books" : "All e-books", Ebooks(page) with { Sort = newestFirst ? BookSort.RecentlyAdded : BookSort.Title }, page, cancellationToken);
    }

    public async Task<OpdsFeed> AuthorsAsync(OpdsReader reader, int page, CancellationToken cancellationToken = default)
    {
        var people = reader.CanDownload ? await books.ListPeopleAsync(null, BookPersonRole.Author, BookFormat.EBook, reader.Access, cancellationToken: cancellationToken) : [];
        return DoorPage("authors", "E-books by author", "authors", page, people, person => new OpdsDoor(person.Name, $"authors/{person.Id}", Count: person.Books));
    }

    public async Task<OpdsFeed?> AuthorAsync(OpdsReader reader, Guid authorId, int page, CancellationToken cancellationToken = default) =>
        await books.GetPersonAsync(authorId, reader.Access, cancellationToken) is { } person
            ? await BookShelfAsync(reader, $"authors/{authorId}", person.Name, Ebooks(page) with { PersonId = authorId }, page, cancellationToken)
            : null;

    public async Task<OpdsFeed> SeriesAsync(OpdsReader reader, int page, CancellationToken cancellationToken = default)
    {
        var series = reader.CanDownload ? await books.ListSeriesAsync(null, BookFormat.EBook, reader.ProfileId, reader.Access, cancellationToken: cancellationToken) : [];
        return DoorPage("series", "E-books by series", "series", page, series, one => new OpdsDoor(one.Name, $"series/{one.Id}", one.Authors, one.Books, one.CoverUrl));
    }

    public async Task<OpdsFeed?> OneSeriesAsync(OpdsReader reader, Guid seriesId, int page, CancellationToken cancellationToken = default)
    {
        var feed = await BookShelfAsync(reader, $"series/{seriesId}", string.Empty, Ebooks(page) with { SeriesId = seriesId, Sort = BookSort.Series }, page, cancellationToken);
        return feed.Publications.Count == 0 ? null : feed with { Title = feed.Publications[0].SeriesName ?? "Series" };
    }

    public async Task<OpdsFeed> ComicsAsync(OpdsReader reader, bool newestFirst, int page, CancellationToken cancellationToken = default)
    {
        var found = await comics.ListSeriesAsync(new ComicSeriesQuery
        {
            Sort = newestFirst ? ComicSeriesSort.RecentlyAdded : ComicSeriesSort.Title,
            Skip = (page - 1) * PageSize,
            Take = PageSize
        }, reader.ProfileId, reader.Access, cancellationToken);
        var path = newestFirst ? "comics/new" : "comics";
        return Doors(path, newestFirst ? "New comics" : "All comics", path, found.Items.Select(Describe).ToList()) with { Page = page, Total = found.Total, HasMore = page * PageSize < found.Total };
    }

    public async Task<OpdsFeed?> ComicSeriesAsync(OpdsReader reader, Guid seriesId, int page, CancellationToken cancellationToken = default)
    {
        if (await comics.GetSeriesAsync(seriesId, reader.ProfileId, reader.Access, cancellationToken) is not { } series) return null;
        var found = await comics.ListIssuesAsync(new ComicIssueQuery { SeriesId = seriesId, Skip = (page - 1) * PageSize, Take = PageSize }, reader.ProfileId, reader.Access, cancellationToken);
        var items = await repository.GetItemsAsync(found.Items.Select(issue => issue.Id).ToList(), cancellationToken);
        var path = $"comics/{seriesId}";
        return Shelf(path, series.Title, path, page, found.Total, found.Items.Select(issue => Describe(issue, items.GetValueOrDefault(issue.Id), reader, issue.AddedAt)).ToList());
    }

    public async Task<OpdsFeed> SearchAsync(OpdsReader reader, string words, int page, CancellationToken cancellationToken = default)
    {
        var path = "search?q=" + Uri.EscapeDataString(words);
        if (words.Length == 0) return Shelf("search", "Search", path, 1, 0, []);

        var feed = await BookShelfAsync(reader, path, $"Search: {words}", Ebooks(page) with { Search = words }, page, cancellationToken);
        var series = await comics.ListSeriesAsync(new ComicSeriesQuery { Search = words, Skip = (page - 1) * PageSize, Take = PageSize }, reader.ProfileId, reader.Access, cancellationToken);
        return feed with
        {
            Id = "search",
            Doors = series.Items.Select(Describe).ToList(),
            Total = feed.Total + series.Total,
            HasMore = feed.HasMore || page * PageSize < series.Total
        };
    }

    private async Task<OpdsFeed> BookShelfAsync(OpdsReader reader, string path, string title, BookListQuery query, int page, CancellationToken cancellationToken)
    {
        if (!reader.CanDownload) return Shelf(path, title, path, page, 0, []);
        var found = await books.ListAsync(query, reader.ProfileId, reader.Access, cancellationToken);
        var items = await repository.GetItemsAsync(found.Items.Select(book => book.Id).ToList(), cancellationToken);
        return Shelf(path, title, path, page, found.Total, found.Items.Select(book => Describe(book, items.GetValueOrDefault(book.Id), reader)).ToList());
    }

    private static BookListQuery Ebooks(int page) => new() { Format = BookFormat.EBook, Skip = (page - 1) * PageSize, Take = PageSize };

    private OpdsFeed Doors(string id, string title, string path, IReadOnlyList<OpdsDoor> doors) =>
        new() { Id = id, Title = title, Path = path, Updated = clock.GetUtcNow().UtcDateTime, Doors = doors };

    private OpdsFeed DoorPage<T>(string id, string title, string path, int page, List<T> all, Func<T, OpdsDoor> describe) =>
        Doors(id, title, path, all.Skip((page - 1) * PageSize).Take(PageSize).Select(describe).ToList()) with { Page = page, Total = all.Count, HasMore = page * PageSize < all.Count };

    private OpdsFeed Shelf(string id, string title, string path, int page, int? total, IReadOnlyList<OpdsPublication> publications) => new()
    {
        Id = id,
        Title = title,
        Path = path,
        Updated = clock.GetUtcNow().UtcDateTime,
        Page = page,
        Total = total,
        HasMore = page * PageSize < total,
        Publications = publications
    };

    private static OpdsDoor Describe(ComicSeriesListItemVM series) =>
        new(series.StartYear is { } year ? $"{series.Title} ({year})" : series.Title, $"comics/{series.Id}", series.Publisher, series.Issues + series.CollectedEditions, series.CoverUrl);

    private static OpdsPublication Describe(BookListItemVM book, ReaderAppItem? item, OpdsReader reader) => new()
    {
        Id = book.Id,
        Title = book.Title,
        Authors = Names(book.Authors),
        Summary = book.HidesSpoilers ? null : item?.Overview,
        Language = item?.Language,
        Publisher = item?.Publisher,
        Issued = book.Year?.ToString("D4", CultureInfo.InvariantCulture),
        SeriesName = book.SeriesName,
        SeriesPosition = book.SeriesPosition,
        CoverUrl = book.CoverUrl,
        Updated = book.AddedAt,
        Files = FilesOf(item, reader)
    };

    private static OpdsPublication Describe(ComicIssueListItemVM issue, ReaderAppItem? item, OpdsReader reader, DateTime updated) => new()
    {
        Id = issue.Id,
        Title = issue.Title.Contains(issue.SeriesTitle, StringComparison.OrdinalIgnoreCase) ? issue.Title : $"{issue.SeriesTitle} {issue.Title}",
        Summary = issue.HidesSpoilers ? null : item?.Overview,
        Issued = issue.ReleaseDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        SeriesName = issue.SeriesTitle,
        CoverUrl = issue.CoverUrl,
        Updated = updated,
        Files = FilesOf(item, reader),
        Stream = issue.PageCount > 0 && item is { Files: [var first, ..] }
            ? new OpdsStream($"pages/{issue.Id}/{first.Id}/{{pageNumber}}?width={{maxWidth}}", issue.PageCount, issue.PageIndex > 0 ? issue.PageIndex + 1 : null)
            : null
    };

    private static List<OpdsFile> FilesOf(ReaderAppItem? item, OpdsReader reader) => item is null || !reader.CanDownload
        ? []
        : item.Files
            .Select(file => OpdsMediaTypes.Of(file.Container) is { } type ? new OpdsFile($"files/{item.Id}/{file.Id}", type, file.Container.ToUpperInvariant(), file.SizeBytes) : null)
            .OfType<OpdsFile>()
            .ToList();

    private static List<string> Names(string? authors) => (authors ?? string.Empty).Split(", ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}
