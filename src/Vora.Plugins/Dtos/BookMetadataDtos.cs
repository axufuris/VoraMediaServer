namespace Vora.Plugins.Dtos;

public enum BookFormat
{
    EBook,
    Audiobook
}

public sealed record BookQuery
{
    public BookFormat Format { get; init; }
    public string? ProviderId { get; init; }
    public string? Isbn { get; init; }
    public string? Asin { get; init; }
    public string? Title { get; init; }
    public string? Author { get; init; }
    public string? Narrator { get; init; }
    public int? Year { get; init; }
    public TimeSpan? Duration { get; init; }
    public string? Region { get; init; }
}

public sealed record BookPerson(string Name, string? Id = null);

public sealed record BookSeriesPlace(string Name, string? Position = null, string? Id = null);

public sealed record BookMetadata
{
    public required string ProviderId { get; init; }
    public string? EditionId { get; init; }
    public required string Title { get; init; }
    public string? Subtitle { get; init; }
    public IReadOnlyList<BookPerson> Authors { get; init; } = [];
    public IReadOnlyList<BookPerson> Narrators { get; init; } = [];
    public IReadOnlyList<BookSeriesPlace> Series { get; init; } = [];
    public string? Description { get; init; }
    public string? Publisher { get; init; }
    public DateOnly? PublishedOn { get; init; }
    public int? PublishedYear { get; init; }
    public int? FirstPublishedYear { get; init; }
    public string? Language { get; init; }
    public IReadOnlyList<string> Isbns { get; init; } = [];
    public string? Asin { get; init; }
    public string? Region { get; init; }
    public IReadOnlyList<string> Genres { get; init; } = [];
    public IReadOnlyList<string> Tags { get; init; } = [];
    public int? PageCount { get; init; }
    public TimeSpan? Duration { get; init; }
    public bool? IsAbridged { get; init; }
    public bool? IsAdult { get; init; }
    public double? Rating { get; init; }
    public int? RatingCount { get; init; }
    public string? CoverUrl { get; init; }
    public string? PageUrl { get; init; }
}

public sealed record BookChapter(string Title, TimeSpan Start, TimeSpan Length);

public sealed record BookChapterList
{
    public required string Asin { get; init; }
    public TimeSpan Duration { get; init; }
    public bool IsAccurate { get; init; }
    public TimeSpan BrandIntro { get; init; }
    public TimeSpan BrandOutro { get; init; }
    public IReadOnlyList<BookChapter> Chapters { get; init; } = [];
}

public sealed record BookAuthorMetadata
{
    public required string ProviderId { get; init; }
    public required string Name { get; init; }
    public IReadOnlyList<string> OtherNames { get; init; } = [];
    public string? Biography { get; init; }
    public string? Born { get; init; }
    public string? Died { get; init; }
    public string? ImageUrl { get; init; }
    public string? PageUrl { get; init; }
}
