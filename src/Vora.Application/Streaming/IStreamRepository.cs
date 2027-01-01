using System.Linq.Expressions;
using Vora.Application.Media;
using Vora.Application.Streaming.Dtos;
using Vora.Application.Streaming.ViewModels;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Streaming;

public interface IStreamRepository
{
    Task<List<NowPlayingSessionDto>> GetNowPlayingSessionsAsync(DateTime cutoffTime);
    Task<List<Guid>> EndDeadSessionsAsync();
    Task<List<(Guid SessionId, Guid ProfileId)>> GetActiveSessionsOfProfilesAsync(IReadOnlyCollection<Guid> profileIds);
    Task<List<Vora.Application.Integrations.PlaybackFacts>> GetPlaybackFactsAsync(IReadOnlyCollection<Guid> sessionIds);
    Task<MediaStreamInfoDto?> GetMediaStreamInfoAsync(Guid mediaId);
    Task SaveVideoTrackGeometryAsync(IReadOnlyCollection<VideoTrackGeometry> tracks);
    Task<Guid> ResolvePlayableMediaIdAsync(Guid mediaId, Guid? profileId);
    Task<bool> IsOpenableAsync(Guid mediaId, MediaAccessFilter access);
    Task<Guid> ResolveTitleIdAsync(Guid mediaId);
    Task<ProfileTitlePlaybackChoice?> GetRememberedChoiceAsync(Guid profileId, string deviceId, Guid titleId);
    Task<TrackPreferences?> GetTrackPreferencesAsync(Guid profileId);
    Task SaveRememberedChoiceAsync(ProfileTitlePlaybackChoice choice);
    Task ForgetRememberedChoiceAsync(Guid profileId, string deviceId, Guid titleId);
    Task<ClientDevice?> GetClientDeviceAsync(string deviceId);
    Task<StreamSession> CreateSessionAsync(StreamSession session);
    Task<StreamSession?> GetSessionAsync(Guid sessionId);
    Task<string?> GetSessionDeviceTypeAsync(Guid sessionId);
    Task<List<Guid>> EndActiveSessionsForDeviceAsync(Guid clientDeviceId);
    Task EndActiveExtraSessionsForDeviceAsync(Guid clientDeviceId);
    Task DeleteSessionAsync(Guid sessionId);
    Task<bool> StopVideoSessionAsync(Guid sessionId);
    Task<RecordedPing?> RecordPingAsync(StreamPing ping);
    Task<AfterSilence?> RecordPingAfterSilenceAsync(StreamPing ping, DateTime? playedOnSince);
    Task<bool> UpdateUserMediaStateAsync(Guid profileId, Guid mediaItemId, double currentPosition, double mediaDuration, DateTime playedAt, DateTime keepsHandChangesAfter, bool heardLive, PingMovement movement, DateTime lastHeardAt);
    Task<bool> IsStillPausedAsync(Guid sessionId);
    Task<bool> IsStillOpenAsync(Guid sessionId);
    Task<MediaPart?> GetMediaPartForSessionAsync(Guid sessionId);
    Task<MediaExtra?> GetMediaExtraAsync(Guid extraId);
    Task<ExtraThumbnailSourceDto?> GetExtraThumbnailSourceAsync(Guid extraId);
    Task<MediaStreamInfoDto?> GetExtraStreamInfoAsync(Guid extraId);
    Task<(List<HistorySessionDto> Data, int Total)> GetGroupedHistoryAsync(StreamHistoryQuery query);
    Task<RemovedHistoryVM> RemoveHistoryAsync(IReadOnlyCollection<Guid> sessionIds, HistoryOwner? owner);
    Task<IEnumerable<T>> GetProjectedActiveStreamsAsync<T>(TimeSpan activeThreshold, Expression<Func<StreamSession, T>> projection);
}

public sealed record StreamPing(Guid SessionId, double Position, bool IsPaused, DateTime At);

public sealed record RecordedPing(bool WasPaused, bool Outdated = false);

public enum AfterSilence
{
    Revived,
    Ended,
    Held,
    WasPlaying,
    WasPaused
}

public enum PingMovement
{
    Unmoved,
    Moved,
    Played
}
