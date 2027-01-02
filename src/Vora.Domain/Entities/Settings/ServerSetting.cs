using Vora.Domain.Enums;

namespace Vora.Domain.Entities.Settings;

public class ServerSetting
{
    public string Id { get; set; } = "GLOBAL_SETTINGS";
    public string ServerName { get; set; } = "Vora Server";
    public Guid ServerId { get; set; } = Guid.NewGuid();
    public bool LanDiscoveryEnabled { get; set; } = true;

    public bool AutomaticUpdatesEnabled { get; set; }
    public TimeSpan AutomaticUpdateWindowStart { get; set; } = new(3, 0, 0);
    public TimeSpan AutomaticUpdateWindowEnd { get; set; } = new(5, 0, 0);

    public SetupGuideStatus SetupGuideStatus { get; set; } = SetupGuideStatus.NotStarted;
    public string? SetupGuideStep { get; set; }
    public SetupGuideContent SetupGuideContent { get; set; } = SetupGuideContent.MoviesAndShows | SetupGuideContent.Music;

    public const RequestApprovalMode DefaultRequestApprovalMode = RequestApprovalMode.Manual;
    public RequestApprovalMode RequestApprovalMode { get; set; } = DefaultRequestApprovalMode;
    public string? RequestApprovalRules { get; set; }

    public RegistrationMode RegistrationMode { get; set; } = RegistrationMode.SecretWord;

    public bool PasswordSignInEnabled { get; set; } = true;
    public string? PublicBaseUrl { get; set; }

    // The server's own time zone: whole days, and every scheduled time without a
    // zone of its own, are read against it. An
    // IANA id ("America/Chicago"). Empty means the container's own clock, which
    // is UTC unless a TZ environment variable says otherwise — so a server left
    // at the default ran "02:00" at 02:00 UTC while the admin who typed it
    // meant their own 2am.
    public string ScheduleTimeZone { get; set; } = string.Empty;

    // The IANA zone each daily time was set in, by the schedule's name. One that isn't here is in the server's.
    public Dictionary<string, string> TimeZonesBySchedule { get; set; } = new();

    public bool EnableNightlyScan { get; set; }
    public TimeSpan NightlyScanTime { get; set; } = new(2, 0, 0);

    public List<string> ScanIgnoredFolders { get; set; } = new() { ".recycle" };

    public DetectionTrigger RunDetections { get; set; } = DetectionTrigger.Never;
    public TimeSpan DetectionScheduleTime { get; set; } = new(3, 0, 0);

    public TimeSpan OnlineMarkersSyncTime { get; set; } = new(3, 0, 0);
    public int OnlineMarkersRefreshDays { get; set; } = 30;

    public int SilenceThresholdOffsetDb { get; set; } = -12;
    public double SilenceMinDurationMovieSec { get; set; } = 1.5;
    public double SilenceMinDurationEpisodeSec { get; set; } = 1.0;
    public double BlackFrameMinDurationSec { get; set; } = 0.5;
    public int EpisodeIntroClusterToleranceSec { get; set; } = 5;
    public int EpisodeIntroClusterMinAgreementPct { get; set; } = 70;

    // How many media items an Analyze run processes in parallel. Each item is a
    // full-file FFmpeg decode, so this trades CPU/GPU load for throughput.
    public int AnalyzeConcurrency { get; set; } = 2;

    // Whether analysis decodes on the GPU. Only takes effect when the global
    // UseHardwareAcceleration is on; turn it off to keep analysis on the CPU and
    // leave the GPU free for playback transcoding or other apps.
    public bool AnalyzeUseHardwareDecode { get; set; } = true;

    // When thumbnail generation runs automatically. Mirrors RunDetections for
    // analysis: Never (default) leaves it to a manual Regenerate, OnSchedule runs
    // the nightly pass, OnAddition generates right after a scan adds files.
    public DetectionTrigger VideoThumbnailGeneration { get; set; } = DetectionTrigger.Never;

    public TimeSpan VideoThumbnailScheduleTime { get; set; } = new(4, 0, 0);
    public int VideoThumbnailIntervalSeconds { get; set; } = 10;
    public int VideoThumbnailWidth { get; set; } = 160;
    public int VideoThumbnailHeight { get; set; } = 90;
    public int VideoThumbnailJpegQuality { get; set; } = 9;
    public int VideoThumbnailSpriteColumns { get; set; } = 10;

    // How many media items thumbnail generation processes in parallel.
    public int VideoThumbnailConcurrency { get; set; } = 2;

    // Whether thumbnail generation decodes on the GPU. Only takes effect when the
    // global UseHardwareAcceleration is on; turn it off to keep the sprite pass on
    // the CPU and leave the GPU free for playback transcoding or other apps.
    public bool VideoThumbnailUseHardwareDecode { get; set; } = true;

    // Whether a scan pre-extracts text subtitle tracks to cached WebVTT so the
    // on-demand subtitle endpoint is a file read rather than an FFmpeg run.
    // Independent of thumbnail generation: either can be on with the other off.
    public bool PreExtractSubtitlesOnScan { get; set; } = true;

