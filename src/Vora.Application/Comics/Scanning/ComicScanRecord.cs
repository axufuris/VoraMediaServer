using Vora.Application.Books.Scanning;
using Vora.Application.Comics.Names;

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
    public ComicPageNames Inside { get; init; } = ComicPageNames.Silent;
}

public sealed record SavedComic(Guid Id, bool IsNew, IReadOnlyList<Guid> ChangedSeriesIds, bool NeedsCover = false, string? NowFirst = null);

public interface IComicScanRepository
{
    Task<List<KnownBookFile>> GetKnownFilesAsync(Guid libraryId);
    Task<List<ComicTwin>> GetTwinsAsync(ComicScanRecord record, CancellationToken cancellationToken = default);
    Task<List<FiledComic>> GetFiledComicsAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task<List<Guid>> GetLibrariesReadBeforeAsync(DateTime moment, CancellationToken cancellationToken = default);
    Task<SavedComic> SaveAsync(ComicScanRecord record, CancellationToken cancellationToken = default);
    Task SetCoverAsync(Guid issueId, string coverUrl, CancellationToken cancellationToken = default);
    Task RefreshSeriesAsync(Guid seriesId, CancellationToken cancellationToken = default);
}
