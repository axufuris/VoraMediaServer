using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.Admin;
using Vora.Application.Analysis;
using Vora.Application.Integrations;
using Vora.Application.Devices;
using Vora.Application.Maintenance;
using Vora.Application.Settings;
using Vora.Application.Streaming.Dtos;
using Vora.Application.Streaming.ViewModels;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Application.Media;

namespace Vora.Application.Streaming;

public record DeviceCapsDto(string[] VideoCodecs, string[] AudioCodecs, string[] Containers, int MaxAudioChannels, int ClientBandwidthKbps, int RequestedClientBitrateKbps, int RequestedMaxResolution = 0, string[]? SupportedHdrFormats = null, int MaxVideoBitDepth = 0, int DetectedAudioChannels = 0, int PickedAudioChannels = 0, bool PlaysAnyAudioLayout = false, bool CanSwitchAudioTracks = false, string[]? HlsVideoCodecs = null, int RequestedMaxWidth = 0, int DisplayWidth = 0, int DisplayHeight = 0, int MeasuredBandwidthKbps = 0, bool? RendersImageSubtitles = null, int[]? DolbyVisionProfiles = null, bool HlsDolbyVision = false, string[]? HlsAudioCodecs = null)
{
    public AudioOutputRequest AudioOutput => new(DetectedAudioChannels, PickedAudioChannels, PlaysAnyAudioLayout, CanSwitchAudioTracks);

    public DisplayHint? Display => DisplayWidth > 0 && DisplayHeight > 0 ? new DisplayHint(DisplayWidth, DisplayHeight) : null;
}

public interface IStreamManager
{
    Task<StartedStream> StartSessionAsync(Guid mediaId, string deviceId, Guid userId, Guid? profileId, MediaAccessFilter access, double startPosition, Guid? videoTrackId = null, Guid? audioTrackId = null, Guid? subtitleTrackId = null, DeviceCapsDto? capabilities = null, Guid? mediaPartId = null, string? clientAddress = null);
    Task<StreamDecisionDto> PreviewDecisionAsync(Guid mediaId, string deviceId, Guid userId, Guid? profileId, MediaAccessFilter access, Guid? videoTrackId = null, Guid? audioTrackId = null, Guid? subtitleTrackId = null, DeviceCapsDto? capabilities = null, Guid? mediaPartId = null, string? clientAddress = null);
    Task<StartedStream> StartExtraSessionAsync(Guid extraId, string deviceId, Guid userId, Guid? profileId, double startPosition, DeviceCapsDto? capabilities = null, string? clientAddress = null);
    Task<StartedStream?> StartExtraPreviewAsync(Guid extraId, string deviceId, Guid userId, Guid? profileId, DeviceCapsDto? capabilities = null, string? clientAddress = null);
    Task<(List<HistorySessionDto> Data, int Total)> GetGroupedHistoryAsync(int page, int pageSize, string search, Guid? profileId = null, IReadOnlyCollection<Guid>? libraryIds = null, IReadOnlyCollection<HistoryDelivery>? deliveries = null, DateTime? since = null, int? offset = null);
    Task<RemovedHistoryVM> RemoveHistoryAsync(IReadOnlyCollection<Guid> sessionIds, HistoryOwner? owner = null);
    Task<bool> PingSessionAsync(Guid sessionId, Guid accountId, double currentPosition, double duration, bool isPaused);
    Task<List<NowPlayingSessionDto>> GetNowPlayingSessionsAsync();
    Task EndDeadSessionsAsync();
    Task StopSessionAsync(Guid sessionId);
    Task<string?> GetPlayableFilePathAsync(Guid sessionId);
    Task<SystemStatsVM> GetSystemStatsAsync(ISystemMetricRepository metricRepo, IAppStorageUsage storageUsage, IDatabaseMemoryReader databaseMemory, CancellationToken cancellationToken = default);
}

public class StreamManager : IStreamManager
{
    public const string PlayTokenScope = "play";
    public const string HlsTokenScope = "hls";
    public static readonly TimeSpan PlayTokenTtl = TimeSpan.FromHours(4);
    public static readonly TimeSpan HlsTokenTtl = TimeSpan.FromHours(4);
    public static readonly TimeSpan SweptSessionsComeBackWithin = HlsTokenTtl;
    public static readonly TimeSpan PingsCrossWithin = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan QuietSessionsEndAfter = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan ReadsSweepAtMostEvery = TimeSpan.FromSeconds(5);
    public const double PositionsMatchWithinSeconds = 1;
    public static readonly TimeSpan PingsArriveUnevenBy = TimeSpan.FromSeconds(5);
    public const double FastestPlaybackSpeed = 2;
    public const int UploadFloorKbps = 1_500;

