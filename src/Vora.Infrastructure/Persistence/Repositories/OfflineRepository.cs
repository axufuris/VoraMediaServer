using Microsoft.EntityFrameworkCore;
using Vora.Application.Downloads;
using Vora.Application.Media;
using Vora.Application.Streaming;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Podcasts;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class OfflineRepository(VoraDbContext context) : IOfflineRepository
{
    public async Task<Dictionary<Guid, List<OfflinePart>>> GetPartsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken = default)
    {
        var items = await context.MediaItems
            .AsNoTracking()
            .Where(m => itemIds.Contains(m.Id) && m.MissingSince == null)
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);
        var parts = await context.MediaParts
            .AsNoTracking()
            .Where(p => p.MediaItemId != null && items.Contains(p.MediaItemId.Value))
            .Select(p => new { ItemId = p.MediaItemId, p.Id, p.FileSizeBytes })
            .ToListAsync(cancellationToken);
        var byItem = parts.ToLookup(p => p.ItemId, p => new OfflinePart(p.Id, p.FileSizeBytes));
        return items.ToDictionary(id => id, id => byItem[id].ToList());
    }

    public async Task<HashSet<Guid>> GetOpenableIdsAsync(IReadOnlyCollection<Guid> itemIds, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        await context.MediaItems
            .AsNoTracking()
            .Where(m => itemIds.Contains(m.Id))
            .Where(MediaAccessRules.Openable(access))
            .Select(m => m.Id)
            .ToHashSetAsync(cancellationToken);

    public Task<Dictionary<Guid, OfflineTitleType>> GetTypesAsync(IReadOnlyCollection<Guid> itemIds, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        context.MediaItems
            .AsNoTracking()
            .Where(m => itemIds.Contains(m.Id))
            .Where(MediaAccessRules.Openable(access))
            .Select(m => new
            {
                m.Id,
                Type = m is Movie ? OfflineTitleType.Video
                    : m is Episode ? OfflineTitleType.Video
                    : m is Track ? OfflineTitleType.Track
                    : m is ComicIssue ? OfflineTitleType.Comic
                    : m is Book && ((Book)m).Format == BookFormat.Audiobook ? OfflineTitleType.Audiobook
                    : m is Book ? OfflineTitleType.Ebook
                    : OfflineTitleType.Other
            })
            .ToDictionaryAsync(m => m.Id, m => m.Type, cancellationToken);

    public Task<List<MediaItem>> LoadAsync(IReadOnlyCollection<Guid> itemIds, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        context.MediaItems
            .AsNoTracking()
            .AsSplitQuery()
            .Where(m => itemIds.Contains(m.Id))
            .Where(MediaAccessRules.Openable(access))
            .Include(m => m.MediaParts).ThenInclude(p => p.VideoTracks)
            .Include(m => m.MediaParts).ThenInclude(p => p.AudioTracks)
            .Include(m => m.MediaParts).ThenInclude(p => p.SubtitleTracks)
            .OrderBy(m => m.Id)
            .ToListAsync(cancellationToken);

    public Task<List<PodcastEpisode>> GetEpisodesAsync(IReadOnlyCollection<Guid> episodeIds, CancellationToken cancellationToken = default) =>
        context.PodcastEpisodes.AsNoTracking().Include(e => e.Show).Where(e => episodeIds.Contains(e.Id)).ToListAsync(cancellationToken);

    public Task<List<OfflineRecording>> GetRecordingsAsync(IReadOnlyCollection<Guid> recordingIds, CancellationToken cancellationToken = default) =>
        context.IptvRecordingSessions
            .AsNoTracking()
            .Where(s => recordingIds.Contains(s.Id))
            .Select(s => new OfflineRecording(s.Id, s.Schedule.ProfileId, s.Title, s.OutputFilePath, s.FileSizeBytes))
            .ToListAsync(cancellationToken);

    public Task<string?> GetPartPathAsync(Guid partId, CancellationToken cancellationToken = default) =>
        context.MediaParts.AsNoTracking().Where(p => p.Id == partId).Select(p => (string?)p.FilePath).FirstOrDefaultAsync(cancellationToken);

    public Task<OfflineSubtitle?> GetSubtitleAsync(Guid trackId, CancellationToken cancellationToken = default) =>
        context.MediaSubtitleTracks
            .AsNoTracking()
            .Where(t => t.Id == trackId)
            .Select(t => new OfflineSubtitle(t.Id, t.MediaPartId, t.MediaPart.FilePath, t.ExternalFilePath, t.Codec, t.StreamIndex,
                t.MediaPart.SubtitleTracks.Count(other => other.ExternalFilePath == null && other.StreamIndex < t.StreamIndex)))
            .FirstOrDefaultAsync(cancellationToken);

    public Task<ClientDevice?> GetDeviceAsync(string deviceId, CancellationToken cancellationToken = default) =>
        context.ClientDevices.AsNoTracking().FirstOrDefaultAsync(d => d.DeviceId == deviceId, cancellationToken);

    public Task SetOfflineKeyAsync(Guid deviceRowId, string key, CancellationToken cancellationToken = default) =>
        context.ClientDevices.Where(d => d.Id == deviceRowId).ExecuteUpdateAsync(set => set.SetProperty(d => d.OfflineKey, key), cancellationToken);

    public Task<HashSet<Guid>> GetUsedKeysAsync(Guid profileId, IReadOnlyCollection<Guid> keys, CancellationToken cancellationToken = default) =>
        context.OfflineEntries.AsNoTracking().Where(e => e.ProfileId == profileId && keys.Contains(e.Key)).Select(e => e.Key).ToHashSetAsync(cancellationToken);

    public async Task AddUsedKeyAsync(Guid profileId, Guid key, CancellationToken cancellationToken = default)
    {
        context.OfflineEntries.Add(new OfflineEntry { ProfileId = profileId, Key = key });
        await context.SaveChangesAsync(cancellationToken);
    }

    public Task ForgetUsedKeysAsync(DateTime before, CancellationToken cancellationToken = default) =>
        context.OfflineEntries.Where(e => e.ReceivedAt < before).ExecuteDeleteAsync(cancellationToken);

    public async Task<bool> SaveWatchPlaceAsync(Guid profileId, Guid itemId, double positionSeconds, DateTime at, CancellationToken cancellationToken = default)
    {
        var length = await LengthAsync(itemId, cancellationToken);
        var state = await context.UserMediaStates.FirstOrDefaultAsync(s => s.ProfileId == profileId && s.MediaItemId == itemId, cancellationToken);
        if (IsNewer(state, at)) return false;

        var position = length > 0 ? Math.Min(positionSeconds, length) : positionSeconds;
        state ??= Add(profileId, itemId);
        state.IsPlayed = WatchStateTransition.ResolveIsPlayed(state.IsPlayed, position, length);
        state.ResumePositionSeconds = WatchStateTransition.ResolveResumePosition(position, length);
        state.LastPlayedAt = at;
        state.IsHiddenFromContinueWatching = false;
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> MarkWatchedAsync(Guid profileId, Guid itemId, bool watched, DateTime at, CancellationToken cancellationToken = default)
    {
        var state = await context.UserMediaStates.FirstOrDefaultAsync(s => s.ProfileId == profileId && s.MediaItemId == itemId, cancellationToken);
        var isNewer = IsNewer(state, at);
        if (!watched && (isNewer || state == null)) return !isNewer;

        state ??= Add(profileId, itemId, at);
        state.IsPlayed = watched;
        state.ResumePositionSeconds = 0;
        if (!isNewer) state.StateChangedAt = at;
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task AddPlayAsync(Guid accountId, Guid profileId, Guid deviceRowId, Guid itemId, OfflinePlay play, CancellationToken cancellationToken = default)
    {
        var parts = await context.MediaParts
            .AsNoTracking()
            .AsSplitQuery()
            .Where(p => p.MediaItemId == itemId)
            .Include(p => p.VideoTracks)
            .Include(p => p.AudioTracks)
            .OrderBy(p => p.PartNumber).ThenBy(p => p.Id)
            .ToListAsync(cancellationToken);
        if (parts.FirstOrDefault() is not { } part) return;

        var video = CoverImageTracks.MainVideoTrack(part.VideoTracks);
        var audio = part.AudioTracks.OrderByDescending(t => t.IsDefault).ThenBy(t => t.StreamIndex).FirstOrDefault();
        context.StreamSessions.Add(new StreamSession
        {
            MediaItemId = itemId,
            UserId = accountId,
            UserProfileId = profileId,
            ClientDeviceId = deviceRowId,
            MediaPartId = part.Id,
            VideoTrackId = video?.Id ?? Guid.Empty,
            AudioTrackId = audio?.Id ?? Guid.Empty,
            Strategy = "DirectPlay",
            VideoStrategy = "DirectPlay",
            AudioStrategy = "DirectPlay",
            SubtitleStrategy = "None",
            VideoCodec = video?.Codec ?? string.Empty,
            AudioCodec = audio?.Codec ?? string.Empty,
            Container = part.Container ?? string.Empty,
            Resolution = part.Resolution,
            HdrType = video?.HdrType,
            Quality = "Offline",
            DecisionLog = "Played from a saved copy.",
            StartPosition = Math.Max(0, play.PositionSeconds - play.PlayedSeconds),
            CurrentPosition = play.PositionSeconds,
            TotalPausedDuration = Math.Max(0, (play.EndedAt - play.StartedAt).TotalSeconds - play.PlayedSeconds),
            StartedAt = play.StartedAt,
            LastPingAt = play.EndedAt,
            EndedAt = play.EndedAt
        });
        await context.SaveChangesAsync(cancellationToken);
    }

    private static bool IsNewer(UserMediaState? state, DateTime at) => state != null && (state.LastPlayedAt > at || state.StateChangedAt > at);

    private UserMediaState Add(Guid profileId, Guid itemId, DateTime? playedAt = null)
    {
        var state = new UserMediaState { ProfileId = profileId, MediaItemId = itemId };
        if (playedAt is { } at) state.LastPlayedAt = at;
        context.UserMediaStates.Add(state);
        return state;
    }

    private async Task<double> LengthAsync(Guid itemId, CancellationToken cancellationToken)
    {
        var lengths = await context.MediaParts.AsNoTracking().Where(p => p.MediaItemId == itemId && p.Duration != null).Select(p => p.Duration).ToListAsync(cancellationToken);
        return lengths.Max()?.TotalSeconds ?? 0;
    }
}
