using Vora.Application.Books.Scanning;

namespace Vora.Application.Comics.Scanning;

public sealed record ComicScanRecord
{
    public required Guid LibraryId { get; init; }
    public required ComicIdentity Identity { get; init; }
    public required string FilePath { get; init; }
    public required long SizeBytes { get; init; }
    public required string Container { get; init; }
    public required int PageCount { get; init; }
    public string? CoverUrl { get; init; }
    public ComicInfo? Info { get; init; }
}

public sealed record SavedComic(Guid Id, bool IsNew, IReadOnlyList<Guid> ChangedSeriesIds);

public interface IComicScanRepository
{
    Task<List<KnownBookFile>> GetKnownFilesAsync(Guid libraryId);
    Task<SavedComic> SaveAsync(ComicScanRecord record, CancellationToken cancellationToken = default);
    Task RefreshSeriesAsync(Guid seriesId, CancellationToken cancellationToken = default);
}