    private readonly IStreamRepository _repository;
    private readonly IBestPathDecisionManager _decisionManager;
    private readonly ISystemSettingsRepository _settingsRepo;
    private readonly IStreamingTokenSigner _tokenSigner;
    private readonly IClientNotifier _notifier;
    private readonly ITranscodeService _transcodeService;
    private readonly StoragePathsOptions _storagePaths;
    private readonly IClientLocationResolver _locations;
    private readonly IMediaAnalyzerService _analyzer;
    private readonly IHardwareCapabilityService _hardware;
    private readonly IWatchlistManager _watchlist;
    private readonly IPartResolutionManager _resolutions;
    private readonly ILogger<StreamManager>? _logger;
    private readonly IPlaybackWebhooks? _playbackWebhooks;
    private readonly IPlaybackAnnouncementGate _announcements;
    private readonly PingsHeardAfterSilence _heardAfterSilence;
    private readonly TimeProvider _clock;

    public StreamManager(IStreamRepository repository, IBestPathDecisionManager decisionManager, ISystemSettingsRepository settingsRepo, IStreamingTokenSigner tokenSigner, IClientNotifier notifier, ITranscodeService transcodeService, IOptions<StoragePathsOptions> storagePaths, IClientLocationResolver locations, IMediaAnalyzerService analyzer, IHardwareCapabilityService hardware, IWatchlistManager watchlist, IPartResolutionManager resolutions, IPlaybackAnnouncementGate announcements, ILogger<StreamManager>? logger = null, IPlaybackWebhooks? playbackWebhooks = null, PingsHeardAfterSilence? heardAfterSilence = null, TimeProvider? clock = null)
    {
        _announcements = announcements;
        _heardAfterSilence = heardAfterSilence ?? new PingsHeardAfterSilence();
        _clock = clock ?? TimeProvider.System;
        _resolutions = resolutions;
        _logger = logger;
        _watchlist = watchlist;
        _hardware = hardware;
        _locations = locations;
        _analyzer = analyzer;
        _repository = repository;
        _decisionManager = decisionManager;
        _settingsRepo = settingsRepo;
        _tokenSigner = tokenSigner;
        _notifier = notifier;
        _transcodeService = transcodeService;
        _storagePaths = storagePaths.Value;
        _playbackWebhooks = playbackWebhooks;
    }

    public async Task<StartedStream> StartSessionAsync(Guid mediaId, string deviceId, Guid userId, Guid? profileId, MediaAccessFilter access, double startPosition, Guid? videoTrackId = null, Guid? audioTrackId = null, Guid? subtitleTrackId = null, DeviceCapsDto? capabilities = null, Guid? mediaPartId = null, string? clientAddress = null)
    {
        var (decision, mediaInfo, client, resolvedMediaId) = await ComputeDecisionAsync(mediaId, deviceId, profileId, access, videoTrackId, audioTrackId, subtitleTrackId, capabilities, mediaPartId, clientAddress);

        var (address, location) = await WhereFromAsync(client, clientAddress);

        var selectedPart = mediaInfo.Parts.FirstOrDefault(p => p.Id == decision.SelectedMediaPartId);
        var selectedVideo = selectedPart?.VideoTracks.FirstOrDefault(v => v.Id == decision.SelectedVideoTrackId);
        LogDecision(resolvedMediaId, client, capabilities, selectedPart, selectedVideo, decision);

        var session = new StreamSession
        {
            ClientDeviceId = client.Id,
            IpAddress = address,
            Location = location,
            MediaItemId = resolvedMediaId,
            UserId = userId,
            UserProfileId = profileId,
            Strategy = decision.Strategy.ToString(),
            VideoStrategy = decision.VideoStrategy,
            AudioStrategy = decision.AudioStrategy,
            SubtitleStrategy = decision.SubtitleStrategy,
            VideoCodec = decision.TargetVideoCodec,
            AudioCodec = decision.TargetAudioCodec,
            Container = decision.TargetContainer,
            Resolution = selectedPart?.Resolution,
            HdrType = selectedVideo?.HdrType,
            OutputResolution = decision.OutputResolution,
            OutputHdrType = decision.OutputHdrType,
            OutputWidth = decision.OutputWidth > 0 ? decision.OutputWidth : null,
            OutputHeight = decision.OutputHeight > 0 ? decision.OutputHeight : null,
            StartPosition = startPosition,
            CurrentPosition = startPosition,
            MediaPartId = decision.SelectedMediaPartId,
            VideoTrackId = decision.SelectedVideoTrackId,
            AudioTrackId = decision.SelectedAudioTrackId,
            SubtitleTrackId = decision.SelectedSubtitleTrackId,
            TargetAudioChannels = decision.TargetAudioChannels,
            IsSubtitleBurnIn = decision.RequiresSubtitleBurnIn,
            Quality = decision.Quality,
            BandwidthKbps = decision.BandwidthKbps,
            DecisionLog = decision.GetDecisionLogJson()
        };

        var createdSession = await _announcements.ForDeviceAndTitleAsync(client.Id, profileId, resolvedMediaId, async () =>
        {
            await EndAndAnnounceAsync(() => _repository.EndActiveSessionsForDeviceAsync(client.Id));
            var created = await _repository.CreateSessionAsync(session);
            if (_playbackWebhooks != null) await _playbackWebhooks.StartedAsync(created.Id);
            return created;
        });

        var playToken = _tokenSigner.Sign(PlayTokenScope, createdSession.Id.ToString(), PlayTokenTtl);
        return new StartedStream(createdSession, $"/api/streaming/play/{createdSession.Id}?t={playToken}", decision.SelectedAudioTrackPosition, decision.SelectedSubtitleTrackPosition, decision.Reasons);
    }

