namespace Vora.Application.ReaderApps.Opds;

public sealed record OpdsFeed
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Path { get; init; }
    public DateTime Updated { get; init; }
    public int? Total { get; init; }
    public int Page { get; init; } = 1;
    public bool HasMore { get; init; }
    public IReadOnlyList<OpdsDoor> Doors { get; init; } = [];
    public IReadOnlyList<OpdsPublication> Publications { get; init; } = [];
}

public sealed record OpdsDoor(string Title, string Path, string? Summary = null, int? Count = null, string? CoverUrl = null, bool LeadsToBooks = true);

public sealed record OpdsPublication
{
    public required Guid Id { get; init; }
    public required string Title { get; init; }
    public IReadOnlyList<string> Authors { get; init; } = [];
    public string? Summary { get; init; }
    public string? Language { get; init; }
    public string? Publisher { get; init; }
    public string? Issued { get; init; }
    public string? SeriesName { get; init; }
    public decimal? SeriesPosition { get; init; }
    public string? CoverUrl { get; init; }
    public DateTime Updated { get; init; }
    public IReadOnlyList<OpdsFile> Files { get; init; } = [];
    public OpdsStream? Stream { get; init; }
}

public sealed record OpdsFile(string Path, string MediaType, string Title, long SizeBytes);

public sealed record OpdsStream(string Path, int Pages, int? LastRead);
