using System.Security.Cryptography;
using System.Text;
using Vora.Application.Books;
using Vora.Application.Books.Import;
using Vora.Application.Requests;
using Vora.Domain.Entities.Discovery;
using Vora.Domain.Enums;

namespace Vora.Application.Watchlist;

public static class WantedBook
{
    public const string ByIsbn = "isbn";
    public const string ByTitle = "title";

    public static string TypeOf(BookFormat format) => format == BookFormat.EBook ? RequestTypes.EBook : RequestTypes.Audiobook;

    public static (string ProviderId, string ExternalId) KeyOf(ExportedBook book) => book.Isbn is { } isbn
        ? (ByIsbn, isbn)
        : (ByTitle, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(BookNames.WorkKey(book.Title, book.Authors.FirstOrDefault())))));

    public static IReadOnlyList<string> WorkKeys(string title, IEnumerable<string> authors) =>
        authors.Where(author => BookNames.Key(author).Length > 0).Select(author => BookNames.WorkKey(title, author)).ToList();

    public static IReadOnlyList<string> WorkKeys(UserWatchlistItem entry) => WorkKeys(entry.Title, BookNames.SplitPeople(entry.Author));

    public static ShelfBook? FoundIn(ShelfMatcher shelf, UserWatchlistItem entry)
    {
        var format = RequestTypes.Canonical(entry.Type) == RequestTypes.EBook ? BookFormat.EBook : BookFormat.Audiobook;
        var editions = shelf.Find(new ExportedBook
        {
            Title = entry.Title,
            Authors = BookNames.SplitPeople(entry.Author),
            Isbn = entry.ProviderId == ByIsbn ? entry.ExternalId : null,
            Format = format
        });
        var takesAnyFormat = entry.ProviderId is ByIsbn or ByTitle;
        return editions.FirstOrDefault(edition => takesAnyFormat || edition.Format == format);
    }
}
