namespace Vora.Application.Books.Scanning;

public sealed record AudiobookScanRecord(
    Guid LibraryId,
    string FolderPath,
    AudiobookIdentity Identity,
    IReadOnlyList<AudiobookFile> Files,
    IReadOnlyList<TimelineChapter> Chapters,
    string? Overview,
    string? Publisher,
    string? Language,
    string? CoverUrl);

public sealed record KnownBookFile(Guid BookId, string FilePath, long? SizeBytes, DateTime? LastAnalyzedAt);

public sealed record SavedBook(Guid Id, bool IsNew);

public sealed record AudiobookScanResult(int Added, int Updated, int Missing, int Failed, IReadOnlyList<Guid> ChangedBookIds)
{
    public static readonly AudiobookScanResult Nothing = new(0, 0, 0, 0, []);
    public bool ChangedAnything => Added + Updated + Missing > 0;
}