    // One line per play, so "no picture" and "audio drops" reports can be read from the log (StreamDecisionLog).
    private void LogDecision(Guid mediaId, ClientDevice client, DeviceCapsDto? capabilities, MediaPartStreamInfoDto? part, TrackStreamInfoDto? video, StreamDecisionDto decision)
    {
        if (_logger is null) return;
        var audio = part?.AudioTracks.FirstOrDefault(a => a.Id == decision.SelectedAudioTrackId);
        _logger.LogInformation("Stream decision for {MediaItemId}: {Decision}", mediaId, StreamDecisionLog.Describe(client, capabilities, part, video, audio, decision));
    }

    public async Task<StreamDecisionDto> PreviewDecisionAsync(Guid mediaId, string deviceId, Guid userId, Guid? profileId, MediaAccessFilter access, Guid? videoTrackId = null, Guid? audioTrackId = null, Guid? subtitleTrackId = null, DeviceCapsDto? capabilities = null, Guid? mediaPartId = null, string? clientAddress = null)
    {
        var (decision, _, _, _) = await ComputeDecisionAsync(mediaId, deviceId, profileId, access, videoTrackId, audioTrackId, subtitleTrackId, capabilities, mediaPartId, clientAddress);
        return decision;
    }

    private async Task<(StreamDecisionDto Decision, MediaStreamInfoDto MediaInfo, ClientDevice Client, Guid MediaId)> ComputeDecisionAsync(Guid mediaId, string deviceId, Guid? profileId, MediaAccessFilter access, Guid? videoTrackId, Guid? audioTrackId, Guid? subtitleTrackId, DeviceCapsDto? capabilities, Guid? mediaPartId, string? clientAddress)
    {
        mediaId = await _repository.ResolvePlayableMediaIdAsync(mediaId, profileId);
        if (access.LimitsAnyTitle() && !await _repository.IsOpenableAsync(mediaId, access))
        {
            throw new InvalidOperationException("Media not found or has no parts.");
        }

        var mediaInfo = await _repository.GetMediaStreamInfoAsync(mediaId);
        if (mediaInfo == null || !mediaInfo.Parts.Any()) throw new InvalidOperationException("Media not found or has no parts.");
        await FillVideoGeometryAsync(mediaInfo, namesParts: true);
        MatroskaTrackOrder.Mark(mediaInfo);

        var client = await _repository.GetClientDeviceAsync(deviceId);
        if (client == null) throw new InvalidOperationException("Unknown Device.");

        var remembered = profileId.HasValue
            ? await _repository.GetRememberedChoiceAsync(profileId.Value, deviceId, await _repository.ResolveTitleIdAsync(mediaId))
            : null;
        var preferences = profileId.HasValue ? await _repository.GetTrackPreferencesAsync(profileId.Value) : null;

        var settings = await _settingsRepo.GetSettingsAsync();

        if (capabilities != null)
        {
            client.SupportedVideoCodecs = capabilities.VideoCodecs?.ToList() ?? new List<string>();
            client.SupportedAudioCodecs = capabilities.AudioCodecs?.ToList() ?? new List<string>();
            client.SupportedContainers = capabilities.Containers?.ToList() ?? new List<string>();
            client.MaxAudioChannels = capabilities.MaxAudioChannels;
            client.SupportedHdrFormats = capabilities.SupportedHdrFormats?.ToList();
            client.DolbyVisionProfiles = capabilities.DolbyVisionProfiles?.ToList();
            client.MaxVideoBitDepth = capabilities.MaxVideoBitDepth;
            client.RendersImageSubtitles = capabilities.RendersImageSubtitles;
        }

        var (maxAllowedBandwidthKbps, bandwidthLimitSource) = await BandwidthLimitAsync(client, deviceId, clientAddress, capabilities, settings);

        var decision = await _decisionManager.DetermineBestPathAsync(client, mediaInfo, maxAllowedBandwidthKbps, bandwidthLimitSource, videoTrackId, audioTrackId, subtitleTrackId, capabilities?.RequestedMaxResolution ?? 0, mediaPartId, capabilities?.AudioOutput, capabilities?.HlsVideoCodecs, remembered, preferences, capabilities?.RequestedMaxWidth ?? 0, capabilities?.Display, await GpuEncodesHdrAsync(settings), capabilities?.HlsDolbyVision ?? false, capabilities?.HlsAudioCodecs, await ConvertsDolbyVisionProfile7Async(settings));

        return (decision, mediaInfo, client, mediaId);
    }

