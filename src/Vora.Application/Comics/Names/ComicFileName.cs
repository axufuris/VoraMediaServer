namespace Vora.Application.Comics.Names;

public enum ComicFileKind
{
    Standalone,
    Issue,
    Annual,
    Special,
    OneShot,
    CollectedVolume,
    TradePaperback,
    Hardcover,
    Omnibus,
    GraphicNovel
}

public sealed record ComicFileName
{
    public required string Series { get; init; }
    public ComicFileKind Kind { get; init; }
    public int? Volume { get; init; }
    public int? VolumeEnd { get; init; }
    public int? VolumeYear { get; init; }
    public int? Year { get; init; }
    public string? Issue { get; init; }
    public string? IssueEnd { get; init; }
    public int? IssueCount { get; init; }
    public string? IssueTitle { get; init; }
    public string? ScanGroup { get; init; }

    public decimal? IssueOrder => ComicFileNames.OrderOf(Issue);
}
