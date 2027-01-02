using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.Analysis.OnlineMarkers;
using Vora.Application.Analysis.Results;
using Vora.Application.Media;
using Vora.Application.Posters;
using Vora.Application.Settings;
using Vora.Application.Subtitles;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;
using Vora.Plugins;

namespace Vora.Application.Analysis;

public interface IMediaAnalyzerManager
{
    Task TriggerMediaItemFileAnalysisAsync(Guid mediaItemId, string? name = null, CancellationToken cancellationToken = default);
    Task AnalyzeMediaFileAsync(Guid mediaItemId, CancellationToken cancellationToken = default);
    Task<bool> AnalyzeChangedFileAsync(Guid mediaItemId, CancellationToken cancellationToken = default);
    Task AnalyzeMediaItemMarkersAsync(Guid mediaItemId, bool isEpisode, bool forceOverride, DetectedMarker? fingerprintIntro = null, DateTime? analyzedBefore = null, CancellationToken cancellationToken = default);
    Task TriggerLibraryFileAnalysisAsync(Guid libraryId, string? name = null, CancellationToken cancellationToken = default);
    Task TriggerMediaItemSilenceDetectionAsync(Guid mediaItemId, string? mediaItemName = null, bool forceOverride = false, bool isAdditionTrigger = false, bool isScheduleTrigger = false, DateTime? analyzedBefore = null, CancellationToken cancellationToken = default);
    Task TriggerLibrarySilenceDetectionAsync(Guid libraryId, string? libraryName = null, bool forceOverride = false, bool isAdditionTrigger = false, bool isScheduleTrigger = false, DateTime? analyzedBefore = null, CancellationToken cancellationToken = default);
}

public class MediaAnalyzerManager : IMediaAnalyzerManager
{
    // Each unit's FFmpeg pass is a full-file decode. The admin-configurable
    // AnalyzeConcurrency governs how many run at once; clamp it to a sane range and
    // fall back to 2 for an unset (0) value.
    private const int MaxAnalysisParallelism = 16;
    private static int ResolveParallelism(int configured) => Math.Clamp(configured <= 0 ? 2 : configured, 1, MaxAnalysisParallelism);

    // Buffers added to the decode windows so a black/silence gap straddling a
    // window edge is still captured whole before the marker assembler reads it.
    private const double HeadWindowMarginSeconds = 120;
    private const double TailWindowMarginSeconds = 60;

    // Audio-fingerprint intro detection (Tier 2). The head window is what gets
    // fingerprinted per episode; a season needs at least a few episodes for the
    // recurring theme to be distinguishable from coincidence.
    private const int FingerprintHeadWindowMinutes = 10;
    private const int FingerprintMinSeasonEpisodes = 3;
    private static readonly TimeSpan CreditsSceneLogLeadIn = TimeSpan.FromMinutes(8);
    private static readonly AudioIntroDetectionOptions FingerprintOptions = new();

    private readonly IMediaRepository _mediaRepository;
    private readonly ISeriesMultiAudioCanvases _seriesCanvases;
    private readonly IMediaAnalyzerService _analyzerService;
    private readonly IMarkerAssembler _markerAssembler;
    private readonly IAudioIntroDetector _audioIntroDetector;
    private readonly ISystemSettingsRepository _settingsRepo;
    private readonly IHardwareCapabilityService _hardware;
    private readonly ITaskQueueManager _taskQueueManager;
    private readonly IOnlineMarkerManager _onlineMarkers;
    private readonly IClientNotifier _notifier;
    private readonly Vora.Plugins.Interfaces.ITaskProgressReporter _progress;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<StoragePathsOptions> _storagePaths;
    private readonly ILogger<MediaAnalyzerManager> _logger;

    private readonly Vora.Application.Streaming.ISubtitleExtractionService _subtitleExtractor;
    private readonly Vora.Application.Subtitles.IExternalSubtitleScanner _externalSubtitles;

    public MediaAnalyzerManager(
        IMediaRepository mediaRepository,
        ISeriesMultiAudioCanvases seriesCanvases,
        IMediaAnalyzerService analyzerService,
        IMarkerAssembler markerAssembler,
        IAudioIntroDetector audioIntroDetector,
        ISystemSettingsRepository settingsRepo,
        IHardwareCapabilityService hardware,
        Vora.Application.Streaming.ISubtitleExtractionService subtitleExtractor,
        Vora.Application.Subtitles.IExternalSubtitleScanner externalSubtitles,
        ITaskQueueManager taskQueueManager,
        IOnlineMarkerManager onlineMarkers,
        IClientNotifier notifier,
        Vora.Plugins.Interfaces.ITaskProgressReporter progress,
        IServiceScopeFactory scopeFactory,
        IOptions<StoragePathsOptions> storagePaths,
        ILogger<MediaAnalyzerManager> logger)
    {
        _mediaRepository = mediaRepository;
        _seriesCanvases = seriesCanvases;
        _analyzerService = analyzerService;
        _markerAssembler = markerAssembler;
        _audioIntroDetector = audioIntroDetector;
        _settingsRepo = settingsRepo;
        _hardware = hardware;
        _subtitleExtractor = subtitleExtractor;
        _externalSubtitles = externalSubtitles;
        _taskQueueManager = taskQueueManager;
        _onlineMarkers = onlineMarkers;
        _notifier = notifier;
        _progress = progress;
        _scopeFactory = scopeFactory;
        _storagePaths = storagePaths;
        _logger = logger;
    }

