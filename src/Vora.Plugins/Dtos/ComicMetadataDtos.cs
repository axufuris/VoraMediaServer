namespace Vora.Plugins.Dtos;

public sealed record ComicSeriesQuery
{
    public string? ProviderId { get; init; }
    public string? ComicVineId { get; init; }
    public string? Name { get; init; }
    public int? YearBegan { get; init; }
    public int? Volume { get; init; }
    public string? Publisher { get; init; }
    public bool IsCollectedEdition { get; init; }
}

public sealed record ComicIssueQuery
{
    public string? ProviderId { get; init; }
    public string? ComicVineId { get; init; }
    public string? SeriesProviderId { get; init; }
    public string? Number { get; init; }
}

public sealed record ComicReference(string Id, string Name);

public enum ComicPictureKind
{
    StoryArc,
    Character,
    Team,
    Creator
}

public sealed record ComicPicture(string ProviderId, string? ImageUrl, string? PageUrl);

public sealed record ComicCredit(string Name, string? Id, IReadOnlyList<string> Roles);

public sealed record ComicSeriesMetadata
{
    public required string ProviderId { get; init; }
    public string? ComicVineId { get; init; }
    public string? GrandComicsDatabaseId { get; init; }
    public required string Name { get; init; }
    public string? SortName { get; init; }
    public IReadOnlyList<string> OtherNames { get; init; } = [];
    public int? Volume { get; init; }
    public int? YearBegan { get; init; }
    public int? YearEnded { get; init; }
    public string? Publisher { get; init; }
    public string? Imprint { get; init; }
    public string? SeriesType { get; init; }
    public string? Status { get; init; }
    public string? Language { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<string> Genres { get; init; } = [];
    public int? IssueCount { get; init; }
    public string? CoverUrl { get; init; }
    public string? PageUrl { get; init; }
    public IReadOnlyList<CatalogCredit> TextSources { get; init; } = [];
}

public sealed record ComicIssueSummary
{
    public required string ProviderId { get; init; }
    public string? SeriesProviderId { get; init; }
    public required string Number { get; init; }
    public string? Title { get; init; }
    public DateOnly? CoverDate { get; init; }
    public DateOnly? StoreDate { get; init; }
    public string? CoverUrl { get; init; }
}

public sealed record ComicIssueMetadata
{
    public required string ProviderId { get; init; }
    public string? SeriesProviderId { get; init; }
    public string? ComicVineId { get; init; }
    public string? GrandComicsDatabaseId { get; init; }
    public required string Number { get; init; }
    public string? Title { get; init; }
    public IReadOnlyList<string> StoryTitles { get; init; } = [];
    public DateOnly? CoverDate { get; init; }
    public DateOnly? StoreDate { get; init; }
    public string? Description { get; init; }
    public string? AgeRating { get; init; }
    public int? PageCount { get; init; }
    public string? Isbn { get; init; }
    public string? Upc { get; init; }
    public IReadOnlyList<ComicCredit> Credits { get; init; } = [];
    public IReadOnlyList<ComicReference> Characters { get; init; } = [];
    public IReadOnlyList<ComicReference> Teams { get; init; } = [];
    public IReadOnlyList<ComicReference> StoryArcs { get; init; } = [];
    public string? CoverUrl { get; init; }
    public string? PageUrl { get; init; }
    public IReadOnlyList<CatalogCredit> TextSources { get; init; } = [];
}
