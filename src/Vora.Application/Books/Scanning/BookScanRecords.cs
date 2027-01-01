namespace Vora.Application.Books.Scanning;

public abstract record BookScanRecord
{
    public required Guid LibraryId { get; init; }
    public required string FolderPath { get; init; }
    public required BookIdentity Identity { get; init; }
    public string? Overview { get; init; }
    public string? Publisher { get; init; }
    public string? Language { get; init; }
    public string? CoverUrl { get; init; }
    public IReadOnlyList<string> Genres { get; init; } = [];
}

public sealed record AudiobookScanRecord : BookScanRecord
{
    public required IReadOnlyList<AudiobookFile> Files { get; init; }
    public required IReadOnlyList<TimelineChapter> Chapters { get; init; }
}

public sealed record EbookScanRecord : BookScanRecord
{
    public required string FilePath { get; init; }
    public required long SizeBytes { get; init; }
    public required string Container { get; init; }
    public bool IsProtected { get; init; }
}

public sealed record KnownBookFile(Guid BookId, string FilePath, long? SizeBytes, DateTime? LastAnalyzedAt);

public sealed record UnreadableBookFile(string FilePath, long SizeBytes, DateTime ModifiedAt, string Reason, DateTime FoundAt);

public sealed record SavedBook(Guid Id, bool IsNew);

public sealed record BookScanResult(int Added, int Updated, int Missing, int Failed, IReadOnlyList<Guid> ChangedBookIds)
{
    public static readonly BookScanResult Nothing = new(0, 0, 0, 0, []);
    public bool ChangedAnything => Added + Updated + Missing > 0;
}