    private async Task<(int Kbps, string Source)> BandwidthLimitAsync(ClientDevice client, string deviceId, string? clientAddress, DeviceCapsDto? capabilities, ServerSetting settings)
    {
        int maxAllowedBandwidthKbps = 0;
        string bandwidthLimitSource = "None";

        if (!IsLocalIp(AddressOf(client, clientAddress)))
        {
            int uploadLimitKbps = settings.InternetUploadSpeedMbps * 1000;
            int remoteLimitKbps = settings.MaxRemoteStreamBitrateMbps * 1000;

            int currentRemoteBandwidthKbps = 0;
            if (uploadLimitKbps > 0)
            {
                await EndDeadSessionsAsync();
                var cutoffTime = DateTime.UtcNow.AddMinutes(-1);
                var activeSessions = await _repository.GetNowPlayingSessionsAsync(cutoffTime);

                currentRemoteBandwidthKbps = activeSessions
                    .Where(s => !IsLocalIp(s.IpAddress) && s.DeviceId != deviceId)
                    .Sum(s => s.BandwidthKbps);
            }

            int remainingUploadKbps = uploadLimitKbps > 0
                ? Math.Max(Math.Min(UploadFloorKbps, uploadLimitKbps), uploadLimitKbps - currentRemoteBandwidthKbps)
                : 0;

            if (remoteLimitKbps > 0)
            {
                maxAllowedBandwidthKbps = remoteLimitKbps;
                bandwidthLimitSource = "Server Limit";
            }
            else if (uploadLimitKbps > 0)
            {
                maxAllowedBandwidthKbps = remainingUploadKbps;
                bandwidthLimitSource = "Server Upload Limit";
            }

            if (uploadLimitKbps > 0 && maxAllowedBandwidthKbps > remainingUploadKbps)
            {
                maxAllowedBandwidthKbps = remainingUploadKbps;
                bandwidthLimitSource = "Server Upload Limit";
            }
        }

        if (capabilities != null && capabilities.RequestedClientBitrateKbps > 0)
        {
            if (maxAllowedBandwidthKbps == 0 || capabilities.RequestedClientBitrateKbps < maxAllowedBandwidthKbps)
            {
                maxAllowedBandwidthKbps = capabilities.RequestedClientBitrateKbps;
                bandwidthLimitSource = "Client Limit";
            }
        }

        int connectionKbps = ConnectionLimit.For(capabilities?.MeasuredBandwidthKbps ?? 0, settings.StreamingProfile);
        if (connectionKbps > 0 && (maxAllowedBandwidthKbps == 0 || connectionKbps < maxAllowedBandwidthKbps))
        {
            maxAllowedBandwidthKbps = connectionKbps;
            bandwidthLimitSource = ConnectionLimit.Source;
        }

        return (maxAllowedBandwidthKbps, bandwidthLimitSource);
    }

    private static async Task<bool> ConvertsDolbyVisionProfile7Async(ServerSetting settings) =>
        settings.ConvertDolbyVisionProfile7 && await ProfileSevenConversion.ToolRunsAsync();

    private async Task<bool> GpuEncodesHdrAsync(ServerSetting settings)
    {
        if (!settings.UseHardwareAcceleration || !settings.UseHardwareEncoding || !settings.PreserveHdrInTranscodes) return false;
        var accelerator = await _hardware.ResolveAsync(settings.HardwareAccelerationType, settings.HardwareTranscodingDevice);
        return accelerator?.EncodesHdr == true;
    }

    private async Task FillVideoGeometryAsync(MediaStreamInfoDto media, bool namesParts)
    {
        var updates = new List<VideoTrackGeometry>();
        var measured = new List<MediaPartStreamInfoDto>();
        foreach (var part in media.Parts.Where(VideoTrackGeometryFill.IsMissing))
        {
            var facts = await _analyzer.ReadVideoStreamsAsync(part.FilePath);
            var filled = VideoTrackGeometryFill.Apply(part, facts);
            updates.AddRange(filled);
            if (filled.Any(track => track.Width is > 0 && track.Height is > 0)) measured.Add(part);
        }
        if (updates.Count > 0) await _repository.SaveVideoTrackGeometryAsync(updates);
        if (!namesParts || measured.Count == 0) return;

        var named = await _resolutions.FillInMissingAsync(measured.Select(part => part.Id).ToList());
        foreach (var part in measured)
        {
            if (named.Labelled.TryGetValue(part.Id, out var resolution)) part.Resolution = resolution;
        }
    }

    public async Task<StartedStream> StartExtraSessionAsync(Guid extraId, string deviceId, Guid userId, Guid? profileId, double startPosition, DeviceCapsDto? capabilities = null, string? clientAddress = null) =>
        await StartExtraAsync(extraId, deviceId, userId, profileId, startPosition, capabilities, clientAddress, preview: false)
        ?? throw new InvalidOperationException("The extra could not be started.");

    public Task<StartedStream?> StartExtraPreviewAsync(Guid extraId, string deviceId, Guid userId, Guid? profileId, DeviceCapsDto? capabilities = null, string? clientAddress = null) =>
        StartExtraAsync(extraId, deviceId, userId, profileId, 0, capabilities, clientAddress, preview: true);

