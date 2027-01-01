using System.Globalization;
using System.Text.RegularExpressions;
using Vora.Application.Books.Files;
using Vora.Domain.Enums;

namespace Vora.Application.Books.Import;

public enum ReadingExportSource
{
    Goodreads,
    StoryGraph,
    Calibre
}

public enum ExportedShelf
{
    Other,
    ToRead,
    Reading,
    Read,
    NotFinished
}

public sealed record ExportedRead(DateOnly? StartedOn, DateOnly FinishedOn);

public sealed record ExportedPlace(double Progress, double? PositionSeconds, double? LengthSeconds, int? PageIndex, DateTime? ReadAt);

public sealed record ExportedBook
{
    public required string Title { get; init; }
    public IReadOnlyList<string> Authors { get; init; } = [];
    public string? Isbn { get; init; }
    public string? Asin { get; init; }
    public BookFormat? Format { get; init; }
    public ExportedShelf Shelf { get; init; }
    public decimal? Rating { get; init; }
    public IReadOnlyList<ExportedRead> Reads { get; init; } = [];
    public int TimesRead { get; init; }
    public DateOnly? AddedOn { get; init; }
    public ExportedPlace? Place { get; init; }
}

public sealed partial record ReadingExport(ReadingExportSource Source, IReadOnlyList<ExportedBook> Books)
{
    public const int MostBooks = 50_000;
    private const int MostReadsOfOneBook = 200;

    private static readonly string[] DateFormats = ["yyyy/MM/dd", "yyyy-MM-dd", "yyyy/M/d", "yyyy-M-d"];

    public static ReadingExport? Read(string text)
    {
        using var rows = CsvRows.Read(text).GetEnumerator();
        if (!rows.MoveNext()) return null;

        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < rows.Current.Count; i++) columns.TryAdd(rows.Current[i].Trim(), i);

        ReadingExportSource source;
        if (columns.ContainsKey("Title") && columns.ContainsKey("Exclusive Shelf")) source = ReadingExportSource.Goodreads;
        else if (columns.ContainsKey("Title") && columns.ContainsKey("Read Status")) source = ReadingExportSource.StoryGraph;
        else if (columns.ContainsKey("title") && columns.ContainsKey("authors") && columns.ContainsKey("uuid")) source = ReadingExportSource.Calibre;
        else return null;

        var books = new List<ExportedBook>();
        while (books.Count < MostBooks && rows.MoveNext())
        {
            var row = new Row(columns, rows.Current);
            if (row["Title"] is not { } title) continue;
            books.Add(source switch
            {
                ReadingExportSource.Goodreads => FromGoodreads(title, row),
                ReadingExportSource.Calibre => FromCalibre(title, row),
                _ => FromStoryGraph(title, row)
            });
        }
        return new ReadingExport(source, books);
    }

    private static ExportedBook FromGoodreads(string title, Row row)
    {
        var finishedOn = Date(row["Date Read"]);
        var timesRead = Count(row["Read Count"]);
        var shelf = Shelf(row["Exclusive Shelf"]);
        return new ExportedBook
        {
            Title = SeriesInTitle().Replace(title, string.Empty).Trim() is { Length: > 0 } plain ? plain : title,
            Authors = People(row["Author"], row["Additional Authors"]),
            Isbn = Isbn(row["ISBN13"]) ?? Isbn(row["ISBN"]),
            Format = Format(row["Binding"]),
            Shelf = shelf == ExportedShelf.Other && finishedOn != null ? ExportedShelf.Read : shelf,
            Rating = Rating(row["My Rating"]),
            Reads = finishedOn is { } day ? [new ExportedRead(null, day)] : [],
            TimesRead = timesRead,
            AddedOn = Date(row["Date Added"])
        };
    }

    private static ExportedBook FromStoryGraph(string title, Row row)
    {
        var reads = Reads(row["Dates Read"]);
        if (reads.Count == 0 && Date(row["Last Date Read"]) is { } last) reads = [new ExportedRead(null, last)];
        return new ExportedBook
        {
            Title = title,
            Authors = People(row["Authors"]),
            Isbn = Isbn(row["ISBN/UID"]),
            Format = Format(row["Format"]),
            Shelf = Shelf(row["Read Status"]),
            Rating = Rating(row["Star Rating"]),
            Reads = reads,
            TimesRead = Count(row["Read Count"]),
            AddedOn = Date(row["Date Added"])
        };
    }

    private static ExportedBook FromCalibre(string title, Row row) => new()
    {
        Title = title,
        Authors = People(row["authors"]),
        Isbn = Isbn(row["isbn"]),
        Shelf = row["#read"]?.ToLowerInvariant() is "true" or "yes" ? ExportedShelf.Read : ExportedShelf.Other,
        Rating = Rating(row["rating"])
    };

    private static ExportedShelf Shelf(string? name) => name?.ToLowerInvariant() switch
    {
        "read" => ExportedShelf.Read,
        "currently-reading" => ExportedShelf.Reading,
        "to-read" => ExportedShelf.ToRead,
        "did-not-finish" or "dnf" or "abandoned" or "paused" => ExportedShelf.NotFinished,
        _ => ExportedShelf.Other
    };

    private static BookFormat? Format(string? text) => text?.ToLowerInvariant() switch
    {
        null => null,
        var name when name.Contains("audio") || name.Contains("audible") => BookFormat.Audiobook,
        var name when name.Contains("kindle") || name.Contains("ebook") || name.Contains("e-book") || name.Contains("digital") || name.Contains("nook") => BookFormat.EBook,
        _ => null
    };

    private static IReadOnlyList<string> People(params string?[] lists) =>
        lists.SelectMany(BookNames.SplitPeople).DistinctBy(BookNames.Key).ToList();

    private static string? Isbn(string? text) => BookIdentifiers.Isbn13(text?.Trim('=', '"', ' '));

    private static decimal? Rating(string? stars) =>
        decimal.TryParse(stars, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) && value is > 0 and <= 5 ? value * 2 : null;

    private static int Count(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? Math.Min(count, MostReadsOfOneBook) : 0;

    private static List<ExportedRead> Reads(string? text)
    {
        var reads = new List<ExportedRead>();
        foreach (var piece in (text ?? string.Empty).Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(MostReadsOfOneBook))
        {
            var days = Day().Matches(piece).Select(match => Date(match.Value)).OfType<DateOnly>().ToList();
            if (days.Count >= 2) reads.Add(new ExportedRead(days[0] <= days[1] ? days[0] : null, days[1]));
            else if (days.Count == 1 && !piece.EndsWith('-')) reads.Add(new ExportedRead(null, days[0]));
        }
        return reads;
    }

    private static DateOnly? Date(string? text) =>
        Day().Match(text ?? string.Empty) is { Success: true } match
        && DateOnly.TryParseExact(match.Value, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
        && day.Year >= 1900
            ? day
            : null;

    [GeneratedRegex(@"\d{4}([/-])\d{1,2}\1\d{1,2}")]
    private static partial Regex Day();

    [GeneratedRegex(@"\s*\([^()]*#[^()]*\)\s*$")]
    private static partial Regex SeriesInTitle();

    private readonly struct Row(Dictionary<string, int> columns, IReadOnlyList<string> fields)
    {
        public string? this[string column] =>
            columns.TryGetValue(column, out var index) && index < fields.Count && fields[index].Trim() is { Length: > 0 } value ? value : null;
    }
}
