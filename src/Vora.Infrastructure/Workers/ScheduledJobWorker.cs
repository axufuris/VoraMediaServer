using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Books.Details;
using Vora.Application.Collections;
using Vora.Application.Iptv;
using Vora.Application.Libraries;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Posters;
using Vora.Application.Settings;
using Vora.Application.Settings.Schedules;
using Vora.Application.Tasks;
using Vora.Application.Thumbnails;
using Vora.Domain.Entities.Library;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Workers;

public class ScheduledJobWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ScheduledJobWorker> _logger;

    private readonly DailyScheduleGate _nightlyScan = new();
    private readonly DailyScheduleGate _silenceDetection = new();
    private readonly DailyScheduleGate _chronologySync = new();
    private readonly DailyScheduleGate _contentSync = new();
    private readonly DailyScheduleGate _aiEmbed = new();
    private readonly DailyScheduleGate _overlaySync = new();
    private readonly DailyScheduleGate _iptvSync = new();
    private readonly DailyScheduleGate _iptvHealthCheck = new();
    private readonly DailyScheduleGate _videoThumbnails = new();
    private readonly DailyScheduleGate _trashPurge = new();
    private readonly DailyScheduleGate _musicPopularity = new();
    private readonly DailyScheduleGate _onlineMarkers = new();

    private int _scannerFrequency = 5;
    private bool _overlayLayoutChecked;

    public ScheduledJobWorker(IServiceScopeFactory scopeFactory, ILogger<ScheduledJobWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Scheduled Job Worker is starting.");

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(_scannerFrequency));

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await CheckAndRunSchedulesAsync(stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "An error occurred while checking scheduled jobs.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Scheduled Job Worker is stopping.");
        }
    }

    private async Task RedrawOverlaysFromAnOlderLayoutAsync(IPosterOverlayManager overlayManager, ITaskQueueManager taskQueue)
    {
        if (!await overlayManager.HasOverlaysFromAnOlderLayoutAsync()) return;

        _logger.LogInformation("Poster overlays drawn with an older layout were found; redrawing them in every library.");
        taskQueue.QueueGenerateLibraryPosterOverlays(Guid.Empty);
    }

    private static bool IsCollectionSyncDue(DateTime? lastSyncedAt, int intervalDays)
    {
        var interval = Math.Max(1, intervalDays);
        return lastSyncedAt == null || (DateTime.UtcNow - lastSyncedAt.Value).TotalDays >= interval;
    }

    private async Task CheckAndRunSchedulesAsync(CancellationToken stoppingToken)
    {
        using var scope = _scopeFactory.CreateScope();

        var settingsRepo = scope.ServiceProvider.GetRequiredService<ISystemSettingsRepository>();
        var libraryManager = scope.ServiceProvider.GetRequiredService<ILibraryManager>();
        var metadataManager = scope.ServiceProvider.GetRequiredService<IMetadataManager>();
        var analyzerManager = scope.ServiceProvider.GetRequiredService<IMediaAnalyzerManager>();
        var taskQueue = scope.ServiceProvider.GetRequiredService<ITaskQueueManager>();
        var collectionManager = scope.ServiceProvider.GetRequiredService<ICollectionManager>();

        if (!_overlayLayoutChecked)
        {
            _overlayLayoutChecked = true;
            await RedrawOverlaysFromAnOlderLayoutAsync(scope.ServiceProvider.GetRequiredService<IPosterOverlayManager>(), taskQueue);
        }

        foreach (var libraryId in scope.ServiceProvider.GetRequiredService<ICatalogRetries>().TakeDue(DateTime.UtcNow)) taskQueue.QueueLookUpBookDetails(libraryId);

        var settings = await settingsRepo.GetSettingsAsync();

        // Each time is read against the clock of the zone it was set in, not the
        // container's, which is UTC unless someone gave it a zone.
        var utcNow = DateTime.UtcNow;
        DateTime Now(TimeZoneInfo zone) => TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone);
        bool IsDue(DailyScheduleGate gate, TimeSpan time, TimeZoneInfo zone) => gate.IsDue(time, Now(zone), zone.Id);

        var nightly = settings.ZoneOf(ServerSchedules.NightlyScan);
        var detection = settings.ZoneOf(ServerSchedules.Detection);
        var thumbnails = settings.ZoneOf(ServerSchedules.VideoThumbnails);
        var markers = settings.ZoneOf(ServerSchedules.OnlineMarkers);
        var healthCheck = settings.ZoneOf(ServerSchedules.IptvHealthCheck);
        var server = ScheduleClock.Resolve(settings.ScheduleTimeZone);
        var view = new ScheduleView(server, null, utcNow);
        var ai = view.ZoneOf(await settingsRepo.GetPluginSettingAsync("openai_recommendations", ServerSchedules.PluginZoneKey("schedule_time")));
        var overlays = view.ZoneOf(await settingsRepo.GetPluginSettingAsync("local_imagesharp_overlays", ServerSchedules.PluginZoneKey("schedule_time")));

        var aiScheduleStr = await settingsRepo.GetPluginSettingAsync("openai_recommendations", "schedule_time");
        var aiParsed = TimeSpan.TryParse(string.IsNullOrWhiteSpace(aiScheduleStr) ? "02:00" : aiScheduleStr, out var aiTime);

        var overlayScheduleStr = await settingsRepo.GetPluginSettingAsync("local_imagesharp_overlays", "schedule_time");
        var overlayParsed = TimeSpan.TryParse(string.IsNullOrWhiteSpace(overlayScheduleStr) ? "03:00" : overlayScheduleStr, out var overlayTime);

        if (IsDue(_nightlyScan, settings.NightlyScanTime, nightly) && settings.EnableNightlyScan)
        {
            _logger.LogInformation("Triggering Scheduled Nightly Library Scan.");

            var libraries = await libraryManager.GetLibrariesAsync(true, new List<Guid>());

            foreach (var lib in libraries)
            {
                taskQueue.QueueScanLibrary(lib.Id, lib.Name);
            }

            await metadataManager.TriggerActorMetadataRefreshAsync();

            taskQueue.QueueOverlayOrphanSweep();

            _nightlyScan.MarkRan(Now(nightly));
        }

        if (IsDue(_trashPurge, settings.NightlyScanTime, nightly) && settings.EnableTrashAutoPurge && settings.MissingMediaRetentionDays > 0)
        {
            var mediaManager = scope.ServiceProvider.GetRequiredService<IMediaManager>();
            var purged = await mediaManager.PurgeExpiredTrashAsync(settings.MissingMediaRetentionDays);
            if (purged > 0)
            {
                _logger.LogInformation("Purged {Count} expired missing media item(s) past the {Days}-day retention window.", purged, settings.MissingMediaRetentionDays);
            }

            _trashPurge.MarkRan(Now(nightly));
        }

        // Daily, but cheap on any day but the first: the refresher only asks about
        // artists never refreshed or not refreshed in thirty days. Deliberately not
        // tied to EnableNightlyScan — popularity has nothing to do with whether
        // the library is rescanned, and the refresher is a no-op when no listening
        // provider is configured.
        if (IsDue(_musicPopularity, settings.NightlyScanTime, nightly))
        {
            taskQueue.QueueRefreshMusicPopularity();
            taskQueue.QueueRateMusicContent();
            _musicPopularity.MarkRan(Now(nightly));
        }

        // Queued before analysis on purpose: the two share the library-maint
        // resource key, so whichever is queued first holds it and the other
        // waits. Thumbnails are the cheaper pass and the one a viewer notices
        // missing, so they go first when both fall due together.
        bool shouldRunThumbnails = settings.VideoThumbnailGeneration == Domain.Enums.DetectionTrigger.OnSchedule ||
                                   settings.VideoThumbnailGeneration == Domain.Enums.DetectionTrigger.OnAdditionAndSchedule;

        if (IsDue(_videoThumbnails, settings.VideoThumbnailScheduleTime, thumbnails) && shouldRunThumbnails)
        {
            _logger.LogInformation("Triggering Scheduled Video Thumbnail Generation.");

            var libraryRepo = scope.ServiceProvider.GetRequiredService<ILibraryRepository>();
            var thumbnailLibraries = await libraryRepo.GetAllProjectedAsync(l => new
            {
                l.Id,
                l.Name,
                l.Type,
                l.EnableVideoPreviewThumbnails
            });

            foreach (var lib in thumbnailLibraries)
            {
                if (!lib.EnableVideoPreviewThumbnails) continue;
                if (!lib.Type.HasVideoContent()) continue;
                taskQueue.QueueGenerateLibraryVideoThumbnails(lib.Id, lib.Name, isScheduleTrigger: true);
            }

            _videoThumbnails.MarkRan(Now(thumbnails));
        }

        bool shouldRunDetections = settings.RunDetections == Domain.Enums.DetectionTrigger.OnSchedule ||
                                   settings.RunDetections == Domain.Enums.DetectionTrigger.OnAdditionAndSchedule;

        if (IsDue(_silenceDetection, settings.DetectionScheduleTime, detection) && shouldRunDetections)
        {
            _logger.LogInformation("Triggering Scheduled Silence Detection.");

            var libraries = await libraryManager.GetLibrariesAsync(true, new List<Guid>());

            foreach (var lib in libraries)
            {
                taskQueue.QueueAnalyzeLibraryMediaContent(lib.Id, lib.Name, isScheduleTrigger: true);
            }

            _silenceDetection.MarkRan(Now(detection));
        }

        if (IsDue(_onlineMarkers, settings.OnlineMarkersSyncTime, markers))
        {
            var onlineMarkers = scope.ServiceProvider.GetRequiredService<Vora.Application.Analysis.OnlineMarkers.IOnlineMarkerManager>();
            if (await onlineMarkers.HasDailyWorkAsync()) taskQueue.QueueSyncOnlineMarkers();
            _onlineMarkers.MarkRan(Now(markers));
        }

        if (IsDue(_chronologySync, settings.NightlyScanTime, nightly) && settings.EnableNightlyScan)
        {
            _logger.LogInformation("Triggering Scheduled Chronology Auto-Syncs.");

            var autoSyncCollections = await collectionManager.GetAutoSyncCollectionsAsync();

            foreach (var collection in autoSyncCollections)
            {
                if (IsCollectionSyncDue(collection.ChronologySyncedAt, collection.SyncIntervalDays))
                {
                    taskQueue.QueueCollectionChronologySync(collection.Id, collection.Title);
                }
            }

            _chronologySync.MarkRan(Now(nightly));
        }

        if (IsDue(_contentSync, settings.NightlyScanTime, nightly) && settings.EnableNightlyScan)
        {
            _logger.LogInformation("Triggering Scheduled Collection Auto-Fills.");

            var contentSyncCollections = await collectionManager.GetContentSyncCollectionsAsync();

            foreach (var collection in contentSyncCollections)
            {
                if (IsCollectionSyncDue(collection.ContentSyncedAt, collection.SyncIntervalDays))
                {
                    taskQueue.QueueCollectionContentSync(collection.Id, collection.Title);
                }
            }

            _contentSync.MarkRan(Now(nightly));
        }

        if (aiParsed && IsDue(_aiEmbed, aiTime, ai))
        {
            var isAiEnabled = await settingsRepo.GetPluginSettingAsync("openai_recommendations", "is_enabled");
            if (isAiEnabled != "false")
            {
                _logger.LogInformation("Triggering Nightly AI Vector Generation.");
                taskQueue.QueueGenerateAiEmbeddings();
            }

            // Its own switch, not the recommendations plugin's: AI playlists only
            // need the OpenAI key that plugin holds.
            if (settings.EnableAiMusicPlaylists)
            {
                taskQueue.QueueGenerateAiPlaylists();
            }

            _aiEmbed.MarkRan(Now(ai));
        }

        if (overlayParsed && IsDue(_overlaySync, overlayTime, overlays))
        {
            var isOverlayEnabledStr = await settingsRepo.GetPluginSettingAsync("local_imagesharp_overlays", "enable_schedule");

            if (bool.TryParse(isOverlayEnabledStr, out bool isOverlayEnabled) && isOverlayEnabled)
            {
                _logger.LogInformation("Triggering Nightly Poster Overlay Sync.");

                var libraries = await libraryManager.GetLibrariesAsync(true, new List<Guid>());
                foreach (var lib in libraries.Where(l => Enum.TryParse<LibraryType>(l.Type, out var type) && type.HasVideoContent()))
                {
                    taskQueue.QueueGenerateLibraryPosterOverlays(lib.Id, lib.Name);
                }
            }

            _overlaySync.MarkRan(Now(overlays));
        }

        if (IsDue(_iptvSync, settings.IptvSyncTime, server))
        {
            _logger.LogInformation("Triggering Scheduled IPTV Channel and EPG Sync.");

            taskQueue.QueueIptvScheduledSync();

            _iptvSync.MarkRan(Now(server));
        }

        if (IsDue(_iptvHealthCheck, settings.IptvHealthCheckTime, healthCheck))
        {
            var iptvManager = scope.ServiceProvider.GetRequiredService<IIptvManager>();
            var playlists = await iptvManager.GetAllPlaylistsAsync();
            var enabled = playlists.Where(p => p.EnableHealthCheck).ToList();
            if (enabled.Count > 0)
            {
                _logger.LogInformation("Triggering Scheduled IPTV Channel Health Check for {Count} playlist(s).", enabled.Count);
                foreach (var pl in enabled)
                {
                    taskQueue.QueueIptvHealthCheck(pl.Id, pl.Name);
                }
            }

            _iptvHealthCheck.MarkRan(Now(healthCheck));
        }

    }
}
