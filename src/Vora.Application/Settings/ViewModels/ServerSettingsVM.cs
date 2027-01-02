using System.Linq.Expressions;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;

namespace Vora.Application.Settings.ViewModels;

public class ServerSettingsVM
{
    public string ServerName { get; set; } = "Vora Server";
    public bool LanDiscoveryEnabled { get; set; } = true;
    public string ScheduleTimeZone { get; set; } = string.Empty;

    // The zone each time was set in. The times themselves are shown in the zone of whoever asks.
    public Dictionary<string, string> TimeZonesBySchedule { get; set; } = new();
    public bool EnableNightlyScan { get; set; }
    public string NightlyScanTime { get; set; } = "02:00";
    public List<string> ScanIgnoredFolders { get; set; } = new() { ".recycle" };
    public int RegistrationMode { get; set; } = 2;
    public int RunDetections { get; set; }
    public string DetectionScheduleTime { get; set; } = "03:00";
    public string OnlineMarkersSyncTime { get; set; } = "03:00";
    public int OnlineMarkersRefreshDays { get; set; } = 30;
    public int SilenceThresholdOffsetDb { get; set; } = -12;
    public double SilenceMinDurationMovieSec { get; set; } = 1.5;
    public double SilenceMinDurationEpisodeSec { get; set; } = 1.0;
    public double BlackFrameMinDurationSec { get; set; } = 0.5;
    public int EpisodeIntroClusterToleranceSec { get; set; } = 5;
    public int EpisodeIntroClusterMinAgreementPct { get; set; } = 70;
    public int AnalyzeConcurrency { get; set; } = 2;
    public bool AnalyzeUseHardwareDecode { get; set; } = true;
    public int VideoThumbnailGeneration { get; set; } = 0;
    public string VideoThumbnailScheduleTime { get; set; } = "04:00";
    public string IptvHealthCheckTime { get; set; } = "04:30";
    public int VideoThumbnailIntervalSeconds { get; set; } = 10;
    public int VideoThumbnailWidth { get; set; } = 160;
    public int VideoThumbnailHeight { get; set; } = 90;
    public int VideoThumbnailJpegQuality { get; set; } = 9;
    public int VideoThumbnailSpriteColumns { get; set; } = 10;
    public int VideoThumbnailConcurrency { get; set; } = 2;
    public bool VideoThumbnailUseHardwareDecode { get; set; } = true;
    public bool PreExtractSubtitlesOnScan { get; set; } = true;
    public string FolderWatcherProviderId { get; set; } = "polling_watcher";
    public int FolderWatcherPollingInterval { get; set; } = 30;
    public string LocalMediaScannerProviderId { get; set; } = "Vora_scanner";
    public string SubtitleSearchProviderId { get; set; } = string.Empty;
    public bool EnableTrashAutoPurge { get; set; } = true;
    public int MissingMediaRetentionDays { get; set; } = 30;
    public int OfflineDays { get; set; } = ServerSetting.DefaultOfflineDays;
    public int OfflineCopyLimitGb { get; set; } = ServerSetting.DefaultOfflineCopyLimitGb;
    public bool ResolveMovieTvdbIds { get; set; } = true;
    public string MetadataLanguage { get; set; } = "eng";
    public bool AutoEnableSubtitlesForForeignAudio { get; set; }
    public int InternetUploadSpeedMbps { get; set; } = 1000;
    public int MaxRemoteStreamBitrateMbps { get; set; }
    public int TranscodeQuality { get; set; }
    public string TranscoderTempDirectory { get; set; } = TranscodeFolder.Default;
    public int BackgroundX264Preset { get; set; } = 2;
    public bool EnableHdrToneMapping { get; set; } = true;
    public bool PreserveHdrInTranscodes { get; set; } = true;
    public bool ConvertDolbyVisionProfile7 { get; set; } = true;
    public bool DisableVideoTranscoding { get; set; }
    public bool UseHardwareAcceleration { get; set; } = true;
    public bool UseHardwareEncoding { get; set; } = true;
    public HardwareAccelerationType HardwareAccelerationType { get; set; } = HardwareAccelerationType.Auto;
    public int EnableHevcEncoding { get; set; } = 1;
    public bool EnableHevcOptimization { get; set; } = true;
    public int MaxGpuTranscodes { get; set; } = 2;
    public int MaxCpuTranscodes { get; set; }
    public int LiveTvX264Preset { get; set; } = 2;
    public string HardwareTranscodingDevice { get; set; } = "Auto";
    public int TranscoderThrottleBuffer { get; set; } = 60;
    public string TonemappingAlgorithm { get; set; } = "hable";
    public int StreamingProfile { get; set; } = 1;

