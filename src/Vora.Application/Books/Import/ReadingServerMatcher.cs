using Vora.Application.Books.Files;
using Vora.Application.Comics.Names;
using Vora.Application.Comics.Scanning;
using Vora.Plugins.Dtos;
using BookFormat = Vora.Domain.Enums.BookFormat;

namespace Vora.Application.Books.Import;

public sealed class ReadingServerMatcher
{
    private static readonly char[] Slashes = ['/', '\\'];

    private readonly ShelfMatcher _books;
    private readonly Dictionary<Guid, ShelfBook> _bookById;
    private readonly Dictionary<Guid, ShelfComic> _comicById;
    private readonly ILookup<string, ShelfComic> _comicsBySeries;
    private readonly ILookup<string, ShelfComic> _comicsByComicVine;
    private readonly ILookup<(string Name, long Size), Guid> _byFile;

    public ReadingServerMatcher(ShelfMatcher books, IReadOnlyCollection<ShelfBook> shelf, IReadOnlyCollection<ShelfComic> comics, IReadOnlyCollection<ShelfFile> files)
    {
        _books = books;
        _bookById = shelf.ToDictionary(book => book.Id);
        _comicById = comics.ToDictionary(comic => comic.Id);
        _comicsBySeries = comics.SelectMany(comic => comic.OtherSeriesKeys.Append(comic.SeriesKey).Select(key => (Key: key, Comic: comic))).ToLookup(named => named.Key, named => named.Comic);
        _comicsByComicVine = comics.Where(comic => comic.ComicVineId != null).ToLookup(comic => comic.ComicVineId ?? string.Empty);
        _byFile = files.ToLookup(file => (FileName(file.Path), file.Size), file => file.ItemId);
    }

    public List<ImportRow> Match(ReadingHistory history)
    {
        var rows = new List<ImportRow>();
        var seen = new HashSet<Guid>();
        foreach (var title in history.Titles.OrderByDescending(title => title.IsFinished).ThenByDescending(title => title.LastReadAt))
        {
            var row = Match(title);
            if (row.Comic is { } comic && !seen.Add(comic.Id)) continue;
            rows.Add(row);
        }
        return rows;
    }

    private ImportRow Match(ReadTitle title)
    {
        var sameFile = SameFile(title);
        var comic = sameFile is { } issueId && _comicById.TryGetValue(issueId, out var known) ? known : null;
        var book = sameFile is { } bookId ? _bookById.GetValueOrDefault(bookId) : null;
        if (comic == null && book == null && title.Kind is ReadTitleKind.Comic or ReadTitleKind.Unknown) comic = FindComic(title);

        var editions = comic == null && (book != null || title.Kind != ReadTitleKind.Comic) ? _books.Find(Describe(title, title.Title), book) : [];
        var isComic = comic != null || editions.Count == 0 && title.Kind == ReadTitleKind.Comic;
        return new ImportRow(Describe(title, isComic ? NameOf(title) : title.Title), editions, comic, isComic);
    }

    private Guid? SameFile(ReadTitle title)
    {
        if (title is not { Path: { } path, Size: { } size }) return null;
        var found = _byFile[(FileName(path), size)].Where(id => _bookById.ContainsKey(id) || _comicById.ContainsKey(id)).Distinct().Take(2).ToList();
        return found.Count == 1 ? found[0] : null;
    }

    private ShelfComic? FindComic(ReadTitle title)
    {
        if (title.ComicVineId is { } id && _comicsByComicVine[id].ToList() is { Count: 1 } linked) return linked[0];

        var named = title.Path is { } path ? ComicIdentities.Resolve(string.Join('/', path.Split(Slashes, StringSplitOptions.RemoveEmptyEntries).TakeLast(2)), null) : null;
        if (named != null)
        {
            if (Only(_comicsBySeries[named.SeriesKey].Where(comic => comic.IssueKey == named.IssueKey), named.RunYear) is { } byName) return byName;
        }

        if (title.Series is not { } series) return null;
        var (name, year) = SplitYear(series);
        var inSeries = _comicsBySeries[BookNames.TitleKey(name)].ToList();
        if (ComicFileNames.CleanIssue(title.Number?.TrimStart('#')) is { } number && Only(inSeries.Where(comic => comic.Number == number), title.SeriesYear ?? year) is { } byNumber) return byNumber;
        var volume = title.Number == null ? title.Volume : named is { Number: null } ? named.VolumeNumber : null;
        return volume == null ? null : Only(inSeries.Where(comic => comic.Number == null && comic.VolumeNumber == volume), null);
    }

    private static ShelfComic? Only(IEnumerable<ShelfComic> comics, int? year)
    {
        var found = comics.ToList();
        if (found.Count > 1 && year != null) found = found.FindAll(comic => (comic.RunYear ?? comic.SeriesYear) == year);
        return found.Count == 1 ? found[0] : null;
    }

    private static (string Name, int? Year) SplitYear(string series)
    {
        var name = series.TrimEnd();
        return name.Length > 7 && name[^1] == ')' && name[^6] == '(' && int.TryParse(name[^5..^1], out var year) && year is >= 1900 and < 2200 ? (name[..^6].TrimEnd(), year) : (name, null);
    }

    private static ExportedBook Describe(ReadTitle title, string name)
    {
        DateOnly? finishedOn = title.IsFinished && title.FinishedAt is { } end ? DateOnly.FromDateTime(end) : null;
        DateOnly? startedOn = title.StartedAt is { } start ? DateOnly.FromDateTime(start) : null;
        return new ExportedBook
        {
            Title = name,
            Authors = title.Authors.SelectMany(BookNames.SplitPeople).DistinctBy(BookNames.Key).ToList(),
            Isbn = BookIdentifiers.Isbn13(title.Isbn),
            Asin = title.Asin,
            Format = title.Kind switch { ReadTitleKind.Audiobook => BookFormat.Audiobook, ReadTitleKind.Comic => null, _ => BookFormat.EBook },
            Shelf = title.IsFinished ? ExportedShelf.Read : ExportedShelf.Reading,
            Rating = title.Rating,
            Reads = finishedOn is { } day ? [new ExportedRead(startedOn <= day ? startedOn : null, day)] : [],
            Place = title.IsFinished ? null : new ExportedPlace(EbookRules.Progress(title.Progress), title.PositionSeconds, title.LengthSeconds, title.PageIndex, title.LastReadAt)
        };
    }

    private static string NameOf(ReadTitle title) =>
        title.Series is not { } series ? title.Title
        : title.Number is { } number ? $"{series} #{number.TrimStart('#')}"
        : title.Volume is { } volume ? $"{series} Vol. {volume}"
        : series;

    private static string FileName(string path) => path[(path.LastIndexOfAny(Slashes) + 1)..].ToLowerInvariant();
}