    private async Task<StartedStream?> StartExtraAsync(Guid extraId, string deviceId, Guid userId, Guid? profileId, double startPosition, DeviceCapsDto? capabilities, string? clientAddress, bool preview)
    {
        var extra = await _repository.GetMediaExtraAsync(extraId);
        if (extra == null) throw new InvalidOperationException("Extra not found.");

        var streamInfo = await _repository.GetExtraStreamInfoAsync(extraId);
        if (streamInfo == null || !streamInfo.Parts.Any()) throw new InvalidOperationException("Extra has not been analyzed yet.");
        streamInfo.Parts = streamInfo.Parts.Where(part => File.Exists(part.FilePath)).ToList();
        if (streamInfo.Parts.Count == 0) throw new InvalidOperationException("Extra not found.");
        await FillVideoGeometryAsync(streamInfo, namesParts: false);
        MatroskaTrackOrder.Mark(streamInfo);

        var client = await _repository.GetClientDeviceAsync(deviceId);
        if (client == null) throw new InvalidOperationException("Unknown Device.");

        if (capabilities != null)
        {
            client.SupportedVideoCodecs = capabilities.VideoCodecs?.ToList() ?? new List<string>();
            client.SupportedAudioCodecs = capabilities.AudioCodecs?.ToList() ?? new List<string>();
            client.SupportedContainers = capabilities.Containers?.ToList() ?? new List<string>();
            client.MaxAudioChannels = capabilities.MaxAudioChannels;
            client.SupportedHdrFormats = capabilities.SupportedHdrFormats?.ToList();
            client.DolbyVisionProfiles = capabilities.DolbyVisionProfiles?.ToList();
            client.MaxVideoBitDepth = capabilities.MaxVideoBitDepth;
            client.RendersImageSubtitles = capabilities.RendersImageSubtitles;
        }

        if (!preview) await EndDeviceSessionsAsync(client.Id);

        var preferences = profileId.HasValue ? await _repository.GetTrackPreferencesAsync(profileId.Value) : null;
        var settings = await _settingsRepo.GetSettingsAsync();
        var (maxAllowedBandwidthKbps, bandwidthLimitSource) = await BandwidthLimitAsync(client, deviceId, clientAddress, capabilities, settings);
        var decision = await _decisionManager.DetermineBestPathAsync(client, streamInfo, maxAllowedBandwidthKbps, bandwidthLimitSource, null, null, null, capabilities?.RequestedMaxResolution ?? 0, audioOutput: capabilities?.AudioOutput, hlsVideoCodecs: capabilities?.HlsVideoCodecs, preferences: preferences, requestedMaxWidth: capabilities?.RequestedMaxWidth ?? 0, display: capabilities?.Display, gpuEncodesHdr: await GpuEncodesHdrAsync(settings), hlsDolbyVision: capabilities?.HlsDolbyVision ?? false, hlsAudioCodecs: capabilities?.HlsAudioCodecs, convertsDolbyVisionProfile7: await ConvertsDolbyVisionProfile7Async(settings));
        if (preview)
        {
            if (decision.Strategy == StreamStrategy.Transcode) return null;
            await _repository.EndActiveExtraSessionsForDeviceAsync(client.Id);
        }
        var (address, location) = await WhereFromAsync(client, clientAddress);

        var selectedPart = streamInfo.Parts.FirstOrDefault(p => p.Id == decision.SelectedMediaPartId);
        var selectedVideo = selectedPart?.VideoTracks.FirstOrDefault(v => v.Id == decision.SelectedVideoTrackId);

        var session = new StreamSession
        {
            ClientDeviceId = client.Id,
            IpAddress = address,
            Location = location,
            MediaItemId = extra.MediaItemId,
            ExtraId = extra.Id,
            UserId = userId,
            UserProfileId = profileId,
            Strategy = decision.Strategy.ToString(),
            VideoStrategy = decision.VideoStrategy,
            AudioStrategy = decision.AudioStrategy,
            SubtitleStrategy = decision.SubtitleStrategy,
            VideoCodec = decision.TargetVideoCodec,
            AudioCodec = decision.TargetAudioCodec,
            Container = decision.TargetContainer,
            Resolution = selectedPart?.Resolution,
            HdrType = selectedVideo?.HdrType,
            OutputResolution = decision.OutputResolution,
            OutputHdrType = decision.OutputHdrType,
            OutputWidth = decision.OutputWidth > 0 ? decision.OutputWidth : null,
            OutputHeight = decision.OutputHeight > 0 ? decision.OutputHeight : null,
            StartPosition = startPosition,
            CurrentPosition = startPosition,
            MediaPartId = decision.SelectedMediaPartId,
            VideoTrackId = decision.SelectedVideoTrackId,
            AudioTrackId = decision.SelectedAudioTrackId,
            SubtitleTrackId = decision.SelectedSubtitleTrackId,
            TargetAudioChannels = decision.TargetAudioChannels,
            IsSubtitleBurnIn = decision.RequiresSubtitleBurnIn,
            Quality = decision.Quality,
            BandwidthKbps = decision.BandwidthKbps,
            DecisionLog = decision.GetDecisionLogJson()
        };

        var createdSession = await _repository.CreateSessionAsync(session);
        var playToken = _tokenSigner.Sign(PlayTokenScope, createdSession.Id.ToString(), PlayTokenTtl);
        return new StartedStream(createdSession, $"/api/streaming/play/{createdSession.Id}?t={playToken}", decision.SelectedAudioTrackPosition, decision.SelectedSubtitleTrackPosition, decision.Reasons);
    }

