using Vora.Application.Media;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Podcasts;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Downloads;

public enum OfflineTitleType
{
    Other,
    Video,
    Track,
    Ebook,
    Audiobook,
    Comic
}

public sealed record OfflinePart(Guid Id, long? SizeBytes);

public sealed record OfflineRecording(Guid Id, Guid ProfileId, string Title, string? FilePath, long SizeBytes);

public sealed record OfflineSubtitle(Guid Id, Guid PartId, string VideoPath, string? FilePath, string? Codec, int StreamIndex, int Ordinal);

public sealed record OfflinePlay(DateTime StartedAt, DateTime EndedAt, double PlayedSeconds, double PositionSeconds);

public interface IOfflineRepository
{
    Task<Dictionary<Guid, List<OfflinePart>>> GetPartsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken = default);
    Task<HashSet<Guid>> GetOpenableIdsAsync(IReadOnlyCollection<Guid> itemIds, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<Dictionary<Guid, OfflineTitleType>> GetTypesAsync(IReadOnlyCollection<Guid> itemIds, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<MediaItem>> LoadAsync(IReadOnlyCollection<Guid> itemIds, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<PodcastEpisode>> GetEpisodesAsync(IReadOnlyCollection<Guid> episodeIds, CancellationToken cancellationToken = default);
    Task<List<OfflineRecording>> GetRecordingsAsync(IReadOnlyCollection<Guid> recordingIds, CancellationToken cancellationToken = default);
    Task<string?> GetPartPathAsync(Guid partId, CancellationToken cancellationToken = default);
    Task<OfflineSubtitle?> GetSubtitleAsync(Guid trackId, CancellationToken cancellationToken = default);
    Task<ClientDevice?> GetDeviceAsync(string deviceId, CancellationToken cancellationToken = default);
    Task SetOfflineKeyAsync(Guid deviceRowId, string key, CancellationToken cancellationToken = default);
    Task<HashSet<Guid>> GetUsedKeysAsync(Guid profileId, IReadOnlyCollection<Guid> keys, CancellationToken cancellationToken = default);
    Task AddUsedKeyAsync(Guid profileId, Guid key, CancellationToken cancellationToken = default);
    Task ForgetUsedKeysAsync(DateTime before, CancellationToken cancellationToken = default);
    Task<bool> SaveWatchPlaceAsync(Guid profileId, Guid itemId, double positionSeconds, DateTime at, CancellationToken cancellationToken = default);
    Task<bool> MarkWatchedAsync(Guid profileId, Guid itemId, bool watched, DateTime at, CancellationToken cancellationToken = default);
    Task AddPlayAsync(Guid accountId, Guid profileId, Guid deviceRowId, Guid itemId, OfflinePlay play, CancellationToken cancellationToken = default);
}
