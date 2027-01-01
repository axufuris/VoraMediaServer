namespace Vora.Application.Books.Stats;

public sealed record FinishedRead
{
    public Guid Id { get; init; }
    public Guid MediaItemId { get; init; }
    public Guid? WorkId { get; init; }
    public ReadingKind Kind { get; init; }
    public required string Title { get; init; }
    public string? Authors { get; init; }
    public string? ComicSeries { get; init; }
    public string? CoverUrl { get; init; }
    public List<string>? Genres { get; init; }
    public int? PageCount { get; init; }
    public double? LengthSeconds { get; init; }
    public double Progress { get; init; }
    public DateTime FinishedAt { get; init; }
}