    public async Task<(List<HistorySessionDto> Data, int Total)> GetGroupedHistoryAsync(int page, int pageSize, string search, Guid? profileId = null, IReadOnlyCollection<Guid>? libraryIds = null, IReadOnlyCollection<HistoryDelivery>? deliveries = null, DateTime? since = null, int? offset = null)
    {
        var settings = await _settingsRepo.GetSettingsAsync();
        var query = new StreamHistoryQuery(
            Math.Max(1, page),
            Math.Clamp(pageSize, 1, 200),
            search,
            profileId,
            ScheduleClock.Resolve(settings.ScheduleTimeZone),
            libraryIds ?? [],
            deliveries ?? [],
            since,
            offset);
        return await _repository.GetGroupedHistoryAsync(query);
    }

    public async Task<RemovedHistoryVM> RemoveHistoryAsync(IReadOnlyCollection<Guid> sessionIds, HistoryOwner? owner = null)
    {
        await EndDeadSessionsAsync();
        return await _repository.RemoveHistoryAsync(sessionIds, owner);
    }

    public async Task<bool> PingSessionAsync(Guid sessionId, Guid accountId, double currentPosition, double duration, bool isPaused)
    {
        var session = await _repository.GetSessionAsync(sessionId);
        if (session == null || session.UserId != accountId) return false;

        var ping = new StreamPing(sessionId, currentPosition, isPaused, _clock.GetUtcNow().UtcDateTime);
        var pause = MayStartAPause(session, ping) ? _playbackWebhooks?.HoldPause(sessionId) : null;
        HeardPing heard;
        try
        {
            heard = await RecordPingAsync(session, ping, pause, duration);
        }
        catch
        {
            if (pause != null) _playbackWebhooks?.DropPause(pause);
            throw;
        }
        await AnnouncePingAsync(session, ping, heard.Outcome, pause);
        if (heard.Outcome == PingOutcome.Ignored) return true;

        _transcodeService.TouchSession(session.ExtraId ?? session.MediaItemId);
        if (!heard.ProgressSaved) await SaveProgressAsync(session, ping, duration);
        return true;
    }

    public static bool PlaysOn(bool isPaused, double lastPosition, double position) =>
        !isPaused && Moved(lastPosition, position);

    private static bool Moved(double lastPosition, double position) =>
        Math.Abs(position - lastPosition) >= PositionsMatchWithinSeconds;

    public static bool PlaysOnFrom(StreamPing heard, StreamPing ping)
    {
        var elapsed = ping.At - heard.At;
        var moved = ping.Position - heard.Position;
        return !heard.IsPaused
            && !ping.IsPaused
            && elapsed > TimeSpan.Zero
            && elapsed <= QuietSessionsEndAfter
            && moved >= PositionsMatchWithinSeconds
            && moved <= (elapsed * FastestPlaybackSpeed + PingsArriveUnevenBy).TotalSeconds;
    }

    public static PingMovement MovementOf(StreamSession session, StreamPing ping) =>
        PlaysOn(ping.IsPaused, session.CurrentPosition, ping.Position) ? PingMovement.Played
        : Moved(session.CurrentPosition, ping.Position) ? PingMovement.Moved
        : PingMovement.Unmoved;

    private async Task SaveProgressAsync(StreamSession session, StreamPing ping, double duration, bool playedOnSinceHeard = false)
    {
        var playsAnExtra = session.ExtraId.HasValue;
        if (playsAnExtra || !session.UserProfileId.HasValue) return;

        var heardAfterSilence = session.EndedAt.HasValue || session.LastPingAt < ping.At - QuietSessionsEndAfter;
        var keepsHandChangesAfter = heardAfterSilence && session.LastPingAt < ping.At ? session.LastPingAt : ping.At;
        var movement = !heardAfterSilence ? MovementOf(session, ping)
            : playedOnSinceHeard ? PingMovement.Played
            : PingMovement.Unmoved;
        var becamePlayed = await _repository.UpdateUserMediaStateAsync(session.UserProfileId.Value, session.MediaItemId, ping.Position, duration, ping.At, keepsHandChangesAfter, !heardAfterSilence, movement, session.LastPingAt);
        if (becamePlayed && _playbackWebhooks != null) await _playbackWebhooks.WatchedAsync(session.Id);

        var finishedByThisPing = !WatchStateTransition.IsComplete(session.CurrentPosition, duration) && WatchStateTransition.IsComplete(ping.Position, duration);
        if (finishedByThisPing)
        {
            await _watchlist.RemoveIfFinishedAsync(session.UserProfileId.Value, session.MediaItemId);
        }
    }

    private enum PingOutcome
    {
        Ignored,
        Recorded,
        Paused,
        Resumed,
        Revived
    }

