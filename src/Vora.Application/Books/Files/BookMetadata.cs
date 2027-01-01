namespace Vora.Application.Books.Files;

public sealed record BookContributor(string Name, string? SortName, IReadOnlyList<string> Roles);

public sealed record BookIdentifier(string? Scheme, string Value);

public sealed record BookSeriesEntry(string Name, decimal? Position);

public sealed record BookPublicationDate(int Year, int? Month, int? Day);

public sealed record BookMetadata
{
    public static BookMetadata Empty { get; } = new();

    public string? Title { get; init; }
    public string? SortTitle { get; init; }
    public string? Subtitle { get; init; }
    public IReadOnlyList<BookContributor> Creators { get; init; } = [];
    public IReadOnlyList<BookContributor> Contributors { get; init; } = [];
    public IReadOnlyList<string> Languages { get; init; } = [];
    public IReadOnlyList<BookIdentifier> Identifiers { get; init; } = [];
    public IReadOnlyList<string> Isbns { get; init; } = [];
    public string? Asin { get; init; }
    public string? Publisher { get; init; }
    public BookPublicationDate? Published { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<string> Subjects { get; init; } = [];
    public IReadOnlyList<BookSeriesEntry> Series { get; init; } = [];
    public string? Rights { get; init; }
}
