using Microsoft.Extensions.DependencyInjection;
using Vora.Application.Ai;
using Vora.Application.Libraries;
using Vora.Application.Media.Ai;
using Vora.Application.Plugins.ViewModels;
using Vora.Application.Settings.Schedules;
using Vora.Application.Settings.ViewModels;
using Vora.Application.Tasks;
using Vora.Application.Watchers;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Settings;

public interface ISystemSettingsManager
{
    Task<ServerSettingsVM> GetServerSettingsAsync();
    Task UpdateServerSettingsAsync(ServerSettingsVM request);
    Task UpdateRegistrationModeAsync(RegistrationMode mode);
    Task<List<PluginSettingFieldVM>> GetPluginSettingsAsync(string pluginId);
    Task UpdatePluginSettingsAsync(string pluginId, Dictionary<string, string> settings);
    Task<FeatureFlagsVM> GetFeatureFlagsAsync();
    Task UpdateFeatureFlagsAsync(UpdateFeatureFlagsRequest request);
    Task<SetupGuideVM> GetSetupGuideAsync();
    Task<SetupGuideVM> UpdateSetupGuideAsync(SetupGuideVM request);
}

public class SystemSettingsManager : ISystemSettingsManager
{
    private const string ApiKeySetting = "api_key";

    private readonly ISystemSettingsRepository _settingsRepo;
    private readonly IEnumerable<IVoraPlugin> _plugins;
    private readonly IServiceProvider _serviceProvider;
    private readonly IScheduleViewer? _schedules;

    public SystemSettingsManager(ISystemSettingsRepository settingsRepo, IEnumerable<IVoraPlugin> plugins, IServiceProvider serviceProvider, IScheduleViewer? schedules = null)
    {
        _settingsRepo = settingsRepo;
        _plugins = plugins;
        _serviceProvider = serviceProvider;
        _schedules = schedules;
    }

    public async Task<ServerSettingsVM> GetServerSettingsAsync()
    {
        var settings = await _settingsRepo.GetServerSettingsVMAsync();
        if (_schedules != null) settings.ShowTo(await _schedules.GetAsync());
        return settings;
    }

    public async Task<List<PluginSettingFieldVM>> GetPluginSettingsAsync(string pluginId)
    {
        var plugin = _plugins.FirstOrDefault(p => p.Id == pluginId);
        if (plugin == null) return new List<PluginSettingFieldVM>();

        var definitions = plugin.GetSettingDefinitions();
        var result = new List<PluginSettingFieldVM>();

        var savedSettings = await _settingsRepo.GetAllPluginSettingsAsync(pluginId);
        var view = _schedules != null && definitions.Any(IsTime) ? await _schedules.GetAsync() : null;

        savedSettings.TryGetValue("is_enabled", out var isEnabledSavedValue);
        result.Add(new PluginSettingFieldVM
        {
            Key = "is_enabled",
            Label = "Enable Plugin",
            Type = "boolean",
            Description = "Toggle this plugin on or off. If disabled, Vora will ignore it.",
            Value = isEnabledSavedValue ?? "true"
        });

        foreach (var def in definitions)
        {
            savedSettings.TryGetValue(def.Key, out var savedValue);

            var field = new PluginSettingFieldVM
            {
                Key = def.Key,
                Label = def.Label,
                Type = def.Type,
                Description = def.Description,
                Value = savedValue ?? def.DefaultValue,
                Placeholder = def.Placeholder,
                Required = def.Required,
                Options = def.Options
            };
            if (view != null && IsTime(def) && TimeSpan.TryParse(field.Value, out var time))
            {
                savedSettings.TryGetValue(ServerSchedules.PluginZoneKey(def.Key), out var zone);
                field.Value = ServerSchedules.Clock(view.Show(time, zone).Time);
                field.TimeZone = view.ZoneOf(zone).Id;
            }
            result.Add(field);
        }

        return result;
    }

    private static bool IsTime(PluginSettingDefinitionDto definition) => definition.Type == "time";