    private readonly record struct HeardPing(PingOutcome Outcome, bool ProgressSaved = false);

    private static bool MayStartAPause(StreamSession session, StreamPing ping) =>
        ping.IsPaused && !session.ExtraId.HasValue && (session.EndedAt.HasValue || !session.IsPaused);

    private async Task<HeardPing> RecordPingAsync(StreamSession session, StreamPing ping, HeldPause? pause, double duration)
    {
        if (session.EndedAt == null && await _repository.RecordPingAsync(ping) is { } recorded) return new HeardPing(Outcome(recorded, ping));
        if (session.ExtraId.HasValue) return new HeardPing(PingOutcome.Ignored);
        if (await RecordAfterSilenceAsync(session, ping, pause, duration) is { } afterSilence) return new HeardPing(afterSilence, ProgressSaved: true);
        return new HeardPing(await _repository.RecordPingAsync(ping) is { } late ? Outcome(late, ping) : PingOutcome.Ignored);
    }

    private Task<PingOutcome?> RecordAfterSilenceAsync(StreamSession session, StreamPing ping, HeldPause? pause, double duration) => _announcements.ForDeviceAndTitleAsync(session.ClientDeviceId, session.UserProfileId, session.MediaItemId, async () =>
    {
        var playedOnSince = _heardAfterSilence.LastFor(ping.SessionId) is { } before && PlaysOnFrom(before, ping) ? before.At : (DateTime?)null;
        var outcome = await HearAfterSilenceAsync(ping, pause, playedOnSince);
        if (outcome is { } heard && heard != PingOutcome.Ignored) await SaveProgressAsync(session, ping, duration, playedOnSince.HasValue);
        return outcome;
    });

    private async Task<PingOutcome?> HearAfterSilenceAsync(StreamPing ping, HeldPause? pause, DateTime? playedOnSince)
    {
        var afterSilence = await _repository.RecordPingAfterSilenceAsync(ping, playedOnSince);
        if (!ping.IsPaused && afterSilence is AfterSilence.Ended or AfterSilence.Held) _heardAfterSilence.Remember(ping);
        else if (afterSilence != null) _heardAfterSilence.Forget(ping.SessionId);

        switch (afterSilence)
        {
            case AfterSilence.Revived:
                if (_playbackWebhooks == null) return PingOutcome.Revived;
                var revivedAt = _clock.GetUtcNow().UtcDateTime;
                await _playbackWebhooks.StartedAsync(ping.SessionId, revivedAt: revivedAt);
                if (ping.IsPaused) await _playbackWebhooks.PauseChangedAsync(ping.SessionId, true, pause, revivedAt);
                return PingOutcome.Revived;
            case AfterSilence.Ended:
                if (_playbackWebhooks != null) await _playbackWebhooks.StoppedAsync([ping.SessionId]);
                return PingOutcome.Ignored;
            case AfterSilence.Held:
                return PingOutcome.Ignored;
            case AfterSilence.WasPlaying:
                return Outcome(new RecordedPing(WasPaused: false), ping);
            case AfterSilence.WasPaused:
                return Outcome(new RecordedPing(WasPaused: true), ping);
            default:
                return null;
        }
    }

    private static PingOutcome Outcome(RecordedPing recorded, StreamPing ping) =>
        recorded.Outdated ? PingOutcome.Ignored
        : recorded.WasPaused == ping.IsPaused ? PingOutcome.Recorded
        : ping.IsPaused ? PingOutcome.Paused
        : PingOutcome.Resumed;

    private async Task AnnouncePingAsync(StreamSession session, StreamPing ping, PingOutcome outcome, HeldPause? pause)
    {
        if (_playbackWebhooks == null || session.ExtraId.HasValue) return;

        switch (outcome)
        {
            case PingOutcome.Revived:
                return;
            case PingOutcome.Paused:
                await _playbackWebhooks.PauseChangedAsync(session.Id, true, pause, ping.At);
                return;
            case PingOutcome.Resumed:
                await _playbackWebhooks.PauseChangedAsync(session.Id, false, at: ping.At);
                break;
        }
        if (pause != null) _playbackWebhooks.DropPause(pause);
    }

    private Task EndDeviceSessionsAsync(Guid clientDeviceId) =>
        _announcements.ForDeviceAsync(clientDeviceId, () => EndAndAnnounceAsync(() => _repository.EndActiveSessionsForDeviceAsync(clientDeviceId)));

    public Task EndDeadSessionsAsync() => _announcements.SweepEveryDeviceAsync(() => EndAndAnnounceAsync(_repository.EndDeadSessionsAsync));

    private async Task<List<Guid>> EndAndAnnounceAsync(Func<Task<List<Guid>>> end)
    {
        var ended = await end();
        if (_playbackWebhooks != null && ended is { Count: > 0 }) await _playbackWebhooks.StoppedAsync(ended);
        return ended;
    }

