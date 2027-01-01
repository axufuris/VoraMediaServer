namespace Vora.Application.Books.Scanning;

public sealed record AudiobookTags
{
    public static readonly AudiobookTags None = new();

    public string? Title { get; init; }
    public string? Album { get; init; }
    public string? Subtitle { get; init; }
    public IReadOnlyList<string> Authors { get; init; } = [];
    public IReadOnlyList<string> Narrators { get; init; } = [];
    public IReadOnlyList<string> Composers { get; init; } = [];
    public string? Series { get; init; }
    public string? SeriesPart { get; init; }
    public string? Description { get; init; }
    public string? Publisher { get; init; }
    public string? Language { get; init; }
    public IReadOnlyList<string> Genres { get; init; } = [];
    public int? Year { get; init; }
    public int? Disc { get; init; }
    public int? Track { get; init; }
    public string? Asin { get; init; }
    public string? Isbn { get; init; }
    public byte[]? Cover { get; init; }
    public string? CoverMimeType { get; init; }
}