    public async Task UpdateRegistrationModeAsync(RegistrationMode mode)
    {
        var settings = await _settingsRepo.GetSettingsForUpdateAsync();
        settings.RegistrationMode = mode;
        await _settingsRepo.SaveChangesAsync();
    }

    public async Task UpdateServerSettingsAsync(ServerSettingsVM request)
    {
        var settings = await _settingsRepo.GetSettingsForUpdateAsync();

        // Before the server's zone changes: a time nobody touched was shown in the one that is saved now.
        var view = _schedules == null ? ScheduleView.Of(settings.ScheduleTimeZone, null, DateTime.UtcNow) : await _schedules.GetAsync();

        bool watcherChanged = settings.FolderWatcherProviderId != request.FolderWatcherProviderId ||
                              settings.FolderWatcherPollingInterval != request.FolderWatcherPollingInterval;

        settings.ServerName = request.ServerName;
        settings.LanDiscoveryEnabled = request.LanDiscoveryEnabled;

        // An unknown id is rejected rather than stored: a typo here would
        // silently move every scheduled job back to the container's clock.
        if (ScheduleClock.IsKnown(request.ScheduleTimeZone))
        {
            settings.ScheduleTimeZone = (request.ScheduleTimeZone ?? string.Empty).Trim();
        }

        settings.EnableNightlyScan = request.EnableNightlyScan;
        settings.NightlyScanTime = settings.Edit(ServerSchedules.NightlyScan, settings.NightlyScanTime, request.NightlyScanTime, view);
        settings.ScanIgnoredFolders = (request.ScanIgnoredFolders ?? new List<string>())
            .Select(f => f.Trim())
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        settings.RunDetections = (DetectionTrigger)request.RunDetections;
        settings.DetectionScheduleTime = settings.Edit(ServerSchedules.Detection, settings.DetectionScheduleTime, request.DetectionScheduleTime, view);
        settings.OnlineMarkersSyncTime = settings.Edit(ServerSchedules.OnlineMarkers, settings.OnlineMarkersSyncTime, request.OnlineMarkersSyncTime, view);
        settings.OnlineMarkersRefreshDays = Math.Clamp(request.OnlineMarkersRefreshDays, 0, 365);
        settings.SilenceThresholdOffsetDb = Math.Clamp(request.SilenceThresholdOffsetDb, -40, 0);
        settings.SilenceMinDurationMovieSec = Math.Clamp(request.SilenceMinDurationMovieSec, 0.2, 10.0);
        settings.SilenceMinDurationEpisodeSec = Math.Clamp(request.SilenceMinDurationEpisodeSec, 0.2, 10.0);
        settings.BlackFrameMinDurationSec = Math.Clamp(request.BlackFrameMinDurationSec, 0.1, 10.0);
        settings.EpisodeIntroClusterToleranceSec = Math.Clamp(request.EpisodeIntroClusterToleranceSec, 1, 60);
        settings.EpisodeIntroClusterMinAgreementPct = Math.Clamp(request.EpisodeIntroClusterMinAgreementPct, 50, 100);
        settings.AnalyzeConcurrency = Math.Clamp(request.AnalyzeConcurrency, 1, 16);
        settings.AnalyzeUseHardwareDecode = request.AnalyzeUseHardwareDecode;
        settings.VideoThumbnailGeneration = (DetectionTrigger)request.VideoThumbnailGeneration;

        settings.VideoThumbnailScheduleTime = settings.Edit(ServerSchedules.VideoThumbnails, settings.VideoThumbnailScheduleTime, request.VideoThumbnailScheduleTime, view);
        settings.IptvHealthCheckTime = settings.Edit(ServerSchedules.IptvHealthCheck, settings.IptvHealthCheckTime, request.IptvHealthCheckTime, view);
        settings.VideoThumbnailIntervalSeconds = Math.Clamp(request.VideoThumbnailIntervalSeconds, 2, 300);
        settings.VideoThumbnailWidth = Math.Clamp(request.VideoThumbnailWidth, 80, 1280);
        settings.VideoThumbnailHeight = Math.Clamp(request.VideoThumbnailHeight, 45, 720);
        settings.VideoThumbnailJpegQuality = Math.Clamp(request.VideoThumbnailJpegQuality, 2, 31);
        settings.VideoThumbnailSpriteColumns = Math.Clamp(request.VideoThumbnailSpriteColumns, 1, 20);
        settings.VideoThumbnailConcurrency = Math.Clamp(request.VideoThumbnailConcurrency, 1, 16);
        settings.VideoThumbnailUseHardwareDecode = request.VideoThumbnailUseHardwareDecode;
        settings.PreExtractSubtitlesOnScan = request.PreExtractSubtitlesOnScan;

        settings.FolderWatcherProviderId = request.FolderWatcherProviderId;
        settings.FolderWatcherPollingInterval = request.FolderWatcherPollingInterval;
        settings.LocalMediaScannerProviderId = request.LocalMediaScannerProviderId;
        settings.SubtitleSearchProviderId = request.SubtitleSearchProviderId ?? string.Empty;
        settings.EnableTrashAutoPurge = request.EnableTrashAutoPurge;
        settings.MissingMediaRetentionDays = Math.Clamp(request.MissingMediaRetentionDays, 1, 3650);
        settings.OfflineDays = Math.Clamp(request.OfflineDays, 0, 365);
        settings.OfflineCopyLimitGb = Math.Clamp(request.OfflineCopyLimitGb, 0, 10_000);
        settings.ResolveMovieTvdbIds = request.ResolveMovieTvdbIds;
        settings.MetadataLanguage = string.IsNullOrWhiteSpace(request.MetadataLanguage) ? "eng" : request.MetadataLanguage;
        settings.AutoEnableSubtitlesForForeignAudio = request.AutoEnableSubtitlesForForeignAudio;
        settings.InternetUploadSpeedMbps = request.InternetUploadSpeedMbps;
        settings.MaxRemoteStreamBitrateMbps = request.MaxRemoteStreamBitrateMbps;
        settings.StreamingProfile = (StreamingProfile)request.StreamingProfile;
        settings.TranscodeQuality = request.TranscodeQuality;
        settings.TranscoderTempDirectory = string.IsNullOrWhiteSpace(request.TranscoderTempDirectory) ? TranscodeFolder.Default : request.TranscoderTempDirectory;
        settings.BackgroundX264Preset = request.BackgroundX264Preset;
        settings.EnableHdrToneMapping = request.EnableHdrToneMapping;
        settings.PreserveHdrInTranscodes = request.PreserveHdrInTranscodes;
        settings.ConvertDolbyVisionProfile7 = request.ConvertDolbyVisionProfile7;
        settings.DisableVideoTranscoding = request.DisableVideoTranscoding;
        settings.UseHardwareAcceleration = request.UseHardwareAcceleration;
        settings.UseHardwareEncoding = request.UseHardwareEncoding;
        settings.HardwareAccelerationType = Enum.IsDefined(request.HardwareAccelerationType) ? request.HardwareAccelerationType : HardwareAccelerationType.Auto;
        settings.EnableHevcEncoding = request.EnableHevcEncoding;
        settings.EnableHevcOptimization = request.EnableHevcOptimization;
        settings.MaxGpuTranscodes = request.MaxGpuTranscodes;
        settings.MaxCpuTranscodes = request.MaxCpuTranscodes;
        settings.LiveTvX264Preset = Math.Clamp(request.LiveTvX264Preset, 0, 4);
        settings.HardwareTranscodingDevice = string.IsNullOrWhiteSpace(request.HardwareTranscodingDevice) ? "Auto" : request.HardwareTranscodingDevice;
        settings.TranscoderThrottleBuffer = request.TranscoderThrottleBuffer;
        settings.TonemappingAlgorithm = string.IsNullOrWhiteSpace(request.TonemappingAlgorithm) ? "hable" : request.TonemappingAlgorithm;

        settings.EnableDailyMixes = request.EnableDailyMixes;
        var mixSchedule = string.IsNullOrWhiteSpace(request.DailyMixSchedule) ? "Daily3am" : request.DailyMixSchedule;
        // Picked from a list, so its hour can't be shown in another zone. Naming the sender's own zone moves it there.
        var mixZone = request.TimeZonesBySchedule?.GetValueOrDefault(ServerSchedules.MusicMixes);
        var movesToSender = view.Viewer != null && mixZone == view.Viewer.Id && mixZone != settings.ZoneOf(ServerSchedules.MusicMixes).Id;
        if (mixSchedule != settings.DailyMixSchedule || movesToSender) settings.SetZone(ServerSchedules.MusicMixes, view);
        settings.DailyMixSchedule = mixSchedule;
        settings.DailyMixCount = Math.Clamp(request.DailyMixCount, 1, 12);
        settings.DailyMixSize = Math.Clamp(request.DailyMixSize, 10, 200);
        settings.DailyMixDriftPercent = Math.Clamp(request.DailyMixDriftPercent, 0, 100);
        settings.DailyMixMinPlays = Math.Max(0, request.DailyMixMinPlays);
        settings.EnableWeeklyMixes = request.EnableWeeklyMixes;
        var aiPlaylistsTurnedOn = request.EnableAiMusicPlaylists && !settings.EnableAiMusicPlaylists;
        settings.EnableAiMusicPlaylists = request.EnableAiMusicPlaylists;
        settings.EnableAiPlaylistRequests = request.EnableAiPlaylistRequests;
        settings.EnableBookRecaps = request.EnableBookRecaps;
        settings.EnableBookTranslation = request.EnableBookTranslation;
        settings.AiPlaylistRequestsPerDay = Math.Clamp(request.AiPlaylistRequestsPerDay, 1, 100);
        settings.AiPlaylistMatchWindow = Math.Round(Math.Clamp(request.AiPlaylistMatchWindow, AiPlaylistService.MinMatchWindow, AiPlaylistService.MaxMatchWindow), 2);

        settings.DvrStoragePath = string.IsNullOrWhiteSpace(request.DvrStoragePath) ? null : request.DvrStoragePath;
        settings.DvrMaxStorageGb = Math.Max(0, request.DvrMaxStorageGb);
        settings.DvrStorageWarningPercent = Math.Clamp(request.DvrStorageWarningPercent, 0, 100);
        settings.DvrAutoDeleteWatchedDays = Math.Max(0, request.DvrAutoDeleteWatchedDays);
        settings.DvrDefaultSeriesRetention = Math.Max(0, request.DvrDefaultSeriesRetention);
        settings.DvrNotifyOnFailure = request.DvrNotifyOnFailure;
        settings.DvrNotifyOnStorageThreshold = request.DvrNotifyOnStorageThreshold;
        settings.DvrPreRollSeconds = Math.Max(0, request.DvrPreRollSeconds);
        settings.DvrPostRollSeconds = Math.Max(0, request.DvrPostRollSeconds);
        if (Enum.TryParse<Vora.Domain.Enums.DvrConflictPolicy>(request.DvrConflictPolicy, ignoreCase: true, out var parsedPolicy))
        {
            settings.DvrConflictPolicy = parsedPolicy;
        }

        settings.TimeshiftMaxSessionHours = Math.Clamp(request.TimeshiftMaxSessionHours, 1, 48);

        await _settingsRepo.SaveChangesAsync();

        // Start preparing the library now rather than at the next night's run,
        // so the feature works the day it is switched on.
        if (aiPlaylistsTurnedOn)
        {
            _serviceProvider.GetRequiredService<Vora.Application.Tasks.ITaskQueueManager>().QueueGenerateAiPlaylists();
        }

        if (watcherChanged)
        {
            var watcherService = _serviceProvider.GetRequiredService<IFolderWatcherService>();
            await watcherService.RestartAllWatchersAsync();
        }
    }