    public async Task TriggerMediaItemFileAnalysisAsync(Guid mediaItemId, string? name = null, CancellationToken cancellationToken = default)
    {
        var itemType = await _mediaRepository.GetProjectedAsync(mediaItemId, m => m.GetType().Name);

        if (itemType == nameof(TvShow))
        {
            var epIds = await _mediaRepository.GetEpisodeIdsForShowAsync(mediaItemId);
            foreach (var epId in epIds)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await RunFileAnalysisAsync(epId, cancellationToken);
            }
        }
        else if (itemType == nameof(Season))
        {
            var epIds = await _mediaRepository.GetEpisodeIdsForSeasonAsync(mediaItemId);
            foreach (var epId in epIds)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await RunFileAnalysisAsync(epId, cancellationToken);
            }
        }
        else
        {
            await RunFileAnalysisAsync(mediaItemId, cancellationToken);
        }
    }

    public async Task TriggerLibraryFileAnalysisAsync(Guid libraryId, string? name = null, CancellationToken cancellationToken = default)
    {
        var settings = await _settingsRepo.GetSettingsAsync();
        await CheckLibraryFilesOnDiskAsync(libraryId, cancellationToken);

        var mediaIds = await _mediaRepository.GetFileAnalysisTargetIdsAsync(libraryId);
        if (mediaIds.Count == 0) return;
        var titles = await _mediaRepository.GetDisplayTitlesByIdsAsync(mediaIds);
        var total = mediaIds.Count;
        var done = 0;

        // ffprobe is slow, so probe several files at once. Each item runs in its
        // own scope (its own DbContext + analyzer) so parallel probes don't share
        // a context. The part-level skip guard means an already-analyzed library
        // costs only a cheap file-size check per part.
        var parallelism = ResolveParallelism(settings.AnalyzeConcurrency);
        await Parallel.ForEachAsync(
            mediaIds,
            new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = cancellationToken },
            async (id, ct) =>
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var analyzer = scope.ServiceProvider.GetRequiredService<IMediaAnalyzerManager>();
                    await analyzer.AnalyzeMediaFileAsync(id, ct);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "File analysis failed for {MediaItemId}.", id);
                }

                var n = Interlocked.Increment(ref done);
                _progress.Report($"Analyzing media — {ProgressTitle(titles, id)} ({n}/{total})");
            });
    }

    private static string ProgressTitle(IReadOnlyDictionary<Guid, string> titles, Guid id) =>
        titles.TryGetValue(id, out var t) && !string.IsNullOrWhiteSpace(t) ? t : "…";

    public async Task TriggerMediaItemSilenceDetectionAsync(Guid mediaItemId, string? mediaItemName = null, bool forceOverride = false, bool isAdditionTrigger = false, bool isScheduleTrigger = false, DateTime? analyzedBefore = null, CancellationToken cancellationToken = default)
    {
        var settings = await _settingsRepo.GetSettingsAsync();
        if (!forceOverride)
        {
            if (isAdditionTrigger && !DetectsOnAddition(settings))
            {
                await _onlineMarkers.LookUpAsync(mediaItemId, askedBefore: null, cancellationToken);
                return;
            }
            if (isScheduleTrigger && settings.RunDetections != DetectionTrigger.OnSchedule && settings.RunDetections != DetectionTrigger.OnAdditionAndSchedule) return;
        }

        var itemType = await _mediaRepository.GetProjectedAsync(mediaItemId, m => m.GetType().Name);

        if (itemType == nameof(TvShow))
        {
            var seasonIds = await _mediaRepository.GetProjectedAsync(mediaItemId, m =>
                ((TvShow)m).Seasons.Select(s => s.Id).ToList());
            seasonIds ??= new List<Guid>();
            foreach (var seasonId in seasonIds)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await RunSeasonSilenceDetectionAsync(seasonId, settings, forceOverride, analyzedBefore, cancellationToken);
            }
        }
        else if (itemType == nameof(Season))
        {
            await RunSeasonSilenceDetectionAsync(mediaItemId, settings, forceOverride, analyzedBefore, cancellationToken);
        }
        else
        {
            await RunMediaItemSilenceDetectionAsync(mediaItemId, settings, isEpisode: false, forceOverride, fingerprintIntro: null, analyzedBefore, cancellationToken);
        }
    }

    private static bool DetectsOnAddition(ServerSetting settings) =>
        settings.RunDetections is DetectionTrigger.OnAddition or DetectionTrigger.OnAdditionAndSchedule;

    public async Task TriggerLibrarySilenceDetectionAsync(Guid libraryId, string? libraryName = null, bool forceOverride = false, bool isAdditionTrigger = false, bool isScheduleTrigger = false, DateTime? analyzedBefore = null, CancellationToken cancellationToken = default)
    {
        var settings = await _settingsRepo.GetSettingsAsync();
        if (!forceOverride)
        {
            if (isAdditionTrigger && !DetectsOnAddition(settings))
            {
                await _onlineMarkers.QueueSyncIfOnlineAsync(libraryId, libraryName);
                return;
            }
            if (isScheduleTrigger && settings.RunDetections != DetectionTrigger.OnSchedule && settings.RunDetections != DetectionTrigger.OnAdditionAndSchedule) return;
        }

        // Only iterate the library's top-level items (shows + movies). Seasons and
        // episodes are reached by recursing into each show, so pulling the whole
        // library here meant a per-item type round-trip for every episode just to
        // skip it — and every season's episodes were then detected twice (once via
        // the show, once via the season). For a large TV library that's tens of
        // thousands of wasted queries before any real work starts.
        var mediaIds = forceOverride && analyzedBefore == null
            ? await _mediaRepository.GetTopLevelMediaItemIdsByLibraryAsync(libraryId)
            : await _mediaRepository.GetMarkerDetectionTargetIdsAsync(libraryId, forceOverride ? analyzedBefore : null);
        if (mediaIds.Count == 0) return;

        // Both marker toggles off → there's nothing to detect. Bail before the
        // per-item loop so the task doesn't iterate the library (and show
        // "Detecting intro/credit markers …") when the library has detection
        // disabled. The per-item path also checks these flags, but only after
        // loading each item — this skips the work and the misleading progress.
        var markerFlags = await _mediaRepository.GetProjectedAsync(mediaIds[0],
            m => new { m.Library.EnableIntroDetection, m.Library.EnableCreditsDetection, m.Library.Type });
        if (markerFlags != null && (!markerFlags.Type.DetectsMarkers() || (!markerFlags.EnableIntroDetection && !markerFlags.EnableCreditsDetection)))
        {
            _logger.LogInformation("Skipping intro/credit marker detection for library {LibraryId}: detection is off for this library.", libraryId);
            return;
        }

        var titles = await _mediaRepository.GetDisplayTitlesByIdsAsync(mediaIds);
        var total = mediaIds.Count;
        var count = 0;

        foreach (var id in mediaIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            count++;
            try
            {
                _progress.Report($"Detecting intro/credit markers — {ProgressTitle(titles, id)} ({count}/{total})");
                await TriggerMediaItemSilenceDetectionAsync(id, forceOverride: forceOverride, analyzedBefore: analyzedBefore, cancellationToken: cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Silence detection failed for {MediaItemId}.", id);
            }
        }
    }

    private async Task<bool> RunFileAnalysisAsync(Guid mediaItemId, CancellationToken cancellationToken = default)
    {
        var item = await _mediaRepository.GetForAnalysisAsync(mediaItemId);
        if (item == null || item.MediaParts.Count == 0) return false;

        // Part-level skip guard: only (re)probe parts that were never analyzed or
        // whose file changed on disk (size differs). An unchanged, already-
        // analyzed library isn't re-probed on every scan, but an added or
        // replaced file still gets analyzed.
        await SyncExternalSubtitleTracksAsync(item.MediaParts, cancellationToken);

        var partsToAnalyze = item.MediaParts.Where(PartNeedsAnalysis).ToHashSet();
        if (partsToAnalyze.Count == 0) return false;
        var probed = false;

        var primaryPart = item.MediaParts.First();
        var markersStale = false;
        var timelineChanged = false;
        var thumbnailsStale = false;
        var resolutionChanged = false;
        var overlayFactsBefore = Vora.Application.Posters.OverlayPartFacts.Of(item.MediaParts);
        var probedParts = new Dictionary<Guid, MediaPart>();
        var seriesCanvases = item.BelongsToATvShow() ? await _seriesCanvases.InLibraryAsync(item.LibraryId) : SeriesCanvases.None;
        var showsToRedraw = new HashSet<Guid>();

        foreach (var part in item.MediaParts)
        {
            if (!partsToAnalyze.Contains(part)) continue;
            cancellationToken.ThrowIfCancellationRequested();

            var analysis = await _analyzerService.AnalyzeFileAsync(part.FilePath, cancellationToken);
            if (analysis == null || ProbeFailed(analysis))
            {
                _logger.LogWarning("Could not read {FilePath} for analysis; keeping its existing track data.", part.FilePath);
                continue;
            }
            probed = true;

            var incomingVideo = analysis.VideoTracks.Select(v => new MediaVideoTrack
            { StreamIndex = v.StreamIndex, Codec = v.Codec, CodecTag = v.CodecTag, Profile = v.Profile, HdrType = v.HdrType, DolbyVisionProfile = v.DolbyVisionProfile, BitDepth = v.BitDepth, Bitrate = v.Bitrate, Width = v.Width, Height = v.Height, Rotation = v.Rotation, FrameRate = v.FrameRate, IsDefault = v.IsDefault }).ToList();

            var resolution = PartResolution.Of(part.FilePath, incomingVideo) ?? part.Resolution;
            if (resolution != part.Resolution)
            {
                part.Resolution = resolution;
                resolutionChanged = true;
            }

            var probedBefore = part.LastAnalyzedAt != null || part.Duration != null;
            if (probedBefore && PartTimeline.Unchanged(part, analysis.Duration, incomingVideo))
            {
                _logger.LogInformation("{FilePath} changed on disk but plays the same as before; keeping its markers and preview thumbnails.", part.FilePath);
            }
            else
            {
                markersStale = true;
                timelineChanged |= probedBefore && part == primaryPart;
                if (probedBefore || part.VideoThumbnailSpriteVersion == null)
                {
                    part.VideoThumbnailSpriteVersion = null;
                    thumbnailsStale = true;
                }
            }

            if (analysis.Duration != null && !item.IsLocked("Duration") && (part == primaryPart || item.Analysis?.Duration == null))
            {
                item.Analysis ??= new MediaItemAnalysis { MediaItemId = item.Id };
                item.Analysis.Duration = analysis.Duration;
            }

            _subtitleExtractor.PurgePart(
                Vora.Application.Streaming.StreamManager.ResolveTempDirectory(await _settingsRepo.GetSettingsAsync()),
                part.Id);

            part.FileSizeBytes = analysis.FileSizeBytes;
            part.OverallBitrate = analysis.OverallBitrate;
            part.Duration = analysis.Duration;
            part.LastAnalyzedAt = DateTime.UtcNow;

            var incomingAudio = analysis.AudioTracks.Select(a => new MediaAudioTrack
            { StreamIndex = a.StreamIndex, Codec = a.Codec, Language = a.Language, Channels = a.Channels, Title = a.Title, IsDefault = a.IsDefault }).ToList();

            var incomingSubtitles = analysis.SubtitleTracks.Select(s => new MediaSubtitleTrack
            { StreamIndex = s.StreamIndex, Codec = s.Codec, Language = s.Language, Title = s.Title, IsDefault = s.IsDefault, IsForced = s.IsForced, IsHearingImpaired = s.IsHearingImpaired }).ToList();

            showsToRedraw.UnionWith(await _mediaRepository.SyncMediaTracksAsync(part.Id, incomingVideo, incomingAudio, incomingSubtitles, seriesCanvases));
            probedParts[part.Id] = new MediaPart { Id = part.Id, FilePath = part.FilePath, Resolution = part.Resolution, VideoTracks = incomingVideo, AudioTracks = incomingAudio };
        }

        foreach (var show in showsToRedraw)
        {
            _taskQueueManager.QueueGenerateSeriesOverlaysAwaitingMultiAudio(show);
        }

        if (markersStale) item.MarkersAnalyzedAt = null;
        if (timelineChanged && !item.IsLocked(MarkerLock.Field))
        {
            item.OnlineMarkersCheckedAt = null;
            await _mediaRepository.TreatMarkersAsDetectedAsync(item.Id);
        }
        if (thumbnailsStale) item.VideoThumbnailSpriteVersion = null;

        var overlayFactsAfter = Vora.Application.Posters.OverlayPartFacts.Of(item.MediaParts.Select(part => probedParts.GetValueOrDefault(part.Id) ?? part));
        if (resolutionChanged || overlayFactsAfter != overlayFactsBefore) item.LastOverlayGeneratedAt = null;

        await _mediaRepository.UpdateMediaItemAsync(item);
        if (resolutionChanged && item.MediaParts.Count > 1) await _mediaRepository.SyncItemEditionFromPartsAsync(item.Id);

        await _notifier.NotifyMediaAnalysisUpdatedAsync(mediaItemId);
        return probed;
    }

    public Task AnalyzeMediaFileAsync(Guid mediaItemId, CancellationToken cancellationToken = default) => RunFileAnalysisAsync(mediaItemId, cancellationToken);

    public Task<bool> AnalyzeChangedFileAsync(Guid mediaItemId, CancellationToken cancellationToken = default) => RunFileAnalysisAsync(mediaItemId, cancellationToken);

    private async Task SyncExternalSubtitleTracksAsync(IEnumerable<MediaPart> parts, CancellationToken cancellationToken)
    {
        foreach (var part in parts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _mediaRepository.SyncExternalSubtitleTracksAsync(part.Id, ToExternalTracks(_externalSubtitles.Discover(part.FilePath)));
        }
    }

    private static List<MediaSubtitleTrack> ToExternalTracks(IEnumerable<Vora.Application.Subtitles.ExternalSubtitleFile> found) =>
        found.Select(f => new MediaSubtitleTrack
        {
            ExternalFilePath = f.FilePath,
            Codec = f.Codec,
            Language = f.Language,
            Title = f.Title,
            IsForced = f.IsForced,
            IsHearingImpaired = f.IsSdh,
            IsDefault = false,
        }).ToList();

    private async Task CheckLibraryFilesOnDiskAsync(Guid libraryId, CancellationToken cancellationToken)
    {
        var parts = await _mediaRepository.GetLibraryPartFileStatesAsync(libraryId);
        var folders = parts
            .GroupBy(p => Path.GetDirectoryName(p.FilePath) ?? string.Empty, StringComparer.Ordinal)
            .Where(g => g.Key.Length > 0)
            .ToList();

        var changed = new List<Guid>();
        var checkedFolders = 0;

        foreach (var folder in folders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _progress.Report($"Checking for changed files ({++checkedFolders}/{folders.Count})");

            var files = ListFolder(folder.Key);
            if (files == null) continue;

            var subtitleFiles = files.Keys
                .Where(Vora.Application.Subtitles.ExternalSubtitleNaming.IsSubtitleExtension)
                .Select(name => Path.Join(folder.Key, name))
                .ToList();

            foreach (var part in folder)
            {
                if (!files.TryGetValue(Path.GetFileName(part.FilePath), out var size)) continue;
                if (part.LastAnalyzedAt != null && size != part.FileSizeBytes) changed.Add(part.PartId);

                var found = _externalSubtitles.Match(part.FilePath, subtitleFiles);
                if (!SamePaths(found.Select(f => f.FilePath), part.ExternalSubtitlePaths))
                {
                    await _mediaRepository.SyncExternalSubtitleTracksAsync(part.PartId, ToExternalTracks(found));
                }
            }
        }

        if (changed.Count > 0)
        {
            _logger.LogInformation("{Count} file(s) in library {LibraryId} changed on disk since they were analyzed; re-analyzing them.", changed.Count, libraryId);
            await _mediaRepository.MarkPartsChangedOnDiskAsync(changed);
        }
    }

    private Dictionary<string, long>? ListFolder(string folder)
    {
        try
        {
            var directory = new DirectoryInfo(folder);
            if (!directory.Exists) return null;
            var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var file in directory.EnumerateFiles())
            {
                if (LinkedFiles.SizeOnDisk(file) is long size) sizes[file.Name] = size;
            }
            return sizes;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not list {Folder} while checking for changed files.", folder);
            return null;
        }
    }

    private static bool SamePaths(IEnumerable<string> found, IEnumerable<string> known) =>
        found.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(known);

    private static bool ProbeFailed(MediaAnalysisResult analysis) =>
        analysis.FileSizeBytes == null
        && analysis.Duration == null
        && analysis.VideoTracks.Count == 0
        && analysis.AudioTracks.Count == 0;

    private static bool PartNeedsAnalysis(MediaPart part)
    {
        try
        {
            if (LinkedFiles.SizeOnDisk(part.FilePath) is not long size) return false;
            return part.LastAnalyzedAt == null || size != part.FileSizeBytes;
        }
        catch
        {
            return true;
        }
    }

    public async Task AnalyzeMediaItemMarkersAsync(Guid mediaItemId, bool isEpisode, bool forceOverride, DetectedMarker? fingerprintIntro = null, DateTime? analyzedBefore = null, CancellationToken cancellationToken = default)
    {
        var settings = await _settingsRepo.GetSettingsAsync();
        await RunMediaItemSilenceDetectionAsync(mediaItemId, settings, isEpisode, forceOverride, fingerprintIntro, analyzedBefore, cancellationToken);
    }

    private async Task RunSeasonSilenceDetectionAsync(Guid seasonId, ServerSetting settings, bool forceOverride, DateTime? analyzedBefore, CancellationToken cancellationToken = default)
    {
        var episodeIds = await _mediaRepository.GetEpisodeIdsForSeasonAsync(seasonId);
        if (episodeIds.Count == 0) return;

        var source = await _mediaRepository.GetProjectedAsync(episodeIds[0], m => (MarkerSource?)m.Library.MarkerSource) ?? MarkerSource.ServerDetection;
        var online = MarkerSources.LooksOnline(source);
        if (online)
        {
            await LookUpSeasonOnlineAsync(seasonId, AskedBefore(forceOverride, analyzedBefore), cancellationToken);
            if (source == MarkerSource.OnlineOnly)
            {
                await _mediaRepository.SetSeasonMarkersAnalyzedAtAsync(seasonId, DateTime.UtcNow);
                return;
            }
        }

        // When every episode is already analyzed (or its markers are locked), a
        // non-forced pass has no per-episode work to do — and the season audio-
        // fingerprint decode below would be computed only to be discarded, since
        // each episode short-circuits before it consumes the fingerprint. Skip
        // both the fingerprint decode (the expensive part) and the per-episode
        // fan-out. Finalization still runs so a season whose per-episode detection
        // completed but whose clustering was interrupted last time still gets
        // finalized on a later pass.
        if ((forceOverride && analyzedBefore == null) || await _mediaRepository.SeasonHasPendingMarkerWorkAsync(seasonId, forceOverride ? analyzedBefore : null))
        {
            // Tier 2 — season-relative audio fingerprinting. Runs once up front (it
            // needs every episode together) and yields a per-episode intro marker where
            // the recurring theme is found; each episode's detection then prefers that
            // over the silence/black intro. Failures fall back silently.
            IReadOnlyDictionary<Guid, DetectedMarker> fingerprintIntros;
            try
            {
                fingerprintIntros = await EveryEpisodeKeepsItsIntroAsync(seasonId, episodeIds, online)
                    ? new Dictionary<Guid, DetectedMarker>()
                    : await ComputeSeasonFingerprintIntrosAsync(seasonId, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Season audio-fingerprint pass failed for {SeasonId}; intros fall back to silence/black.", seasonId);
                fingerprintIntros = new Dictionary<Guid, DetectedMarker>();
            }

            // Each episode's FFmpeg pass is independent and CPU-bound, so run several
            // at once — each in its own DI scope (own DbContext) so parallel writes
            // don't share a context — then finalize the season once they've all
            // committed their markers. Mirrors the file-analysis/overlay fan-out.
            var parallelism = ResolveParallelism(settings.AnalyzeConcurrency);
            await Parallel.ForEachAsync(
                episodeIds,
                new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = cancellationToken },
                async (epId, ct) =>
                {
                    try
                    {
                        fingerprintIntros.TryGetValue(epId, out var fingerprintIntro);
                        using var scope = _scopeFactory.CreateScope();
                        var analyzer = scope.ServiceProvider.GetRequiredService<IMediaAnalyzerManager>();
                        await analyzer.AnalyzeMediaItemMarkersAsync(epId, isEpisode: true, forceOverride, fingerprintIntro, analyzedBefore, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Episode silence detection failed for {EpisodeId}.", epId);
                    }
                });

            cancellationToken.ThrowIfCancellationRequested();
        }

        try
        {
            await FinalizeSeasonMarkersAsync(seasonId, settings);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Season marker finalization failed for {SeasonId}.", seasonId);
        }
    }

    // The marker assembler only reads gaps from the intro/recap head window and
    // the credits tail (>= CreditsSearchStartFraction of runtime); the middle is
    // decoded and thrown away. Return the two decode windows so the analyzer can
    // skip that middle. Null when they'd overlap (short item) → one full pass.
    private static (double? HeadEnd, double? TailStart) ComputeDecodeWindows(TimeSpan duration)
    {
        var headEnd = MarkerAssembler.IntroWindow.TotalSeconds + HeadWindowMarginSeconds;
        var tailStart = duration.TotalSeconds * MarkerAssembler.CreditsSearchStartFraction - TailWindowMarginSeconds;

        if (tailStart <= headEnd) return (null, null);
        return (headEnd, tailStart);
    }

    private async Task RunMediaItemSilenceDetectionAsync(Guid mediaItemId, ServerSetting settings, bool isEpisode, bool forceOverride, DetectedMarker? fingerprintIntro = null, DateTime? analyzedBefore = null, CancellationToken cancellationToken = default)
    {
        // One round-trip for the whole skip decision (lock + already-analyzed +
        // per-library toggles) instead of three sequential queries per item —
        // this runs once for every episode in the library, so the round-trip
        // count matters.
        var gate = await _mediaRepository.GetMarkerDetectionGateAsync(mediaItemId);
        if (gate == null) return;

        if (gate.AreMarkersLocked)
        {
            _logger.LogInformation("Skipping silence detection for {MediaItemId}: markers are locked.", mediaItemId);
            return;
        }

        var online = MarkerSources.LooksOnline(gate.MarkerSource);
        if (online && !isEpisode)
        {
            await _onlineMarkers.LookUpAsync(mediaItemId, AskedBefore(forceOverride, analyzedBefore), cancellationToken);
        }
        if (gate.MarkerSource == MarkerSource.OnlineOnly)
        {
            if (gate.MarkersAnalyzedAt == null) await _mediaRepository.SetMarkersAnalyzedAtAsync(mediaItemId, DateTime.UtcNow);
            return;
        }

        bool detectIntro = true, detectCredits = true;
        if (!forceOverride)
        {
            // Skip items already analyzed: a non-forced "Analyze library" or the
            // nightly run only needs to process new/never-analyzed items, so the
            // FFmpeg passes aren't re-run over the whole library every time. A
            // manual per-item/library force re-runs by passing forceOverride.
            if (gate.MarkersAnalyzedAt != null) return;

            detectIntro = gate.DetectsIntro;
            detectCredits = gate.DetectsCredits;
            if (!detectIntro && !detectCredits) return;
        }
        else
        {
            if (gate.MarkersAnalyzedAt >= analyzedBefore) return;

            if (gate.DetectsIntro || gate.DetectsCredits)
            {
                detectIntro = gate.DetectsIntro;
                detectCredits = gate.DetectsCredits;
            }
        }

        var stored = await _mediaRepository.GetMarkersAsync(mediaItemId);
        var kept = OnlineMarkerMerge.KeptFromDetection(stored, online);

        // Paths + duration + stinger flags in one round-trip instead of three.
        // Duration is needed up front now (to size the decode windows and to bail
        // before any FFmpeg when it's missing, rather than decoding then discarding).
        var inputs = await _mediaRepository.GetSilenceDetectionInputsAsync(mediaItemId);
        if (inputs == null || inputs.FilePaths.Count == 0) return;

        var duration = inputs.Duration;
        if (duration == null || duration == TimeSpan.Zero)
        {
            _logger.LogWarning("Skipping marker assembly for {MediaItemId}: no duration available. Run file analysis first.", mediaItemId);
            return;
        }

        var primaryPath = inputs.FilePaths[0];
        var expectsCreditsScenes = !isEpisode && (inputs.HasMidCreditsStinger || inputs.HasPostCreditsStinger);

        detectIntro = detectIntro && kept.All(m => m.Type != MarkerType.Intro);
        detectCredits = detectCredits && (kept.All(m => m.Type != MarkerType.Credits) || expectsCreditsScenes);
        if (!detectIntro && !detectCredits)
        {
            await _mediaRepository.SetMarkersAnalyzedAtAsync(mediaItemId, DateTime.UtcNow);
            return;
        }
        if (!detectIntro) fingerprintIntro = null;

        // Tier 1 — embedded chapters. A release that ships named intro/credits
        // chapters is authoritative and free (a metadata probe, no decode), so use
        // it and skip the FFmpeg passes entirely. Only when chapters can't cover the
        // enabled marker types do we fall through to Tier 3 (silence/black below).
        // Tier 2 (season-relative audio fingerprinting) slots in here in a later build.
        var chapters = await _analyzerService.ReadChaptersAsync(primaryPath, cancellationToken) ?? new List<MediaChapter>();
        var chapterResult = ChapterMarkerMapper.Map(chapters, duration.Value, isEpisode, detectIntro, detectCredits, detectPreview: true);
        if (chapterResult.Covers(detectIntro, detectCredits, expectsCreditsScenes))
        {
            cancellationToken.ThrowIfCancellationRequested();
            _logger.LogInformation("Detected markers for {MediaItemId} from {Count} embedded chapter(s); skipped silence/black decode.", mediaItemId, chapterResult.Markers.Count);
            await PersistMarkersAsync(mediaItemId, chapterResult.Markers, online);
            return;
        }

        // The season fingerprint pass already found this episode's intro, so its
        // silence/black intro would just be superseded. The head is skipped and only
        // the tail decoded for credits/preview — unless a "Previously on" subtitle
        // line was found, when only the stretch before the intro is decoded to find
        // where the recap ends.
        var useFingerprintIntro = detectIntro && fingerprintIntro != null;
        var knownIntro = useFingerprintIntro ? fingerprintIntro : null;
        var recapCueStart = isEpisode && detectIntro && !chapterResult.Markers.Any(m => m.Type == MarkerType.Recap)
            ? await FindRecapCueAsync(mediaItemId, primaryPath, knownIntro, cancellationToken)
            : null;
        var decodeBeforeIntro = knownIntro is not null && recapCueStart is not null;

        var meanDb = await _analyzerService.ProbeMeanVolumeDbAsync(primaryPath, cancellationToken);
        var threshold = meanDb.HasValue
            ? meanDb.Value + settings.SilenceThresholdOffsetDb
            : -40d;
        var minSilence = isEpisode ? settings.SilenceMinDurationEpisodeSec : settings.SilenceMinDurationMovieSec;

        var (headEnd, tailStart) = ComputeDecodeWindows(duration.Value);

        var parameters = new SilenceDetectionParameters
        {
            NoiseThresholdDb = threshold,
            MinSilenceDurationSec = minSilence,
            MinBlackFrameDurationSec = settings.BlackFrameMinDurationSec,
            HeadWindowEndSeconds = decodeBeforeIntro && knownIntro is { } intro && headEnd is { } end ? Math.Min(end, intro.Start.TotalSeconds) : headEnd,
            TailWindowStartSeconds = tailStart,
            SkipHeadWindow = !detectIntro || (useFingerprintIntro && !decodeBeforeIntro),
            SkipTailWindow = !detectCredits,
            HardwareDecoder = settings.UseHardwareAcceleration && settings.AnalyzeUseHardwareDecode
                ? await _hardware.ResolveAsync(settings.HardwareAccelerationType, settings.HardwareTranscodingDevice, cancellationToken)
                : null
        };

        var detection = await _analyzerService.AnalyzeSilenceDetectionsAsync(primaryPath, parameters, cancellationToken);

        // If cancelled mid-run the FFmpeg process was killed, so the detection is
        // partial — don't persist markers from it.
        cancellationToken.ThrowIfCancellationRequested();

        var assemblerInput = new MarkerAssemblerInput
        {
            Duration = duration.Value,
            SilenceIntervals = detection.SilenceIntervals,
            BlackIntervals = detection.BlackIntervals,
            ExpectsMidCreditsStinger = inputs.HasMidCreditsStinger,
            ExpectsPostCreditsStinger = inputs.HasPostCreditsStinger,
            IsEpisode = isEpisode,
            DetectIntro = detectIntro && !useFingerprintIntro,
            DetectCredits = detectCredits,
            PictureSamples = detection.PictureSamples,
            ChapterStarts = chapterResult.ChapterStarts,
            RecapCueStart = recapCueStart,
            KnownIntroStart = knownIntro?.Start
        };
        var assembled = _markerAssembler.Assemble(assemblerInput);

        // Precedence: chapters (already resolved above when they fully covered) win
        // per type, then the season fingerprint intro, then silence/black. The
        // fingerprint only supplies a better intro; recap/credits/preview/scenes
        // still come from chapters or silence/black.
        var merged = MarkerMerge.Resolve(chapterResult.Markers, fingerprintIntro, assembled, detectIntro);
        if (expectsCreditsScenes && detectCredits && !merged.Any(m => m.Type == MarkerType.CreditsScene))
        {
            LogMissingCreditsScene(mediaItemId, inputs.HasMidCreditsStinger, inputs.HasPostCreditsStinger, assemblerInput, merged);
        }
        await PersistMarkersAsync(mediaItemId, merged, online);
    }

    private void LogMissingCreditsScene(Guid mediaItemId, bool mid, bool post, MarkerAssemblerInput input, List<DetectedMarker> markers)
    {
        var creditsStart = markers.FirstOrDefault(m => m.Type == MarkerType.Credits)?.Start
            ?? TimeSpan.FromSeconds(input.Duration.TotalSeconds * MarkerAssembler.CreditsSearchStartFraction);
        var from = creditsStart > CreditsSceneLogLeadIn ? creditsStart - CreditsSceneLogLeadIn : TimeSpan.Zero;
        var listed = mid && post ? "during and after the credits" : mid ? "during the credits" : "after the credits";
        _logger.LogInformation(
            "Found no credits scene in {MediaItemId}, though its metadata lists one {Listed}. Credits start {CreditsStart}. What the analyzer saw from {From}: {Tail}",
            mediaItemId, listed, creditsStart.ToString(@"h\:mm\:ss"), from.ToString(@"h\:mm\:ss"), MarkerAssembler.DescribeTail(input, from));
    }

    private async Task<TimeSpan?> FindRecapCueAsync(Guid mediaItemId, string primaryPath, DetectedMarker? knownIntro, CancellationToken cancellationToken)
    {
        var targets = await _mediaRepository.GetSubtitleExtractionTargetsForItemAsync(mediaItemId) ?? new List<SubtitleExtractionTargetDto>();
        var track = RecapCues.PickTrack(targets.Where(t => t.FilePath == primaryPath).SelectMany(t => t.Tracks));
        if (track == null) return null;

        var window = knownIntro is { } intro && intro.Start < RecapCues.SearchWindow ? intro.Start : RecapCues.SearchWindow;
        if (window <= TimeSpan.Zero) return null;

        var cues = await _analyzerService.ReadSubtitleCuesAsync(primaryPath, track.ExternalFilePath, track.StreamIndex, window.TotalSeconds, cancellationToken)
            ?? Array.Empty<SubtitleCue>();
        var cueStart = RecapCues.FirstRecapCueStart(cues, window);
        if (cueStart is { } found)
        {
            _logger.LogInformation("Found a recap line at {Seconds:0.0}s in the subtitles of {MediaItemId}.", found.TotalSeconds, mediaItemId);
        }
        return cueStart;
    }

    private async Task<IReadOnlyDictionary<Guid, DetectedMarker>> ComputeSeasonFingerprintIntrosAsync(Guid seasonId, CancellationToken cancellationToken)
    {
        var empty = (IReadOnlyDictionary<Guid, DetectedMarker>)new Dictionary<Guid, DetectedMarker>();

        var inputs = await _mediaRepository.GetSeasonFingerprintInputsAsync(seasonId) ?? new List<Vora.Application.Media.Dtos.FingerprintInputDto>();
        var valid = inputs
            .Where(i => !string.IsNullOrEmpty(i.FilePath) && i.Duration is { } d && d > TimeSpan.Zero)
            .ToList();
        if (valid.Count < FingerprintMinSeasonEpisodes) return empty;

        var cached = await _mediaRepository.GetAudioFingerprintsForEpisodesAsync(valid.Select(v => v.MediaItemId).ToList());
        var workingDirectory = ResolveFingerprintWorkingDirectory();

        var fingerprints = new List<EpisodeFingerprint>();
        foreach (var episode in valid)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var identity = ComputeFileIdentity(episode.FilePath!);
            uint[]? points = null;
            double pointDuration = 0;

            if (cached.TryGetValue(episode.MediaItemId, out var stored)
                && stored.HeadFingerprint is { Length: > 0 }
                && stored.FileIdentity == identity)
            {
                points = DeserializeFingerprint(stored.HeadFingerprint);
                pointDuration = stored.HeadPointDurationSeconds;
            }
            else
            {
                var windowSeconds = Math.Min(FingerprintHeadWindowMinutes * 60, episode.Duration!.Value.TotalSeconds);
                var extracted = await _analyzerService.ExtractAudioFingerprintAsync(episode.FilePath!, 0, windowSeconds, workingDirectory, cancellationToken);
                if (extracted == null || extracted.Points.Length == 0) continue;

                points = extracted.Points;
                pointDuration = extracted.PointDurationSeconds;
                await _mediaRepository.SaveAudioFingerprintAsync(episode.MediaItemId, SerializeFingerprint(points), pointDuration, identity);
            }

            if (points == null || pointDuration <= 0) continue;

            fingerprints.Add(new EpisodeFingerprint
            {
                MediaItemId = episode.MediaItemId,
                Points = points,
                PointDurationSeconds = pointDuration,
                Duration = episode.Duration!.Value
            });
        }

        if (fingerprints.Count < FingerprintMinSeasonEpisodes) return empty;
        return _audioIntroDetector.DetectIntros(fingerprints, FingerprintOptions);
    }

    private string ResolveFingerprintWorkingDirectory()
    {
        return StorageRoots.AudioFingerprints(_storagePaths.Value);
    }

    private static string ComputeFileIdentity(string filePath)
    {
        try
        {
            var info = new FileInfo(filePath);
            return $"{filePath}|{info.Length}";
        }
        catch
        {
            return filePath;
        }
    }

    private static byte[] SerializeFingerprint(uint[] points)
    {
        var bytes = new byte[points.Length * sizeof(uint)];
        Buffer.BlockCopy(points, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private static uint[] DeserializeFingerprint(byte[] bytes)
    {
        var points = new uint[bytes.Length / sizeof(uint)];
        Buffer.BlockCopy(bytes, 0, points, 0, points.Length * sizeof(uint));
        return points;
    }

    private async Task PersistMarkersAsync(Guid mediaItemId, List<DetectedMarker> assembled, bool keepOnline)
    {
        var stored = await _mediaRepository.GetMarkersAsync(mediaItemId);
        var detected = assembled.Select(m => new MediaItemMarker
        {
            MediaItemId = mediaItemId,
            Type = m.Type,
            Start = m.Start,
            End = m.End,
            Order = m.Order,
            Origin = MarkerOrigin.Detected
        }).ToList();

        var markers = OnlineMarkerMerge.WithDetected(stored, detected, keepOnline);
        await _mediaRepository.ReplaceMarkersAsync(mediaItemId, markers);
        await _notifier.NotifyMediaAnalysisUpdatedAsync(mediaItemId);
    }

    private async Task FinalizeSeasonMarkersAsync(Guid seasonId, ServerSetting settings)
    {
        var seasonMarkers = await _mediaRepository.GetMarkersForSeasonAsync(seasonId);
        if (seasonMarkers.Count == 0) return;

        var episodesById = seasonMarkers
            .GroupBy(m => m.MediaItemId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var tolerance = TimeSpan.FromSeconds(settings.EpisodeIntroClusterToleranceSec);
        var minAgreementPct = settings.EpisodeIntroClusterMinAgreementPct;

        var introEnds = episodesById.Values
            .Select(ms => ms.FirstOrDefault(m => m.Type == MarkerType.Intro && m.Origin == MarkerOrigin.Detected))
            .Where(m => m != null)
            .Select(m => m!.End)
            .OrderBy(t => t)
            .ToList();

        TimeSpan? canonicalIntroEnd = ClusterMedian(introEnds, tolerance, minAgreementPct);

        var creditsStarts = episodesById.Values
            .Select(ms => ms.FirstOrDefault(m => m.Type == MarkerType.Credits && m.Origin == MarkerOrigin.Detected))
            .Where(m => m != null)
            .Select(m => m!.Start)
            .OrderBy(t => t)
            .ToList();

        TimeSpan? canonicalCreditsStart = ClusterMedian(creditsStarts, tolerance, minAgreementPct);

        if (canonicalIntroEnd == null && canonicalCreditsStart == null) return;

        foreach (var (episodeId, markers) in episodesById)
        {
            var changed = false;

            if (canonicalIntroEnd != null)
            {
                var intro = markers.FirstOrDefault(m => m.Type == MarkerType.Intro && m.Origin == MarkerOrigin.Detected);
                if (intro != null && WithinCluster(intro.End, canonicalIntroEnd.Value, tolerance) && intro.End != canonicalIntroEnd.Value)
                {
                    intro.End = canonicalIntroEnd.Value;
                    changed = true;
                }
            }

            if (canonicalCreditsStart != null)
            {
                var credits = markers.FirstOrDefault(m => m.Type == MarkerType.Credits && m.Origin == MarkerOrigin.Detected);
                if (credits != null && WithinCluster(credits.Start, canonicalCreditsStart.Value, tolerance) && credits.Start != canonicalCreditsStart.Value)
                {
                    credits.Start = canonicalCreditsStart.Value;
                    changed = true;
                }
            }

            if (changed && !await _mediaRepository.AreMarkersLockedAsync(episodeId))
            {
                await _mediaRepository.ReplaceMarkersAsync(episodeId, markers);
                await _notifier.NotifyMediaAnalysisUpdatedAsync(episodeId);
            }
        }
    }

    private static DateTime? AskedBefore(bool forceOverride, DateTime? analyzedBefore) =>
        forceOverride ? analyzedBefore ?? DateTime.UtcNow : null;

    private async Task LookUpSeasonOnlineAsync(Guid seasonId, DateTime? askedBefore, CancellationToken cancellationToken)
    {
        foreach (var episodeId in await _mediaRepository.GetSeasonEpisodesToLookUpOnlineAsync(seasonId, askedBefore))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var outcome = await _onlineMarkers.LookUpAsync(episodeId, askedBefore, cancellationToken);
            if (outcome == OnlineMarkerOutcome.Unavailable) break;
        }
    }

    private async Task<bool> EveryEpisodeKeepsItsIntroAsync(Guid seasonId, IReadOnlyList<Guid> episodeIds, bool keepOnline)
    {
        var withKeptIntro = OnlineMarkerMerge.KeptFromDetection(await _mediaRepository.GetMarkersForSeasonAsync(seasonId), keepOnline)
            .Where(m => m.Type == MarkerType.Intro)
            .Select(m => m.MediaItemId)
            .ToHashSet();
        return episodeIds.All(withKeptIntro.Contains);
    }

    private static TimeSpan? ClusterMedian(List<TimeSpan> values, TimeSpan tolerance, int minAgreementPct)
    {
        if (values.Count == 0) return null;
        var median = values[values.Count / 2];
        var inCluster = values.Count(v => WithinCluster(v, median, tolerance));
        var pct = (inCluster * 100) / values.Count;
        return pct >= minAgreementPct ? median : (TimeSpan?)null;
    }

    private static bool WithinCluster(TimeSpan candidate, TimeSpan center, TimeSpan tolerance)
    {
        var delta = candidate > center ? candidate - center : center - candidate;
        return delta <= tolerance;
    }
}