    public TimeSpan IptvSyncTime { get; set; } = new(4, 0, 0);
    public TimeSpan IptvHealthCheckTime { get; set; } = new(4, 30, 0);

    public string FolderWatcherProviderId { get; set; } = "polling_watcher";
    public int FolderWatcherPollingInterval { get; set; } = 30;
    public string LocalMediaScannerProviderId { get; set; } = "Vora_scanner";

    // Which ISubtitleSearchProvider serves Find Subtitles. Empty means "whichever
    // installed provider is configured", so a fresh server works as soon as an
    // admin fills in a key, without also having to pick the plugin.
    public string SubtitleSearchProviderId { get; set; } = string.Empty;

    public bool EnableTrashAutoPurge { get; set; } = true;
    public int MissingMediaRetentionDays { get; set; } = 30;

    public bool ResolveMovieTvdbIds { get; set; } = true;

    public string MetadataLanguage { get; set; } = "eng";

    // When a title's own audio is in a language other than MetadataLanguage,
    // start it with subtitles in the server's language rather than with none.
    // Off by default: it changes what a viewer sees without them asking for it,
    // and on a library that is all one language it would never fire anyway.
    public bool AutoEnableSubtitlesForForeignAudio { get; set; }

    public bool EnableRemoteAccess { get; set; } = true;
    public bool ManuallySpecifyPublicPort { get; set; }
    public int PublicPort { get; set; } = 32080;
    // When set (a reverse proxy / tunnel domain like https://vora.example.com),
    // remote access is considered handled by the user: UPnP is skipped and status
    // is decided by whether that URL is actually reachable.
    public string? RemoteAccessExternalUrl { get; set; }

    public int InternetUploadSpeedMbps { get; set; } = 1000;
    public int MaxRemoteStreamBitrateMbps { get; set; }

    public StreamingProfile StreamingProfile { get; set; } = StreamingProfile.DirectStreamPreference;

    public bool DisableVideoTranscoding { get; set; }
    public bool UseHardwareAcceleration { get; set; } = true;
    public bool UseHardwareEncoding { get; set; } = true;
    public HardwareAccelerationType HardwareAccelerationType { get; set; } = HardwareAccelerationType.Auto;
    public string HardwareTranscodingDevice { get; set; } = "Auto";

    public int TranscodeQuality { get; set; }
    public int BackgroundX264Preset { get; set; } = 2;
    public int EnableHevcEncoding { get; set; } = 1;
    public bool EnableHevcOptimization { get; set; } = true;
    public bool EnableHdrToneMapping { get; set; } = true;
    public string TonemappingAlgorithm { get; set; } = "hable";
    public bool PreserveHdrInTranscodes { get; set; } = true;
    public bool ConvertDolbyVisionProfile7 { get; set; } = true;

    // HDR tonemap quality / downscale resolution mode.
    //
    // Both default to "Auto", which means the FFmpeg layer picks based
    // on detected host environment at startup:
    //   - WSL2/Docker Desktop on Windows: Vulkan + OpenCL aren't
    //     exposed through to the container, so GPU HDR tonemap is
    //     impossible. Auto → Fast tonemap + downscale 4K HDR sources
    //     to 1080p on the GPU before tonemap so the CPU work stays
    //     real-time.
    //   - Native Linux / Unraid: GPU HDR tonemap is available (and
    //     will become first-class once we move to jellyfin-ffmpeg per
    //     task #242). Auto → Quality tonemap, no automatic downscale.
    //
    // Users can lock either to a specific value via the admin UI:
    //   HdrTonemapQuality: Auto | Quality | Fast | Off
    //     Quality = full zscale + hable chain (most accurate, slow on CPU)
    //     Fast    = single-pass colorspace conversion (washes HDR
    //               highlights but real-time on CPU at 4K)
    //     Off     = bit-depth reduction only, no colorspace conversion
    //               (HDR values interpreted as SDR, looks wrong but
    //               very fast)
    //   HdrTranscodeDownscale: Auto | Always | Never
    //     Always = downscale 4K HDR sources to 1080p before tonemap
    //               regardless of the user's quality pick
    //     Never  = preserve source resolution end-to-end
    public string HdrTonemapQuality { get; set; } = "Auto";
    public string HdrTranscodeDownscale { get; set; } = "Auto";

    public string TranscoderTempDirectory { get; set; } = "/transcode";
    public int TranscoderThrottleBuffer { get; set; } = 60;

    public int MaxGpuTranscodes { get; set; } = 2;
    public int MaxCpuTranscodes { get; set; }
    public int LiveTvX264Preset { get; set; } = 2;

    public bool EnableDailyMixes { get; set; } = true;
    public string DailyMixSchedule { get; set; } = "Daily3am";
    public int DailyMixCount { get; set; } = 6;
    public int DailyMixSize { get; set; } = 50;
    public int DailyMixDriftPercent { get; set; } = 20;
    public int DailyMixMinPlays { get; set; } = 50;
    public DateTime? DailyMixLastRefreshedAt { get; set; }

    public bool EnableWeeklyMixes { get; set; } = true;