    public async Task UpdatePluginSettingsAsync(string pluginId, Dictionary<string, string> settings)
    {
        var newKey = settings.GetValueOrDefault(ApiKeySetting)?.Trim();
        var keyChanged = !string.IsNullOrEmpty(newKey) && newKey != (await _settingsRepo.GetPluginSettingAsync(pluginId, ApiKeySetting))?.Trim();

        await KeepUnchangedTimesAsync(pluginId, settings);
        foreach (var kvp in settings)
        {
            await _settingsRepo.SetPluginSettingAsync(pluginId, kvp.Key, kvp.Value);
        }

        if (keyChanged) await AskRatingsProvidersAgainAsync(pluginId);
    }

    // A time sent back as it was shown is not saved again, so it keeps the zone it was set in.
    private async Task KeepUnchangedTimesAsync(string pluginId, Dictionary<string, string> settings)
    {
        if (_schedules == null || _plugins.FirstOrDefault(p => p.Id == pluginId) is not { } plugin) return;
        var times = plugin.GetSettingDefinitions().Where(definition => IsTime(definition) && settings.ContainsKey(definition.Key)).ToList();
        if (times.Count == 0) return;

        var view = await _schedules.GetAsync();
        foreach (var definition in times)
        {
            if (!TimeSpan.TryParse(settings[definition.Key], out var sent)) continue;
            var saved = await _settingsRepo.GetPluginSettingAsync(pluginId, definition.Key) ?? definition.DefaultValue;
            var zone = await _settingsRepo.GetPluginSettingAsync(pluginId, ServerSchedules.PluginZoneKey(definition.Key));
            if (TimeSpan.TryParse(saved, out var time) && ServerSchedules.Clock(view.Show(time, zone).Time) == ServerSchedules.Clock(sent))
            {
                settings.Remove(definition.Key);
                continue;
            }
            settings[ServerSchedules.PluginZoneKey(definition.Key)] = view.SavedAs;
        }
    }

