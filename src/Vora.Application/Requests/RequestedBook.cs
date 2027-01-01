using Vora.Application.Books;
using Vora.Domain.Entities.Requests;
using Vora.Domain.Enums;

namespace Vora.Application.Requests;

public sealed record BookOnShelf(Guid Id, BookFormat Format, string Title, string? Authors, string? Asin, string? OpenLibraryWorkId);

public sealed record RequestedBook(string Title, string? Author, string? Asin, string? OpenLibraryWorkId, IReadOnlyList<BookFormat> Formats)
{
    private const string AsinPrefix = "az:";
    private const string OpenLibraryPrefix = "ol:";

    public string MainTitle => MainPart(Title);

    public static RequestedBook? Of(MediaRequest request) =>
        RequestTypes.IsBook(request.Type) ? Of(request.ExternalId, request.Title, request.Type, ReadingRequestDetails.Read(request.DetailsJson)) : null;

    public static RequestedBook Of(string externalId, string title, string type, ReadingRequestDetails details) => new(
        title,
        details.Author,
        BookIdentifiers.Asin(After(AsinPrefix, externalId)),
        After(OpenLibraryPrefix, externalId),
        details.FormatsFor(type).Select(format => format == Vora.Plugins.Dtos.BookFormat.EBook ? BookFormat.EBook : BookFormat.Audiobook).ToList());

    public bool Is(BookOnShelf book)
    {
        if (!Formats.Contains(book.Format)) return false;
        if (Same(Asin, book.Asin) || Same(OpenLibraryWorkId, book.OpenLibraryWorkId)) return true;
        return IsSameTitle(book.Title) && SharesAuthor(book.Authors);
    }

    public BookOnShelf? FoundIn(IReadOnlyList<BookOnShelf> books)
    {
        var found = Formats.Select(format => books.FirstOrDefault(book => book.Format == format && Is(book))).ToList();
        return found.Count > 0 && found.All(book => book != null) ? found[0] : null;
    }

    private bool IsSameTitle(string title)
    {
        var (asked, shelved) = (BookNames.TitleKey(Title), BookNames.TitleKey(title));
        if (asked.Length == 0 || shelved.Length == 0) return false;
        return asked == shelved
            || Title.Contains(':') && !title.Contains(':') && BookNames.TitleKey(MainTitle) == shelved
            || title.Contains(':') && !Title.Contains(':') && BookNames.TitleKey(MainPart(title)) == asked;
    }

    private bool SharesAuthor(string? authors)
    {
        var asked = Names(Author);
        return asked.Count > 0 && Names(authors).Any(asked.Contains);
    }

    private static HashSet<string> Names(string? authors) => BookNames.SplitPeople(authors)
        .Select(BookNames.Key)
        .Where(name => name.Length > 0)
        .ToHashSet(StringComparer.Ordinal);

    private static string MainPart(string title) => title.Split(':')[0].Trim();

    private static string? After(string prefix, string id) =>
        id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && id.Length > prefix.Length ? id[prefix.Length..] : null;

    private static bool Same(string? asked, string? shelved) =>
        !string.IsNullOrEmpty(asked) && string.Equals(asked, shelved?.Split('/')[^1], StringComparison.OrdinalIgnoreCase);
}

public sealed record RequestedComic(string ComicVineId, string SeriesKey, int? Year, string? IssueNumber = null)
{
    public static RequestedComic Of(string externalId, string title, int? year)
    {
        var (runId, number) = ComicIssueRequest.Read(externalId);
        return new RequestedComic(runId, BookNames.TitleKey(ComicIssueRequest.SeriesOf(title, number)), year, number);
    }
}

public interface IRequestedBookRepository
{
    Task<List<BookOnShelf>> GetAsync(IReadOnlyCollection<Guid> bookIds, CancellationToken cancellationToken = default);
    Task<List<BookOnShelf>> FindCandidatesAsync(RequestedBook book, CancellationToken cancellationToken = default);
    Task<ComicRunToComplete?> GetComicRunAsync(Guid runId, CancellationToken cancellationToken = default);
    Task<Guid?> FindComicSeriesAsync(RequestedComic comic, CancellationToken cancellationToken = default);
}

public static class RequestedTitles
{
    public static async Task<Guid?> FindOnShelfAsync(this IRequestedBookRepository shelf, string type, string externalId, string title, ReadingRequestDetails details, CancellationToken cancellationToken = default)
    {
        if (!RequestTypes.IsBook(type)) return await shelf.FindComicSeriesAsync(RequestedComic.Of(externalId, title, details.Year), cancellationToken);
        var wanted = RequestedBook.Of(externalId, title, type, details);
        return wanted.FoundIn(await shelf.FindCandidatesAsync(wanted, cancellationToken))?.Id;
    }
}

public interface IBookArrivals
{
    Task ArrivedAsync(Guid libraryId, IReadOnlyCollection<Guid> bookIds, CancellationToken cancellationToken = default);
}
