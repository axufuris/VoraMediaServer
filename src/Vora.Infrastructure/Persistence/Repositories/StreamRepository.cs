using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vora.Application.Integrations;
using Vora.Application.Media;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Dtos;
using Vora.Application.Streaming.ViewModels;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Entities.Users;

namespace Vora.Infrastructure.Persistence.Repositories;

public class StreamRepository(VoraDbContext context) : IStreamRepository
{
    public Task<bool> IsOpenableAsync(Guid mediaId, MediaAccessFilter access) =>
        context.MediaItems.AsNoTracking().Where(MediaAccessRules.Visible(access)).AnyAsync(m => m.Id == mediaId);

    public async Task<Guid> ResolvePlayableMediaIdAsync(Guid mediaId, Guid? profileId)
    {
        IQueryable<Episode> episodes;
        if (await context.MediaItems.AsNoTracking().AnyAsync(m => m.Id == mediaId && m is TvShow))
        {
            episodes = context.Set<Episode>().Where(e => e.Season.TvShowId == mediaId);
        }
        else if (await context.MediaItems.AsNoTracking().AnyAsync(m => m.Id == mediaId && m is Season))
        {
            episodes = context.Set<Episode>().Where(e => e.SeasonId == mediaId);
        }
        else
        {
            return mediaId;
        }

        return await EpisodeToPlay.PickAsync(context, episodes, profileId) ?? mediaId;
    }

    public async Task<Guid> ResolveTitleIdAsync(Guid mediaId)
    {
        var episodeShow = await context.Set<Episode>().AsNoTracking()
            .Where(e => e.Id == mediaId)
            .Select(e => (Guid?)e.Season.TvShowId)
            .FirstOrDefaultAsync();
        if (episodeShow.HasValue) return episodeShow.Value;

        var seasonShow = await context.Set<Season>().AsNoTracking()
            .Where(s => s.Id == mediaId)
            .Select(s => (Guid?)s.TvShowId)
            .FirstOrDefaultAsync();
        return seasonShow ?? mediaId;
    }

    public Task<TrackPreferences?> GetTrackPreferencesAsync(Guid profileId) =>
        context.Set<UserProfile>().AsNoTracking()
            .Where(p => p.Id == profileId)
            .Select(p => new TrackPreferences(p.PreferredAudioLanguage, p.SubtitleMode, p.PreferredSubtitleLanguage, p.PreferHearingImpairedSubtitles))
            .FirstOrDefaultAsync();

    public Task<ProfileTitlePlaybackChoice?> GetRememberedChoiceAsync(Guid profileId, string deviceId, Guid titleId) =>
        context.ProfileTitlePlaybackChoices.AsNoTracking()
            .FirstOrDefaultAsync(c => c.ProfileId == profileId && c.DeviceId == deviceId && c.TitleId == titleId);

    public async Task SaveRememberedChoiceAsync(ProfileTitlePlaybackChoice choice)
    {
        var stored = await context.ProfileTitlePlaybackChoices
            .FirstOrDefaultAsync(c => c.ProfileId == choice.ProfileId && c.DeviceId == choice.DeviceId && c.TitleId == choice.TitleId);
        if (stored == null) context.ProfileTitlePlaybackChoices.Add(choice);
        else context.Entry(stored).CurrentValues.SetValues(choice);
        await context.SaveChangesAsync();
    }

    public Task ForgetRememberedChoiceAsync(Guid profileId, string deviceId, Guid titleId) =>
        context.ProfileTitlePlaybackChoices
            .Where(c => c.ProfileId == profileId && c.DeviceId == deviceId && c.TitleId == titleId)
            .ExecuteDeleteAsync();