    private async Task AskRatingsProvidersAgainAsync(string pluginId)
    {
        var providers = _plugins.OfType<IRatingsProvider>()
            .Where(provider => provider.Id == pluginId || provider.SettingsFromPluginId == pluginId)
            .ToList();
        if (providers.Count == 0) return;

        foreach (var provider in providers) provider.ResumeLookups();

        var providerIds = providers.Select(provider => provider.Id).ToHashSet();
        var libraries = await _serviceProvider.GetRequiredService<ILibraryRepository>().GetAllLibrariesAsync();
        var taskQueue = _serviceProvider.GetRequiredService<ITaskQueueManager>();
        foreach (var library in libraries)
        {
            if (providerIds.Contains(library.ThirdPartyRating1ProviderId ?? "") || providerIds.Contains(library.ThirdPartyRating2ProviderId ?? ""))
            {
                taskQueue.QueueRefreshLibraryRatings(library.Id);
            }
        }
    }

    public async Task<FeatureFlagsVM> GetFeatureFlagsAsync()
    {
        var settings = await _settingsRepo.GetSettingsAsync();
        var iptv = await GetIptvSourceAvailabilityAsync();

        // Switched on AND usable: the admin's toggle, the For You page they live
        // on, and an AI connection with a chat and an embedding model to make
        // them with.
        var aiPlaylists = settings.EnableAiMusicPlaylists && settings.EnableForYou;
        if (aiPlaylists)
        {
            var ai = await AiConnection.LoadAsync(_settingsRepo);
            aiPlaylists = ai.CanChat && ai.CanEmbed;
        }

        return new FeatureFlagsVM
        {
            ForYou = settings.EnableForYou,
            // The release calendar is deliberately NOT derived. Its providers
            // include LocalCalendarProvider, which builds events out of the
            // library itself and needs no configuration at all — so deriving it
            // from Radarr/Sonarr would hide a working calendar from every server
            // that doesn't run them.
            ReleaseCalendar = settings.EnableReleaseCalendar,
            Dvr = settings.EnableDvr,
            Podcasts = settings.EnablePodcasts,
            ReaderApps = settings.EnableReaderApps,
            Discover = settings.EnableDiscover && await IsDiscoveryAvailableAsync(),
            LiveTv = settings.EnableLiveTv && iptv.Tv,
            InternetRadio = settings.EnableInternetRadio && iptv.Radio,
            DiscoverEnabled = settings.EnableDiscover,
            LiveTvEnabled = settings.EnableLiveTv,
            InternetRadioEnabled = settings.EnableInternetRadio,
            SubtitleSearch = await IsSubtitleSearchAvailableAsync(),
            Dictionary = await IsDictionaryAvailableAsync(),
            AiPlaylists = aiPlaylists,
            AiPlaylistRequests = aiPlaylists && settings.EnableAiPlaylistRequests
        };
    }