    public bool EnableDailyMixes { get; set; } = true;
    public string DailyMixSchedule { get; set; } = "Daily3am";
    public int DailyMixCount { get; set; } = 6;
    public int DailyMixSize { get; set; } = 50;
    public int DailyMixDriftPercent { get; set; } = 20;
    public int DailyMixMinPlays { get; set; } = 50;
    public DateTime? DailyMixLastRefreshedAt { get; set; }
    public bool EnableWeeklyMixes { get; set; } = true;
    public bool EnableAiMusicPlaylists { get; set; }
    public bool EnableAiPlaylistRequests { get; set; } = true;
    public bool EnableBookRecaps { get; set; }
    public bool EnableBookTranslation { get; set; }
    public int AiPlaylistRequestsPerDay { get; set; } = 10;
    public double AiPlaylistMatchWindow { get; set; } = 0.04;
    public DateTime? WeeklyMixLastRefreshedAt { get; set; }

    public string? DvrStoragePath { get; set; }
    public long DvrMaxStorageGb { get; set; }
    public int DvrStorageWarningPercent { get; set; } = 90;
    public int DvrAutoDeleteWatchedDays { get; set; }
    public int DvrDefaultSeriesRetention { get; set; }
    public bool DvrNotifyOnFailure { get; set; } = true;
    public bool DvrNotifyOnStorageThreshold { get; set; } = true;
    public int DvrPreRollSeconds { get; set; } = 120;
    public int DvrPostRollSeconds { get; set; } = 300;
    public string DvrConflictPolicy { get; set; } = "AlwaysRecord";
    public int TimeshiftMaxSessionHours { get; set; } = 6;