    public async Task SaveVideoTrackGeometryAsync(IReadOnlyCollection<VideoTrackGeometry> tracks)
    {
        foreach (var track in tracks)
        {
            await context.MediaVideoTracks
                .Where(t => t.Id == track.TrackId)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(t => t.Width, track.Width)
                    .SetProperty(t => t.Height, track.Height)
                    .SetProperty(t => t.Rotation, track.Rotation)
                    .SetProperty(t => t.FrameRate, track.FrameRate)
                    .SetProperty(t => t.HdrType, track.HdrType)
                    .SetProperty(t => t.DolbyVisionProfile, track.DolbyVisionProfile)
                    .SetProperty(t => t.CodecTag, track.CodecTag));
        }
    }

    public Task<MediaStreamInfoDto?> GetMediaStreamInfoAsync(Guid mediaId) =>
        context.MediaItems
            .AsNoTracking()
            .AsSplitQuery()
            .Where(m => m.Id == mediaId)
            .Select(m => new MediaStreamInfoDto
            {
                Id = m.Id,
                Parts = m.MediaParts.Select(p => new MediaPartStreamInfoDto
                {
                    Id = p.Id,
                    FilePath = p.FilePath,
                    Resolution = p.Resolution,
                    Edition = p.Edition,
                    Container = p.Container,
                    OverallBitrate = p.OverallBitrate,
                    VideoTracks = p.VideoTracks.Select(vt => new TrackStreamInfoDto
                    {
                        Id = vt.Id,
                        Codec = vt.Codec,
                        IsDefault = vt.IsDefault,
                        HdrType = vt.HdrType,
                        DolbyVisionProfile = vt.DolbyVisionProfile,
                        CodecTag = vt.CodecTag,
                        BitDepth = vt.BitDepth,
                        Bitrate = vt.Bitrate,
                        Width = vt.Width,
                        Height = vt.Height,
                        Rotation = vt.Rotation,
                        FrameRate = vt.FrameRate,
                        StreamIndex = vt.StreamIndex
                    }).ToList(),
                    AudioTracks = p.AudioTracks.OrderBy(at => at.StreamIndex).Select(at => new TrackStreamInfoDto
                    {
                        Id = at.Id,
                        Title = at.Title,
                        Codec = at.Codec,
                        Language = at.Language,
                        IsDefault = at.IsDefault,
                        Channels = at.Channels,
                        StreamIndex = at.StreamIndex
                    }).ToList(),
                    SubtitleTracks = p.SubtitleTracks.Select(st => new SubtitleStreamInfoDto
                    {
                        Id = st.Id,
                        Codec = st.Codec,
                        Language = st.Language,
                        IsDefault = st.IsDefault,
                        IsForced = st.IsForced,
                        IsHearingImpaired = st.IsHearingImpaired,
                        StreamIndex = st.StreamIndex,
                        IsExternal = st.ExternalFilePath != null
                    }).ToList()
                }).ToList()
            })
            .FirstOrDefaultAsync();

    public Task<List<Guid>> EndDeadSessionsAsync() => StreamHistoryProjection.EndDeadSessionsAsync(context);

    public async Task<List<Guid>> EndActiveSessionsForDeviceAsync(Guid clientDeviceId)
    {
        await EndActiveExtraSessionsForDeviceAsync(clientDeviceId);
        var now = DateTime.UtcNow;
        var mayComeBack = now - StreamManager.SweptSessionsComeBackWithin;
        return await context.Database
            .SqlQuery<Guid>($@"WITH target AS (SELECT ""Id"", ""EndedAt"" IS NULL AS ""WasPlaying"" FROM ""StreamSessions"" WHERE ""ClientDeviceId"" = {clientDeviceId} AND ""ExtraId"" IS NULL AND (""EndedAt"" IS NULL OR (""EndedAt"" = ""LastPingAt"" AND ""LastPingAt"" >= {mayComeBack})) FOR UPDATE),
ended AS (UPDATE ""StreamSessions"" AS s SET ""EndedAt"" = CASE WHEN s.""EndedAt"" IS NULL THEN GREATEST({now}, s.""LastPingAt"" + interval '1 microsecond') ELSE s.""LastPingAt"" + interval '1 microsecond' END FROM target WHERE s.""Id"" = target.""Id"" RETURNING s.""Id"", target.""WasPlaying"")
SELECT ""Id"" AS ""Value"" FROM ended WHERE ""WasPlaying""")
            .ToListAsync();
    }

    public async Task<List<(Guid SessionId, Guid ProfileId)>> GetActiveSessionsOfProfilesAsync(IReadOnlyCollection<Guid> profileIds)
    {
        var profiles = profileIds.Select(id => (Guid?)id).ToList();
        var sessions = await context.StreamSessions
            .AsNoTracking()
            .Where(s => s.EndedAt == null && profiles.Contains(s.UserProfileId))
            .Select(s => new { s.Id, s.UserProfileId })
            .ToListAsync();
        return sessions.Select(s => (s.Id, s.UserProfileId.GetValueOrDefault())).ToList();
    }

    public async Task<bool> StopVideoSessionAsync(Guid sessionId)
    {
        var now = DateTime.UtcNow;
        var wasPlaying = await context.Database
            .SqlQuery<bool>($@"WITH target AS (SELECT ""Id"", ""EndedAt"" IS NULL AS ""WasPlaying"" FROM ""StreamSessions"" WHERE ""Id"" = {sessionId} AND ""ExtraId"" IS NULL AND (""EndedAt"" IS NULL OR ""EndedAt"" = ""LastPingAt"") FOR UPDATE)
UPDATE ""StreamSessions"" AS s SET ""EndedAt"" = CASE WHEN s.""EndedAt"" IS NULL THEN GREATEST({now}, s.""LastPingAt"" + interval '1 microsecond') ELSE s.""LastPingAt"" + interval '1 microsecond' END FROM target WHERE s.""Id"" = target.""Id"" RETURNING target.""WasPlaying"" AS ""Value""")
            .ToListAsync();
        return wasPlaying.Contains(true);
    }

    public async Task<RecordedPing?> RecordPingAsync(StreamPing ping)
    {
        var clockStepped = ping.At + StreamManager.PingsCrossWithin;
        var quietSince = ping.At - StreamManager.QuietSessionsEndAfter;
        var wasPaused = await context.Database
            .SqlQuery<bool?>($@"WITH playing AS (SELECT ""Id"", ""IsPaused"", (""LastPingAt"" <= {ping.At} OR ""LastPingAt"" > {clockStepped}) AS ""InOrder"" FROM ""StreamSessions"" WHERE ""Id"" = {ping.SessionId} AND ""EndedAt"" IS NULL AND (""ExtraId"" IS NOT NULL OR ""LastPingAt"" >= {quietSince}) FOR UPDATE),
written AS (UPDATE ""StreamSessions"" AS s SET ""CurrentPosition"" = {ping.Position}, ""IsPaused"" = {ping.IsPaused}, ""LastPingAt"" = {ping.At},
""TotalPausedDuration"" = s.""TotalPausedDuration"" + CASE WHEN {ping.IsPaused} THEN GREATEST(0, EXTRACT(EPOCH FROM ({ping.At} - s.""LastPingAt"")))::double precision ELSE 0 END
FROM playing WHERE s.""Id"" = playing.""Id"" AND playing.""InOrder"" RETURNING s.""Id"")
SELECT CASE WHEN ""InOrder"" THEN ""IsPaused"" END AS ""Value"" FROM playing")
            .ToListAsync();
        return wasPaused switch
        {
            [] => null,
            [{ } paused] => new RecordedPing(paused),
            _ => new RecordedPing(false, Outdated: true)
        };
    }

    public async Task<AfterSilence?> RecordPingAfterSilenceAsync(StreamPing ping, DateTime? playedOnSince)
    {
        var oldest = ping.At - StreamManager.SweptSessionsComeBackWithin;
        var quietSince = ping.At - StreamManager.QuietSessionsEndAfter;
        var clockStepped = ping.At + StreamManager.PingsCrossWithin;
        var playedOn = playedOnSince.HasValue;
        var heardAt = playedOnSince ?? ping.At;
        var outcome = await context.Database
            .SqlQuery<string>($@"WITH quiet AS (SELECT s.""Id"", s.""EndedAt"" IS NULL AS ""Open"", s.""IsPaused"" AS ""WasPaused"",
(s.""LastPingAt"" >= {oldest} AND (s.""LastPingAt"" <= {ping.At} OR s.""LastPingAt"" > {clockStepped})) AS ""InOrder"",
(s.""LastPingAt"" >= {oldest} AND (s.""LastPingAt"" <= {ping.At} OR s.""LastPingAt"" > {clockStepped})
AND ((NOT {ping.IsPaused} AND {playedOn} AND {heardAt} > s.""LastPingAt""
AND NOT EXISTS (SELECT 1 FROM ""StreamSessions"" AS later WHERE later.""Id"" <> s.""Id"" AND later.""UserProfileId"" = s.""UserProfileId"" AND later.""MediaItemId"" = s.""MediaItemId"" AND later.""ExtraId"" IS NULL AND later.""StartedAt"" > s.""LastPingAt"" AND later.""EndedAt"" IS NULL AND NOT later.""IsPaused"" AND later.""LastPingAt"" >= {quietSince}))
OR (NOT EXISTS (SELECT 1 FROM ""StreamSessions"" AS later WHERE later.""Id"" <> s.""Id"" AND later.""UserProfileId"" = s.""UserProfileId"" AND later.""MediaItemId"" = s.""MediaItemId"" AND later.""ExtraId"" IS NULL AND later.""StartedAt"" > s.""LastPingAt"")
AND NOT EXISTS (SELECT 1 FROM ""UserMediaStates"" AS state WHERE state.""ProfileId"" = s.""UserProfileId"" AND state.""MediaItemId"" = s.""MediaItemId"" AND state.""LastPlayedAt"" > s.""LastPingAt"" + interval '1 second')))) AS ""MayGoOn""
FROM ""StreamSessions"" AS s WHERE s.""Id"" = {ping.SessionId} AND s.""ExtraId"" IS NULL AND (s.""EndedAt"" = s.""LastPingAt"" OR (s.""EndedAt"" IS NULL AND s.""LastPingAt"" < {quietSince})) FOR UPDATE OF s),
written AS (UPDATE ""StreamSessions"" AS s SET ""EndedAt"" = CASE WHEN quiet.""MayGoOn"" THEN NULL ELSE s.""LastPingAt"" END,
""CurrentPosition"" = CASE WHEN quiet.""MayGoOn"" THEN {ping.Position} ELSE s.""CurrentPosition"" END,
""IsPaused"" = CASE WHEN quiet.""MayGoOn"" THEN {ping.IsPaused} ELSE s.""IsPaused"" END,
""LastPingAt"" = CASE WHEN quiet.""MayGoOn"" THEN {ping.At} ELSE s.""LastPingAt"" END,
""TotalPausedDuration"" = s.""TotalPausedDuration"" + CASE WHEN quiet.""MayGoOn"" THEN GREATEST(0, EXTRACT(EPOCH FROM ({ping.At} - s.""LastPingAt"")))::double precision ELSE 0 END
FROM quiet WHERE s.""Id"" = quiet.""Id"" AND (quiet.""MayGoOn"" OR quiet.""Open"") RETURNING s.""Id"")
SELECT CASE WHEN NOT quiet.""MayGoOn"" AND NOT quiet.""Open"" THEN 'Held' WHEN NOT quiet.""MayGoOn"" THEN 'Ended' WHEN NOT quiet.""Open"" THEN 'Revived' WHEN quiet.""WasPaused"" THEN 'WasPaused' ELSE 'WasPlaying' END AS ""Value"" FROM quiet WHERE quiet.""MayGoOn"" OR quiet.""Open"" OR quiet.""InOrder""")
            .ToListAsync();
        return outcome is [var value] ? Enum.Parse<AfterSilence>(value) : null;
    }

    public Task<bool> IsStillPausedAsync(Guid sessionId) =>
        context.StreamSessions.AsNoTracking().AnyAsync(s => s.Id == sessionId && s.EndedAt == null && s.IsPaused);

    public Task<bool> IsStillOpenAsync(Guid sessionId) =>
        context.StreamSessions.AsNoTracking().AnyAsync(s => s.Id == sessionId && s.EndedAt == null);

    public async Task<List<PlaybackFacts>> GetPlaybackFactsAsync(IReadOnlyCollection<Guid> sessionIds)
    {
        var ids = sessionIds.Distinct().ToList();
        var rows = await context.StreamSessions
            .AsNoTracking()
            .Where(s => ids.Contains(s.Id) && s.ExtraId == null)
            .Select(s => new
            {
                s.Id,
                s.MediaItemId,
                s.ClientDeviceId,
                s.UserProfileId,
                ProfileName = s.UserProfile != null ? s.UserProfile.Name : s.User.DisplayName,
                AccountName = s.User.DisplayName,
                Client = s.ClientDevice.ClientName,
                Device = s.ClientDevice.Nickname != "" ? s.ClientDevice.Nickname : s.ClientDevice.DeviceName,
                Address = s.IpAddress ?? s.ClientDevice.LastIpAddress,
                s.Strategy,
                s.CurrentPosition,
                Duration = s.MediaItem.Analysis != null && s.MediaItem.Analysis.Duration.HasValue ? s.MediaItem.Analysis.Duration.Value.TotalSeconds : 0
            })
            .ToListAsync();

        return rows.Select(r => new PlaybackFacts(r.MediaItemId, r.ClientDeviceId, new PlaybackEventData(
            r.Id, "video", r.UserProfileId, r.ProfileName, r.AccountName, r.Client, r.Device, r.Address, r.Strategy, r.CurrentPosition, r.Duration))).ToList();
    }

    public async Task<List<NowPlayingSessionDto>> GetNowPlayingSessionsAsync(DateTime cutoffTime)
    {
        return await context.StreamSessions
            .AsNoTracking()
            .Where(s => s.EndedAt == null && s.LastPingAt >= cutoffTime)
            .Select(s => new NowPlayingSessionDto
            {
                SessionId = s.Id,
                MediaId = s.MediaItemId,
                IsExtra = s.ExtraId != null,
                Title = s.MediaItem.Title,
                TvShowTitle = s.MediaItem is Episode ? ((Episode)s.MediaItem).Season.TvShow.Title : null,
                SeasonNumber = s.MediaItem is Episode ? (int?)((Episode)s.MediaItem).Season.SeasonNumber : null,
                EpisodeNumber = s.MediaItem is Episode ? (int?)((Episode)s.MediaItem).EpisodeNumber : null,
                EndEpisodeNumber = s.MediaItem is Episode ? ((Episode)s.MediaItem).EndEpisodeNumber : null,
                PosterUrl = s.MediaItem.PosterUrl,
                Ids = new MediaExternalIds { TmdbId = s.MediaItem.TmdbId, TvdbId = s.MediaItem.TvdbId, ImdbId = s.MediaItem.ImdbId },
                ShowIds = s.MediaItem is Episode
                    ? new MediaExternalIds { TmdbId = ((Episode)s.MediaItem).Season.TvShow.TmdbId, TvdbId = ((Episode)s.MediaItem).Season.TvShow.TvdbId, ImdbId = ((Episode)s.MediaItem).Season.TvShow.ImdbId }
                    : null,
                DurationSeconds = s.MediaItem.Analysis != null && s.MediaItem.Analysis.Duration.HasValue
                    ? s.MediaItem.Analysis.Duration.Value.TotalSeconds
                    : 0,

                ClientName = s.ClientDevice.ClientName,
                DeviceName = s.ClientDevice.Nickname != "" ? s.ClientDevice.Nickname : s.ClientDevice.DeviceName,
                DeviceType = s.ClientDevice.DeviceType,
                IpAddress = s.IpAddress ?? s.ClientDevice.LastIpAddress,
                DeviceId = s.ClientDevice.DeviceId,

                Strategy = s.Strategy,
                VideoStrategy = s.VideoStrategy,
                AudioStrategy = s.AudioStrategy,
                SubtitleStrategy = s.SubtitleStrategy,

                Container = s.Container,
                VideoCodec = s.VideoCodec,
                AudioCodec = s.AudioCodec,
                TargetAudioChannels = s.TargetAudioChannels,
                Quality = s.Quality,
                BandwidthKbps = s.BandwidthKbps,
                Resolution = s.Resolution,
                HdrType = s.HdrType,
                OutputResolution = s.OutputResolution,
                OutputHdrType = s.OutputHdrType,
                DecisionLog = s.DecisionLog,

                CurrentPosition = s.CurrentPosition,
                IsPaused = s.IsPaused,

                UserName = s.UserProfile != null ? s.UserProfile.Name : "Unknown User",
                ProfileId = s.UserProfileId,
                AccountName = s.User.DisplayName,
                OriginalContainer = context.MediaParts.Where(p => p.Id == s.MediaPartId).Select(p => p.Container).FirstOrDefault(),
                OriginalVideoCodec = context.MediaVideoTracks.Where(t => t.Id == s.VideoTrackId).Select(t => t.Codec).FirstOrDefault(),
                OriginalAudioCodec = context.MediaAudioTracks.Where(t => t.Id == s.AudioTrackId).Select(t => t.Codec).FirstOrDefault(),
                OriginalAudioChannels = context.MediaAudioTracks.Where(t => t.Id == s.AudioTrackId).Select(t => t.Channels).FirstOrDefault(),
                OriginalSubtitleCodec = context.MediaSubtitleTracks.Where(t => t.Id == s.SubtitleTrackId).Select(t => t.Codec).FirstOrDefault()
            })
            .ToListAsync();
    }

    public Task<ClientDevice?> GetClientDeviceAsync(string deviceId) =>
        context.ClientDevices.FirstOrDefaultAsync(d => d.DeviceId == deviceId);

    public async Task<StreamSession> CreateSessionAsync(StreamSession session)
    {
        context.StreamSessions.Add(session);
        await context.SaveChangesAsync();
        return session;
    }

    public Task<StreamSession?> GetSessionAsync(Guid sessionId) =>
        context.StreamSessions.FindAsync(sessionId).AsTask();

    public Task<string?> GetSessionDeviceTypeAsync(Guid sessionId) =>
        context.StreamSessions
            .Where(s => s.Id == sessionId)
            .Select(s => (string?)s.ClientDevice.DeviceType)
            .FirstOrDefaultAsync();

    public Task EndActiveExtraSessionsForDeviceAsync(Guid clientDeviceId) =>
        context.StreamSessions
            .Where(s => s.ClientDeviceId == clientDeviceId && s.EndedAt == null && s.ExtraId != null)
            .ExecuteDeleteAsync();

    public Task DeleteSessionAsync(Guid sessionId) =>
        context.StreamSessions.Where(s => s.Id == sessionId).ExecuteDeleteAsync();

    public async Task<bool> UpdateUserMediaStateAsync(Guid profileId, Guid mediaItemId, double currentPosition, double mediaDuration, DateTime playedAt, DateTime keepsHandChangesAfter, bool heardLive, PingMovement movement, DateTime lastHeardAt)
    {
        var writing = DateTime.UtcNow;
        var isComplete = WatchStateTransition.IsComplete(currentPosition, mediaDuration);
        var isRestarted = WatchStateTransition.IsRestarted(currentPosition, mediaDuration);
        var resumePosition = WatchStateTransition.ResolveResumePosition(currentPosition, mediaDuration);
        var state = context.UserMediaStates.Where(s => s.ProfileId == profileId && s.MediaItemId == mediaItemId);
        var wasPlayed = isComplete && await state.AnyAsync(s => s.IsPlayed);

        var stampedBeforeAClockStep = (writing > playedAt ? writing : playedAt) + StreamManager.PingsCrossWithin;
        var writable = state.Where(s => s.StateChangedAt == null || s.StateChangedAt <= keepsHandChangesAfter || (heardLive && s.StateChangedAt > stampedBeforeAClockStep));
        if (movement != PingMovement.Played) writable = writable.Where(s => s.StateChangedAt == null || s.StateChangedAt < s.LastPlayedAt || (heardLive && s.StateChangedAt > stampedBeforeAClockStep));
        var itsOwnLastProgress = lastHeardAt.AddSeconds(1);
        if (movement == PingMovement.Unmoved) writable = writable.Where(s => s.LastPlayedAt <= itsOwnLastProgress || s.LastPlayedAt > stampedBeforeAClockStep);
        var rowsAffected = await writable
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.ResumePositionSeconds, resumePosition)
                // Watching a finished item again un-finishes it. The flag used to
                // be OR'd with its old value, which meant it could only ever go
                // true — so a re-watch stored a resume position that the details
                // page and Continue Watching both ignored.
                .SetProperty(x => x.IsPlayed, x => isComplete || (x.IsPlayed && !isRestarted))
                .SetProperty(x => x.LastPlayedAt, playedAt)
                .SetProperty(x => x.IsHiddenFromContinueWatching, false));

        if (rowsAffected > 0)
        {
            return isComplete && !wasPlayed;
        }

        if (movement == PingMovement.Unmoved || await state.AnyAsync()) return false;

        context.UserMediaStates.Add(new UserMediaState
        {
            ProfileId = profileId,
            MediaItemId = mediaItemId,
            ResumePositionSeconds = resumePosition,
            IsPlayed = isComplete,
            LastPlayedAt = playedAt,
            IsHiddenFromContinueWatching = false
        });
        await context.SaveChangesAsync();
        return isComplete;
    }

    public Task<MediaExtra?> GetMediaExtraAsync(Guid extraId) =>
        context.MediaExtras.AsNoTracking().FirstOrDefaultAsync(e => e.Id == extraId);

    public Task<ExtraThumbnailSourceDto?> GetExtraThumbnailSourceAsync(Guid extraId) =>
        context.MediaExtras
            .AsNoTracking()
            .Where(e => e.Id == extraId)
            .Select(e => new ExtraThumbnailSourceDto
            {
                ExtraId = e.Id,
                FallbackUrl = e.MediaItem.BackgroundUrl,
                Part = e.Parts
                    .OrderBy(p => p.PartNumber)
                    .ThenBy(p => p.Id)
                    .Select(p => new ExtraThumbnailPartDto { Id = p.Id, FilePath = p.FilePath, Duration = p.Duration })
                    .FirstOrDefault()
            })
            .FirstOrDefaultAsync();

    public Task<MediaStreamInfoDto?> GetExtraStreamInfoAsync(Guid extraId) =>
        context.MediaExtras
            .AsNoTracking()
            .AsSplitQuery()
            .Where(e => e.Id == extraId)
            .Select(e => new MediaStreamInfoDto
            {
                Id = e.Id,
                Parts = e.Parts.Select(p => new MediaPartStreamInfoDto
                {
                    Id = p.Id,
                    FilePath = p.FilePath,
                    Resolution = p.Resolution,
                    Container = p.Container,
                    OverallBitrate = p.OverallBitrate,
                    VideoTracks = p.VideoTracks.Select(vt => new TrackStreamInfoDto
                    {
                        Id = vt.Id,
                        Codec = vt.Codec,
                        IsDefault = vt.IsDefault,
                        HdrType = vt.HdrType,
                        DolbyVisionProfile = vt.DolbyVisionProfile,
                        CodecTag = vt.CodecTag,
                        BitDepth = vt.BitDepth,
                        Bitrate = vt.Bitrate,
                        Width = vt.Width,
                        Height = vt.Height,
                        Rotation = vt.Rotation,
                        FrameRate = vt.FrameRate,
                        StreamIndex = vt.StreamIndex
                    }).ToList(),
                    AudioTracks = p.AudioTracks.OrderBy(at => at.StreamIndex).Select(at => new TrackStreamInfoDto
                    {
                        Id = at.Id,
                        Title = at.Title,
                        Codec = at.Codec,
                        Language = at.Language,
                        IsDefault = at.IsDefault,
                        Channels = at.Channels,
                        StreamIndex = at.StreamIndex
                    }).ToList(),
                    SubtitleTracks = p.SubtitleTracks.Select(st => new SubtitleStreamInfoDto
                    {
                        Id = st.Id,
                        Codec = st.Codec,
                        Language = st.Language,
                        IsDefault = st.IsDefault,
                        IsForced = st.IsForced,
                        IsHearingImpaired = st.IsHearingImpaired,
                        StreamIndex = st.StreamIndex,
                        IsExternal = st.ExternalFilePath != null
                    }).ToList()
                }).ToList()
            })
            .FirstOrDefaultAsync();

    public async Task<MediaPart?> GetMediaPartForSessionAsync(Guid sessionId)
    {
        var session = await context.StreamSessions.FindAsync(sessionId);
        if (session == null)
        {
            return null;
        }

        // Resolve the actual selected part by session.MediaPartId — falling
        // back to the first-by-MediaItemId only when MediaPartId is empty
        // (e.g. legacy sessions). Include the track lists so the play
        // handler can look up StreamIndex by Track Guid for FFmpeg's `-map`
        // flags. Without this, FFmpeg's auto-selection grabbed the file's
        // default-flagged stream regardless of which one the user picked
        // in the Quality panel.
        // Split, because three sibling collections in one statement is a
        // cartesian product: a part with 1 video, 8 audio and 20 subtitle
        // tracks returns 160 rows to carry 29, and this runs on every play.
        var query = context.MediaParts
            .Include(p => p.VideoTracks)
            .Include(p => p.AudioTracks)
            .Include(p => p.SubtitleTracks)
            .AsSplitQuery()
            .AsQueryable();

        if (session.MediaPartId != Guid.Empty)
        {
            return await query.FirstOrDefaultAsync(p => p.Id == session.MediaPartId);
        }
        return await query.FirstOrDefaultAsync(p => p.MediaItemId == session.MediaItemId);
    }

    public Task<(List<HistorySessionDto> Data, int Total)> GetGroupedHistoryAsync(StreamHistoryQuery query) =>
        StreamHistoryProjection.LoadAsync(context, query);

    public async Task<RemovedHistoryVM> RemoveHistoryAsync(IReadOnlyCollection<Guid> sessionIds, HistoryOwner? owner)
    {
        var ids = sessionIds.Distinct().ToList();
        var sessions = context.StreamSessions.Where(s => ids.Contains(s.Id) && s.ExtraId == null);
        if (owner != null)
        {
            sessions = sessions.Where(s => s.UserId == owner.AccountId);
            if (owner.ProfileId is { } profileId) sessions = sessions.Where(s => s.UserProfileId == profileId);
        }

        var removed = await sessions.Where(s => s.EndedAt != null).ExecuteDeleteAsync();
        return new RemovedHistoryVM { Removed = removed, StillPlaying = await sessions.CountAsync() };
    }

    public async Task<IEnumerable<T>> GetProjectedActiveStreamsAsync<T>(TimeSpan activeThreshold, Expression<Func<StreamSession, T>> projection)
    {
        var cutoffTime = DateTime.UtcNow.Subtract(activeThreshold);

        return await context.StreamSessions
            .AsNoTracking()
            .Where(s => s.EndedAt == null && s.LastPingAt >= cutoffTime && s.ExtraId == null)
            .Select(projection)
            .ToListAsync();
    }
}
