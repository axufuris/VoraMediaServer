namespace Vora.Plugins.Dtos;

public enum ReadTitleKind
{
    Unknown,
    Book,
    Audiobook,
    Comic
}

public sealed record ReadTitle
{
    public required ReadTitleKind Kind { get; init; }
    public required string Title { get; init; }
    public IReadOnlyList<string> Authors { get; init; } = [];
    public string? Isbn { get; init; }
    public string? Asin { get; init; }

    public string? Series { get; init; }
    public int? SeriesYear { get; init; }
    public string? Number { get; init; }
    public int? Volume { get; init; }
    public string? ComicVineId { get; init; }

    public string? Path { get; init; }
    public long? Size { get; init; }

    public bool IsFinished { get; init; }
    public DateTime? StartedAt { get; init; }
    public DateTime? FinishedAt { get; init; }
    public DateTime? LastReadAt { get; init; }
    public double Progress { get; init; }
    public double? PositionSeconds { get; init; }
    public double? LengthSeconds { get; init; }
    public int? PageIndex { get; init; }
    public decimal? Rating { get; init; }
}

public sealed record ReadingHistory(IReadOnlyList<ReadTitle> Titles);