    private async Task<bool> IsDiscoveryAvailableAsync()
    {
        var manager = _serviceProvider.GetService(typeof(Vora.Application.Discovery.IDiscoveryManager))
            as Vora.Application.Discovery.IDiscoveryManager;

        return manager != null && await manager.IsAvailableAsync();
    }

    private async Task<(bool Tv, bool Radio)> GetIptvSourceAvailabilityAsync()
    {
        var repository = _serviceProvider.GetService(typeof(Vora.Application.Iptv.IIptvRepository))
            as Vora.Application.Iptv.IIptvRepository;

        return repository == null ? (false, false) : await repository.GetSourceAvailabilityAsync();
    }

    private async Task<bool> IsDictionaryAvailableAsync() =>
        _serviceProvider.GetService(typeof(Vora.Application.Dictionary.IDictionaryManager)) is Vora.Application.Dictionary.IDictionaryManager dictionary
        && await dictionary.IsAvailableAsync();

    private async Task<bool> IsSubtitleSearchAvailableAsync()
    {
        var manager = _serviceProvider.GetService(typeof(Vora.Application.Subtitles.ISubtitleSearchManager))
            as Vora.Application.Subtitles.ISubtitleSearchManager;

        return manager != null && await manager.IsAvailableAsync();
    }

    public async Task<SetupGuideVM> GetSetupGuideAsync()
    {
        var settings = await _settingsRepo.GetSettingsAsync();
        return SetupGuideVM.From(settings.SetupGuideStatus, settings.SetupGuideStep, settings.SetupGuideContent);
    }

