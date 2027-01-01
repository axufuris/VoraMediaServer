using Vora.Application.Media;
using Vora.Domain.Entities.Discovery;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Books.Import;

public sealed record ShelfComic(Guid Id, Guid SeriesId, string SeriesKey, int? SeriesYear, int? RunYear, string IssueKey, string? Number, int? VolumeNumber, string? ComicVineId, int? PageCount)
{
    public IReadOnlyList<string> OtherSeriesKeys { get; init; } = [];
}

public sealed record ShelfFile(Guid ItemId, string Path, long Size);

public interface IReadingImportRepository
{
    Task<List<ShelfBook>> GetShelfAsync(MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<ShelfComic>> GetComicShelfAsync(MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<ShelfFile>> GetFilesAsync(CancellationToken cancellationToken = default);
    Task<List<UserReadingState>> GetStatesAsync(Guid profileId, IReadOnlyCollection<Guid> bookIds, CancellationToken cancellationToken = default);
    Task<List<ReadingHistoryEntry>> GetFinishedReadsAsync(Guid profileId, IReadOnlyCollection<Guid> bookIds, CancellationToken cancellationToken = default);
    Task<List<UserMediaRating>> GetRatingsAsync(Guid profileId, IReadOnlyCollection<Guid> bookIds, CancellationToken cancellationToken = default);
    Task<List<UserWatchlistItem>> GetWantedAsync(Guid profileId, CancellationToken cancellationToken = default);
    void Add(UserReadingState state);
    void Add(ReadingHistoryEntry entry);
    void Add(UserMediaRating rating);
    void Add(UserWatchlistItem entry);
    void Remove(UserWatchlistItem entry);
    Task<bool> TrySaveAsync(CancellationToken cancellationToken = default);
    void Discard();
}