    // AI playlists for music. Off until an admin turns it on: it sends each
    // profile's listening summary to OpenAI. Requests is the "Make me a
    // playlist for..." box, which an admin can switch off on its own; the daily
    // limit caps what one profile can spend on it.
    public bool EnableAiMusicPlaylists { get; set; }
    public bool EnableAiPlaylistRequests { get; set; } = true;
    public bool EnableBookRecaps { get; set; }
    public bool EnableBookTranslation { get; set; }
    public int AiPlaylistRequestsPerDay { get; set; } = 10;
    public double AiPlaylistMatchWindow { get; set; } = 0.04;
    public DateTime? WeeklyMixLastRefreshedAt { get; set; }

    public bool EnableDiscover { get; set; } = true;
    public bool EnableForYou { get; set; } = true;
    public bool EnableReleaseCalendar { get; set; } = true;
    public bool EnableLiveTv { get; set; } = true;
    public bool EnableDvr { get; set; } = true;
    public bool EnableInternetRadio { get; set; } = true;
    public bool EnablePodcasts { get; set; } = true;
    public bool EnableReaderApps { get; set; }

    public const int DefaultOfflineDays = 30;
    public int OfflineDays { get; set; } = DefaultOfflineDays;

    public const int DefaultOfflineCopyLimitGb = 50;
    public int OfflineCopyLimitGb { get; set; } = DefaultOfflineCopyLimitGb;

    public bool EnableReadAlong { get; set; }
    public string? ReadAlongModel { get; set; }

    public string? DefaultEbookVoice { get; set; }
    public string? DefaultComicVoice { get; set; }
    public string? DefaultComicNarratorVoice { get; set; }

    public string? DvrStoragePath { get; set; }
    public long DvrMaxStorageGb { get; set; }
    public int DvrStorageWarningPercent { get; set; } = 90;
    public int DvrAutoDeleteWatchedDays { get; set; }
    public int DvrDefaultSeriesRetention { get; set; }
    public bool DvrNotifyOnFailure { get; set; } = true;
    public bool DvrNotifyOnStorageThreshold { get; set; } = true;

    public int DvrPreRollSeconds { get; set; } = 120;
    public int DvrPostRollSeconds { get; set; } = 300;
    public DvrConflictPolicy DvrConflictPolicy { get; set; } = DvrConflictPolicy.AlwaysRecord;

    public int TimeshiftMaxSessionHours { get; set; } = 6;

    public string AdminThemeId { get; set; } = "vora-dark";

    public string DefaultClientTemplateId { get; set; } = "vora-cinema";

    public bool NewProfileAutoSkipIntro { get; set; }
    public bool NewProfileAutoSkipCredits { get; set; }
    public bool NewProfileAutoPlayNext { get; set; } = true;
    public UpNextOrder NewProfileUpNextOrder { get; set; } = UpNextOrder.WhereILeftOff;
    public EpisodeLayout NewProfileEpisodeLayout { get; set; } = EpisodeLayout.Row;
    public int NewProfileMinimumCreditsSceneSeconds { get; set; } = 15;
    public bool NewProfileSpoilerGuard { get; set; }
    public bool NewProfileLinkedEditionsShareMarks { get; set; } = true;
    public bool NewProfileAutoPlayNextBook { get; set; }
    public string? NewProfileAudioLanguage { get; set; }
    public string? NewProfileSubtitleLanguage { get; set; }
    public SubtitleMode? NewProfileSubtitleMode { get; set; }
    public bool NewProfilePreferHearingImpairedSubtitles { get; set; }
    public LibrarySortField? NewProfileLibrarySort { get; set; }
    public bool NewProfileLibrarySortDescending { get; set; }

    public int DeviceDefaultBitrate { get; set; }
    public int DeviceDefaultMaxResolution { get; set; }
    public int DeviceDefaultSkipBackSeconds { get; set; } = 10;
    public int DeviceDefaultSkipForwardSeconds { get; set; } = 30;
    public int DeviceDefaultVolumeStepPercent { get; set; } = 5;
    public bool DeviceDefaultSoundOnClick { get; set; } = true;
    public bool DeviceDefaultSoundOnNavOpen { get; set; } = true;
    public bool DeviceDefaultSoundOnMove { get; set; } = true;
    public bool DeviceDefaultConfirmExit { get; set; } = true;
    public bool DeviceDefaultAutoPlayTrailers { get; set; } = true;
    public ContinueWatchingTiles DeviceDefaultContinueWatchingTiles { get; set; } = ContinueWatchingTiles.Posters;
    public bool DeviceDefaultTitleLogos { get; set; } = true;

    public bool EmailEnabled { get; set; }
    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public bool SmtpUseStartTls { get; set; } = true;
    public bool SmtpUseImplicitSsl { get; set; }
    public string? SmtpUsername { get; set; }
    public string? SmtpPasswordCiphertext { get; set; }
    public string? SmtpFromAddress { get; set; }
    public string? SmtpFromDisplayName { get; set; }
    public string? EmailPublicBaseUrl { get; set; }

    public string? BackupConfigurationJson { get; set; }
}
