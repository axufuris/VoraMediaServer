using Vora.Domain.Enums;

namespace Vora.Application.Books.Import;

public sealed record ShelfBook(Guid Id, BookFormat Format, string Title, string? Authors, string? Isbn, Guid? WorkId, string? Asin = null, double? LengthSeconds = null);

public sealed class ShelfMatcher
{
    private static readonly char[] SubtitleMarks = [':', '(', '–', '—'];

    private readonly ILookup<string, ShelfBook> _byIsbn;
    private readonly ILookup<string, ShelfBook> _byAsin;
    private readonly ILookup<Guid, ShelfBook> _byWork;
    private readonly ILookup<string, ShelfBook> _byTitle;
    private readonly ILookup<string, ShelfBook> _byMainTitle;

    public ShelfMatcher(IReadOnlyCollection<ShelfBook> shelf)
    {
        _byIsbn = Lookup(shelf, book => Files.BookIdentifiers.Isbn13(book.Isbn) is { } isbn ? [isbn] : []);
        _byAsin = Lookup(shelf, book => string.IsNullOrWhiteSpace(book.Asin) ? [] : [book.Asin.ToUpperInvariant()]);
        _byWork = shelf.Where(book => book.WorkId != null).ToLookup(book => book.WorkId.GetValueOrDefault());
        _byTitle = Lookup(shelf, book => Keys(book.Title, BookNames.SplitPeople(book.Authors)));
        _byMainTitle = Lookup(shelf, book => Keys(MainTitle(book.Title), BookNames.SplitPeople(book.Authors)));
    }

    public IReadOnlyList<ShelfBook> Find(ExportedBook wanted, ShelfBook? sameFile = null)
    {
        List<ShelfBook> found = sameFile == null ? [] : [sameFile];
        if (found.Count == 0 && wanted.Asin is { } asin) found = _byAsin[asin.ToUpperInvariant()].ToList();
        if (found.Count == 0 && wanted.Isbn is { } isbn) found = _byIsbn[isbn].ToList();
        if (found.Count == 0) found = Named(_byTitle, wanted.Title, wanted.Authors);
        if (found.Count == 0) found = OneWork(Named(_byMainTitle, MainTitle(wanted.Title), wanted.Authors));

        return found
            .Concat(found.Where(book => book.WorkId != null).SelectMany(book => _byWork[book.WorkId.GetValueOrDefault()]))
            .DistinctBy(book => book.Id)
            .OrderBy(book => wanted.Format is { } format && book.Format != format)
            .ThenBy(book => book.Format != BookFormat.EBook)
            .ThenBy(book => book.Id)
            .ToList();
    }

    private static List<ShelfBook> Named(ILookup<string, ShelfBook> books, string title, IReadOnlyList<string> authors) =>
        Keys(title, authors).SelectMany(key => books[key]).DistinctBy(book => book.Id).ToList();

    private static List<ShelfBook> OneWork(List<ShelfBook> books) =>
        books.Select(book => book.WorkId ?? book.Id).Distinct().Count() == 1 ? books : [];

    private static IEnumerable<string> Keys(string title, IReadOnlyList<string> authors) =>
        BookNames.TitleKey(title).Length == 0 ? [] : authors.Where(author => BookNames.Key(author).Length > 0).Select(author => BookNames.WorkKey(title, author));

    private static string MainTitle(string title) =>
        title.IndexOfAny(SubtitleMarks) is var end and > 0 && title[..end].Trim() is { Length: > 0 } main ? main : title;

    private static ILookup<string, ShelfBook> Lookup(IReadOnlyCollection<ShelfBook> shelf, Func<ShelfBook, IEnumerable<string>> keys) =>
        shelf.SelectMany(book => keys(book).Select(key => (Key: key, Book: book))).ToLookup(row => row.Key, row => row.Book);
}