    public async Task<List<NowPlayingSessionDto>> GetNowPlayingSessionsAsync()
    {
        await _announcements.ForEveryDeviceUnlessRanWithinAsync(ReadsSweepAtMostEvery, () => EndAndAnnounceAsync(_repository.EndDeadSessionsAsync));
        var cutoffTime = DateTime.UtcNow.AddMinutes(-1);
        var sessions = await _repository.GetNowPlayingSessionsAsync(cutoffTime);
        return sessions.Where(s => !s.IsExtra).ToList();
    }

    public async Task StopSessionAsync(Guid sessionId)
    {
        var session = await _repository.GetSessionAsync(sessionId);
        if (session?.ExtraId != null)
        {
            await _repository.DeleteSessionAsync(session.Id);
        }
        else if (session != null)
        {
            await _announcements.ForDeviceAsync(session.ClientDeviceId, () => EndAndAnnounceAsync(async () => await _repository.StopVideoSessionAsync(session.Id) ? [session.Id] : []));

            if (session.UserProfileId.HasValue)
            {
                await _notifier.NotifyUserMediaStateUpdatedAsync(session.UserProfileId.Value);
            }
        }
    }

    public static string ResolveTempDirectory(ServerSetting settings) =>
        TranscodeFolder.Resolve(settings.TranscoderTempDirectory);

    public async Task<string?> GetPlayableFilePathAsync(Guid sessionId)
    {
        var part = await _repository.GetMediaPartForSessionAsync(sessionId);
        if (part == null || !File.Exists(part.FilePath)) return null;

        return part.FilePath;
    }

    // The one rule every part of the server uses, so streaming can't disagree
    // with the device list about who is at home.
    private static bool IsLocalIp(string ipAddress) => ClientAddress.IsLocal(ipAddress);

    private static string AddressOf(ClientDevice client, string? clientAddress) =>
        string.IsNullOrWhiteSpace(clientAddress) ? client.LastIpAddress : clientAddress;

    private async Task<(string? Address, string? Location)> WhereFromAsync(ClientDevice client, string? clientAddress)
    {
        var address = AddressOf(client, clientAddress);
        if (string.IsNullOrWhiteSpace(address)) return (null, null);

        var location = address == client.LastIpAddress && !ClientAddress.NeedsLookup(client.Location)
            ? client.Location
            : await _locations.ResolveAsync(address);
        return (address, location);
    }

    public async Task<SystemStatsVM> GetSystemStatsAsync(ISystemMetricRepository metricRepo, IAppStorageUsage storageUsage, IDatabaseMemoryReader databaseMemory, CancellationToken cancellationToken = default)
    {
        var latestMetric = await metricRepo.GetLatestMetricAsync();

        var cpu = latestMetric?.CpuUsagePercentage ?? 0.0;
        var server = ServerMemory.Read();
        var database = await databaseMemory.ReadAsync(cancellationToken);
        var ramGb = server.Bytes / (1024.0 * 1024.0 * 1024.0);

        long diskTotal = 0;
        long diskFree = 0;
        try
        {
            var dataDrive = ResolveDataDrive();
            if (dataDrive?.IsReady == true)
            {
                diskTotal = dataDrive.TotalSize;
                diskFree = dataDrive.AvailableFreeSpace;
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "Could not read the size of the data drive.");
        }

        var storage = storageUsage.LatestAndRefreshIfStale();
        return new SystemStatsVM
        {
            CpuUsagePercentage = Math.Round(cpu, 1),
            RamUsageGb = Math.Round(ramGb, 2),
            ServerMemoryBytes = server.Bytes,
            ServerMemorySource = server.Source,
            DatabaseMemoryBytes = database?.Bytes,
            DatabaseMemorySource = database?.Source,
            TotalMemoryBytes = ServerMemory.Total(),
            DiskTotalBytes = diskTotal,
            DiskFreeBytes = diskFree,
            AppStorageBytes = storage?.ApplicationBytes,
            DatabaseBytes = storage?.DatabaseBytes,
            AppStorageMeasuredAt = storage?.MeasuredAt,
        };
    }

    private DriveInfo? ResolveDataDrive()
    {
        var candidates = new[]
        {
            _storagePaths.Metadata,
            _storagePaths.CustomArtwork,
            _storagePaths.Backups,
            _storagePaths.VideoThumbnails,
            _storagePaths.UserImages,
        };

        var target = candidates.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && Directory.Exists(p))
            ?? StorageRoots.DataFolder(_storagePaths);
        target = Path.GetFullPath(target);

        DriveInfo? best = null;
        var bestLen = -1;
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady) continue;
                var mount = drive.RootDirectory.FullName;
                if (!PathIsUnder(target, mount)) continue;
                if (mount.Length > bestLen)
                {
                    best = drive;
                    bestLen = mount.Length;
                }
            }
            catch
            {
            }
        }

        return best;
    }

    private static bool PathIsUnder(string path, string mount)
    {
        if (mount == "/" || mount.Length == 0) return true;
        var normalized = mount.TrimEnd('/', '\\');
        if (normalized.Length == 0) return true;
        return string.Equals(path, normalized, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(normalized + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(normalized + "/", StringComparison.OrdinalIgnoreCase);
    }
}