    public static Expression<Func<ServerSetting, ServerSettingsVM>> Projection =>
        s => new ServerSettingsVM
        {
            ServerName = s.ServerName,
            LanDiscoveryEnabled = s.LanDiscoveryEnabled,
            ScheduleTimeZone = s.ScheduleTimeZone,
            TimeZonesBySchedule = s.TimeZonesBySchedule,
            EnableNightlyScan = s.EnableNightlyScan,
            NightlyScanTime = s.NightlyScanTime.ToString(@"hh\:mm"),
            ScanIgnoredFolders = s.ScanIgnoredFolders,
            RegistrationMode = (int)s.RegistrationMode,
            RunDetections = (int)s.RunDetections,
            DetectionScheduleTime = s.DetectionScheduleTime.ToString(@"hh\:mm"),
            OnlineMarkersSyncTime = s.OnlineMarkersSyncTime.ToString(@"hh\:mm"),
            OnlineMarkersRefreshDays = s.OnlineMarkersRefreshDays,
            SilenceThresholdOffsetDb = s.SilenceThresholdOffsetDb,
            SilenceMinDurationMovieSec = s.SilenceMinDurationMovieSec,
            SilenceMinDurationEpisodeSec = s.SilenceMinDurationEpisodeSec,
            BlackFrameMinDurationSec = s.BlackFrameMinDurationSec,
            EpisodeIntroClusterToleranceSec = s.EpisodeIntroClusterToleranceSec,
            EpisodeIntroClusterMinAgreementPct = s.EpisodeIntroClusterMinAgreementPct,
            AnalyzeConcurrency = s.AnalyzeConcurrency,
            AnalyzeUseHardwareDecode = s.AnalyzeUseHardwareDecode,
            VideoThumbnailGeneration = (int)s.VideoThumbnailGeneration,
            VideoThumbnailScheduleTime = s.VideoThumbnailScheduleTime.ToString(@"hh\:mm"),
            IptvHealthCheckTime = s.IptvHealthCheckTime.ToString(@"hh\:mm"),
            VideoThumbnailIntervalSeconds = s.VideoThumbnailIntervalSeconds,
            VideoThumbnailWidth = s.VideoThumbnailWidth,
            VideoThumbnailHeight = s.VideoThumbnailHeight,
            VideoThumbnailJpegQuality = s.VideoThumbnailJpegQuality,
            VideoThumbnailSpriteColumns = s.VideoThumbnailSpriteColumns,
            VideoThumbnailConcurrency = s.VideoThumbnailConcurrency,
            VideoThumbnailUseHardwareDecode = s.VideoThumbnailUseHardwareDecode,
            PreExtractSubtitlesOnScan = s.PreExtractSubtitlesOnScan,
            FolderWatcherProviderId = s.FolderWatcherProviderId,
            FolderWatcherPollingInterval = s.FolderWatcherPollingInterval,
            LocalMediaScannerProviderId = s.LocalMediaScannerProviderId,
            SubtitleSearchProviderId = s.SubtitleSearchProviderId,
            EnableTrashAutoPurge = s.EnableTrashAutoPurge,
            MissingMediaRetentionDays = s.MissingMediaRetentionDays,
            OfflineDays = s.OfflineDays,
            OfflineCopyLimitGb = s.OfflineCopyLimitGb,
            ResolveMovieTvdbIds = s.ResolveMovieTvdbIds,
            MetadataLanguage = s.MetadataLanguage,
            AutoEnableSubtitlesForForeignAudio = s.AutoEnableSubtitlesForForeignAudio,
            InternetUploadSpeedMbps = s.InternetUploadSpeedMbps,
            MaxRemoteStreamBitrateMbps = s.MaxRemoteStreamBitrateMbps,
            TranscodeQuality = s.TranscodeQuality,
            TranscoderTempDirectory = TranscodeFolder.Resolve(s.TranscoderTempDirectory),
            BackgroundX264Preset = s.BackgroundX264Preset,
            EnableHdrToneMapping = s.EnableHdrToneMapping,
            PreserveHdrInTranscodes = s.PreserveHdrInTranscodes,
            ConvertDolbyVisionProfile7 = s.ConvertDolbyVisionProfile7,
            DisableVideoTranscoding = s.DisableVideoTranscoding,
            UseHardwareAcceleration = s.UseHardwareAcceleration,
            UseHardwareEncoding = s.UseHardwareEncoding,
            HardwareAccelerationType = s.HardwareAccelerationType,
            EnableHevcEncoding = s.EnableHevcEncoding,
            EnableHevcOptimization = s.EnableHevcOptimization,
            MaxGpuTranscodes = s.MaxGpuTranscodes,
            MaxCpuTranscodes = s.MaxCpuTranscodes,
            LiveTvX264Preset = s.LiveTvX264Preset,
            HardwareTranscodingDevice = s.HardwareTranscodingDevice,
            TranscoderThrottleBuffer = s.TranscoderThrottleBuffer,
            TonemappingAlgorithm = s.TonemappingAlgorithm,
            StreamingProfile = (int)s.StreamingProfile,
            EnableDailyMixes = s.EnableDailyMixes,
            DailyMixSchedule = s.DailyMixSchedule,
            DailyMixCount = s.DailyMixCount,
            DailyMixSize = s.DailyMixSize,
            DailyMixDriftPercent = s.DailyMixDriftPercent,
            DailyMixMinPlays = s.DailyMixMinPlays,
            DailyMixLastRefreshedAt = s.DailyMixLastRefreshedAt,
            EnableWeeklyMixes = s.EnableWeeklyMixes,
            EnableAiMusicPlaylists = s.EnableAiMusicPlaylists,
            EnableAiPlaylistRequests = s.EnableAiPlaylistRequests,
            EnableBookRecaps = s.EnableBookRecaps,
            EnableBookTranslation = s.EnableBookTranslation,
            AiPlaylistRequestsPerDay = s.AiPlaylistRequestsPerDay,
            AiPlaylistMatchWindow = s.AiPlaylistMatchWindow,
            WeeklyMixLastRefreshedAt = s.WeeklyMixLastRefreshedAt,
            DvrStoragePath = s.DvrStoragePath,
            DvrMaxStorageGb = s.DvrMaxStorageGb,
            DvrStorageWarningPercent = s.DvrStorageWarningPercent,
            DvrAutoDeleteWatchedDays = s.DvrAutoDeleteWatchedDays,
            DvrDefaultSeriesRetention = s.DvrDefaultSeriesRetention,
            DvrNotifyOnFailure = s.DvrNotifyOnFailure,
            DvrNotifyOnStorageThreshold = s.DvrNotifyOnStorageThreshold,
            DvrPreRollSeconds = s.DvrPreRollSeconds,
            DvrPostRollSeconds = s.DvrPostRollSeconds,
            DvrConflictPolicy = s.DvrConflictPolicy.ToString(),
            TimeshiftMaxSessionHours = s.TimeshiftMaxSessionHours
        };
}