    public async Task<SetupGuideVM> UpdateSetupGuideAsync(SetupGuideVM request)
    {
        var settings = await _settingsRepo.GetSettingsForUpdateAsync();
        if (Enum.IsDefined(request.Status)) settings.SetupGuideStatus = request.Status;
        var step = request.Step?.Trim();
        settings.SetupGuideStep = string.IsNullOrEmpty(step) ? null : step[..Math.Min(step.Length, SetupGuideVM.MaxStepLength)];
        settings.SetupGuideContent = request.ToContent();
        await _settingsRepo.SaveChangesAsync();
        return SetupGuideVM.From(settings.SetupGuideStatus, settings.SetupGuideStep, settings.SetupGuideContent);
    }

    public async Task UpdateFeatureFlagsAsync(UpdateFeatureFlagsRequest request)
    {
        var settings = await _settingsRepo.GetSettingsForUpdateAsync();
        settings.EnableDiscover = request.Discover;
        settings.EnableForYou = request.ForYou;
        settings.EnableReleaseCalendar = request.ReleaseCalendar;
        settings.EnableLiveTv = request.LiveTv;
        settings.EnableDvr = request.Dvr;
        settings.EnableInternetRadio = request.InternetRadio;
        settings.EnablePodcasts = request.Podcasts;
        settings.EnableReaderApps = request.ReaderApps ?? settings.EnableReaderApps;
        await _settingsRepo.SaveChangesAsync();
    }
}