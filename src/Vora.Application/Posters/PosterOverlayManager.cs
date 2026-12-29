using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp;
using Vora.Application.Artwork;
using Vora.Application.FileSystem;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Media;
using Vora.Plugins;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Posters;

public interface IPosterOverlayManager
{
    Task<bool> RunLibraryOverlaySyncAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task<bool> RunQueuedLibraryOverlaySyncAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task<bool> GenerateOverlaysForMediaAsync(Guid mediaItemId, CancellationToken cancellationToken = default);
    Task<List<Guid>> GenerateOverlaysForShowSeasonsAsync(Guid showId, CancellationToken cancellationToken = default);
    Task<List<Guid>> GenerateOverlaysForShowEpisodesAsync(Guid showId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Guid>> GenerateSeriesOverlaysAwaitingMultiAudioAsync(Guid showId, CancellationToken cancellationToken = default);
    Task<bool> HasPendingOverlayWorkAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task<bool> HasOverlaysFromAnOlderLayoutAsync();
    Task<int> SweepOrphanedOverlayFilesAsync(CancellationToken cancellationToken = default);
}

public class PosterOverlayManager : IPosterOverlayManager
{
    private readonly IMediaRepository _mediaRepo;
    private readonly IOverlayTemplateRepository _templateRepo;
    private readonly IEnumerable<IOverlayProvider> _providers;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ITaskProgressReporter _progress;
    private readonly Vora.Application.Artwork.IArtworkThumbnailService _thumbnails;
    private readonly Vora.Application.Artwork.ILocalArtworkLocator _localArtwork;
    private readonly IMemoryCache _cache;
    private readonly PosterOverlayGate _gate;
    private readonly ITaskQueueManager _taskQueue;
    private readonly ILogger<PosterOverlayManager> _logger;
    private readonly string _overlayDirectory;
    private readonly string _originalArtworkCacheDir;

    private readonly IServiceScopeFactory _scopeFactory;
    private static readonly TimeSpan OrphanGracePeriod = TimeSpan.FromMinutes(10);
    private const int OriginalArtworkCacheNameMaxBytes = 255;
    private static readonly TimeSpan FailedDownloadRetryDelay = TimeSpan.FromHours(1);
    private static readonly TimeSpan RetryAfterTheFailureExpires = TimeSpan.FromMinutes(1);
    private const int RetriesAfterFailingForNow = 3;
    private static readonly TimeSpan FailuresForNowRemembered = TimeSpan.FromDays(1);

    public PosterOverlayManager(
        IMediaRepository mediaRepo,
        IOverlayTemplateRepository templateRepo,
        IEnumerable<IOverlayProvider> providers,
        IOptions<StoragePathsOptions> storagePaths,
        IHttpClientFactory httpClientFactory,
        ITaskProgressReporter progress,
        Vora.Application.Artwork.IArtworkThumbnailService thumbnails,
        Vora.Application.Artwork.ILocalArtworkLocator localArtwork,
        IServiceScopeFactory scopeFactory,
        IMemoryCache cache,
        PosterOverlayGate gate,
        ITaskQueueManager taskQueue,
        ILogger<PosterOverlayManager> logger)
    {
        _mediaRepo = mediaRepo;
        _templateRepo = templateRepo;
        _providers = providers;
        _httpClientFactory = httpClientFactory;
        _progress = progress;
        _thumbnails = thumbnails;
        _localArtwork = localArtwork;
        _scopeFactory = scopeFactory;
        _cache = cache;
        _gate = gate;
        _taskQueue = taskQueue;
        _logger = logger;

        _overlayDirectory = StorageRoots.CustomArtwork(storagePaths.Value);
        if (!Directory.Exists(_overlayDirectory)) Directory.CreateDirectory(_overlayDirectory);

        _originalArtworkCacheDir = StorageRoots.OriginalArtworkCache(storagePaths.Value);
        if (!Directory.Exists(_originalArtworkCacheDir)) Directory.CreateDirectory(_originalArtworkCacheDir);
    }

    public async Task<bool> HasOverlaysFromAnOlderLayoutAsync()
    {
        var activeProvider = _providers.FirstOrDefault();
        return activeProvider != null && await _mediaRepo.AnyOverlayFromAnotherLayoutAsync(activeProvider.LayoutVersion);
    }

    public async Task<bool> HasPendingOverlayWorkAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        if (await _templateRepo.AnyTemplateExistsForLibraryAsync(libraryId)) return true;

        return await _mediaRepo.AnyItemHasOverlayAppliedAsync(libraryId);
    }

    public async Task<int> SweepOrphanedOverlayFilesAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_overlayDirectory)) return 0;

        var newerThan = DateTime.UtcNow - OrphanGracePeriod;
        var referenced = await _mediaRepo.GetReferencedOverlayFileNamesAsync();

        var deleted = 0;
        foreach (var path in Directory.EnumerateFiles(_overlayDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var fileName = System.IO.Path.GetFileName(path);
            if (!fileName.Contains(OverlayAddress.Marker, StringComparison.Ordinal)) continue;
            if (referenced.Contains(fileName)) continue;

            try
            {
                if (File.GetLastWriteTimeUtc(path) > newerThan) continue;
                File.Delete(path);
                deleted++;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to delete orphaned overlay file at {Path}.", path);
                continue;
            }

            _thumbnails.RemoveThumbnailsForSource($"{OverlayAddress.Prefix}{fileName}");
        }

        if (deleted > 0)
        {
            _logger.LogInformation("Swept {Count} orphaned poster-overlay file(s) from {Directory}.", deleted, _overlayDirectory);
        }

        return deleted;
    }

    public async Task<bool> RunLibraryOverlaySyncAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        var synced = true;
        foreach (var library in await LibrariesOfAsync(libraryId))
        {
            using var drawing = await _gate.EnterAsync(library, cancellationToken);
            synced &= await SyncLibraryOverlaysAsync(library, cancellationToken);
        }
        return synced;
    }

    public async Task<bool> RunQueuedLibraryOverlaySyncAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        var synced = true;
        foreach (var library in await LibrariesOfAsync(libraryId))
        {
            using var drawing = _gate.EnterOrRunWhenFree(library, () => _taskQueue.QueueGenerateLibraryPosterOverlays(library), cancellationToken);
            if (drawing is null) continue;
            synced &= await SyncLibraryOverlaysAsync(library, cancellationToken);
        }
        return synced;
    }

    private async Task<IReadOnlyList<Guid>> LibrariesOfAsync(Guid libraryId) =>
        libraryId == Guid.Empty ? await _mediaRepo.GetVideoLibraryIdsAsync() : [libraryId];

    private async Task<bool> SyncLibraryOverlaysAsync(Guid libraryId, CancellationToken cancellationToken)
    {
        var layoutVersion = _providers.FirstOrDefault()?.LayoutVersion ?? 0;
        var templates = OverlayLayouts.InEffect(await _templateRepo.GetAllTemplatesAsync(), libraryId);

        var updatedAtByType = OverlayLayouts.UpdatedAtByType(templates);
        await _mediaRepo.ClearPlainOverlayStampsAsync(libraryId, updatedAtByType.Keys);

        if (!templates.Any())
        {
            var itemsToRevert = await _mediaRepo.GetItemsPendingOverlayGenerationAsync(libraryId, updatedAtByType, layoutVersion);
            foreach (var item in itemsToRevert.Where(m => m.Loaded.HasOverlay))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    await RevertToOriginalPosterAsync(scope.ServiceProvider.GetRequiredService<IMediaRepository>(), item);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to revert the overlay for {Title} ({MediaItemId}).", item.Title, item.Id);
                }
            }
            return true;
        }

        var activeProvider = _providers.FirstOrDefault();
        if (activeProvider == null) return false;

        var typesWithoutTheTag = updatedAtByType.Keys
            .Where(type => !OverlayLayouts.DrawnOn(templates, type, OverlayAudioLanguages.ElementType))
            .ToList();
        await _mediaRepo.AdoptLayoutVersionAsync(libraryId, layoutVersion, typesWithoutTheTag);

        var itemsToProcess = await _mediaRepo.GetItemsPendingOverlayGenerationAsync(libraryId, updatedAtByType, layoutVersion);

        // Overlay generation downloads a poster + composites with ImageSharp per
        // item, so run several at once. Each item enriches in its own scope
        // (GenerateOverlaysForMediaAsync loads + saves in a fresh DbContext), and
        // items are independent (distinct rows + distinct output files).
        var total = itemsToProcess.Count;
        var done = 0;
        var parallelism = Math.Clamp(Environment.ProcessorCount, 2, 6);
        await Parallel.ForEachAsync(
            itemsToProcess,
            new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = cancellationToken },
            async (item, ct) =>
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var overlay = scope.ServiceProvider.GetRequiredService<IPosterOverlayManager>();
                    await overlay.GenerateOverlaysForMediaAsync(item.Id, ct);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to generate overlay for {Title} ({MediaItemId}).", item.Title, item.Id);
                }

                var n = Interlocked.Increment(ref done);
                _progress.Report($"Overlaying {item.Title} ({n}/{total})");
            });

        return true;
    }

    // A season's overlay draws the show's ratings it has none of its own for
    // (OverlayRatings.OrShows), so redrawing one show redraws its seasons after
    // it. Returns the seasons, for the clients to reload; none for anything that
    // isn't a show. The library pass doesn't use this: it reaches the seasons
    // itself, and MarkSeasonOverlaysStaleAsync sends them to it.
    public async Task<List<Guid>> GenerateOverlaysForShowSeasonsAsync(Guid showId, CancellationToken cancellationToken = default)
    {
        var seasonIds = await _mediaRepo.GetSeasonIdsOfShowAsync(showId);
        foreach (var seasonId in seasonIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await GenerateOverlaysForMediaAsync(seasonId, cancellationToken);
        }
        return seasonIds;
    }

    public async Task<List<Guid>> GenerateOverlaysForShowEpisodesAsync(Guid showId, CancellationToken cancellationToken = default)
    {
        if (await _mediaRepo.GetProjectedAsync(showId, m => (Guid?)m.LibraryId) is not Guid libraryId) return [];

        var allTemplates = await TemplatesToDrawWithAsync();
        if (!OverlayLayouts.HasLayout(OverlayLayouts.For(OverlayLayouts.InEffect(allTemplates.Templates, libraryId), nameof(Episode)))) return [];

        var episodeIds = await _mediaRepo.GetEpisodeIdsForShowAsync(showId);
        foreach (var episodeId in episodeIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await GenerateOverlaysForMediaAsync(episodeId, allTemplates, cancellationToken);
        }
        return episodeIds;
    }

    public async Task<IReadOnlyList<Guid>> GenerateSeriesOverlaysAwaitingMultiAudioAsync(Guid showId, CancellationToken cancellationToken = default)
    {
        var libraries = (await _mediaRepo.GetSeriesPostersAwaitingOverlayAsync(showId)).Select(poster => poster.LibraryId).Distinct().ToList();
        var drawn = new List<Guid>();
        foreach (var libraryId in libraries)
        {
            if (!SeriesCanvases.InLibrary(await _templateRepo.GetAllTemplatesAsync(), libraryId).Any) continue;

            using var drawing = _gate.EnterOrRunWhenFree(libraryId, () => _taskQueue.QueueGenerateSeriesOverlaysAwaitingMultiAudio(showId), cancellationToken);
            if (drawing is null) continue;

            var allTemplates = await TemplatesToDrawWithAsync();
            var canvases = SeriesCanvases.InLibrary(allTemplates.Templates, libraryId);
            var awaiting = (await _mediaRepo.GetSeriesPostersAwaitingOverlayAsync(showId))
                .Where(poster => poster.LibraryId == libraryId && (poster.IsShow ? canvases.Shows : canvases.Seasons));
            foreach (var poster in awaiting)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (await GenerateOverlaysForMediaAsync(poster.Id, allTemplates, cancellationToken) == OverlayRun.Changed) drawn.Add(poster.Id);
            }
        }

        return drawn;
    }

    public async Task<bool> GenerateOverlaysForMediaAsync(Guid mediaItemId, CancellationToken cancellationToken = default) =>
        await GenerateOverlaysForMediaAsync(mediaItemId, null, cancellationToken) != OverlayRun.Failed;

    private enum OverlayRun { Changed, Unchanged, Failed }

    private sealed record TemplatesToDraw(List<Vora.Domain.Entities.Posters.OverlayTemplate> Templates, DateTime DrawnAt);

    private async Task<TemplatesToDraw> TemplatesToDrawWithAsync()
    {
        var drawnAt = PosterOverlayState.StampNow();
        return new TemplatesToDraw(await _templateRepo.GetAllTemplatesAsync(), drawnAt);
    }

    private async Task<OverlayRun> GenerateOverlaysForMediaAsync(Guid mediaItemId, TemplatesToDraw? allTemplates, CancellationToken cancellationToken)
    {
        var drawnAt = allTemplates?.DrawnAt ?? PosterOverlayState.StampNow();
        var item = await _mediaRepo.GetForPosterOverlayAsync(mediaItemId);
        if (item == null) return OverlayRun.Failed;

        var templates = OverlayLayouts.InEffect(allTemplates?.Templates ?? await _templateRepo.GetAllTemplatesAsync(), item.LibraryId);

        if (!templates.Any()) return OverlayRun.Unchanged;

        var activeProvider = _providers.FirstOrDefault();
        if (activeProvider == null) return OverlayRun.Failed;

        try
        {
            return await ProcessSingleItemAsync(item, templates, activeProvider, drawnAt, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Failed to generate overlay for {MediaItemId}.", item.Id);
            return OverlayRun.Failed;
        }
    }

    private async Task<OverlayRun> ProcessSingleItemAsync(MediaItem item, IEnumerable<Vora.Domain.Entities.Posters.OverlayTemplate> templates, IOverlayProvider activeProvider, DateTime drawnAt, CancellationToken cancellationToken)
    {
        var loaded = PosterOverlayState.Of(item);
        string mediaType = item switch
        {
            Movie => "Movie",
            TvShow => "TvShow",
            Season => "Season",
            Episode => "Episode",
            _ => item.GetType().Name
        };

        var template = OverlayLayouts.For(templates, mediaType);

        if (!OverlayLayouts.HasLayout(template))
        {
            if (!loaded.HasOverlay) return await UndrawableAsync(item, loaded);

            return await RevertToOriginalPosterAsync(_mediaRepo, new PendingOverlay(item.Id, item.Title, loaded))
                ? OverlayRun.Changed
                : OverlayRun.Unchanged;
        }

        if (item.MissingSince != null) return OverlayRun.Unchanged;

        if (string.IsNullOrEmpty(item.OriginalPosterUrl))
        {
            item.OriginalPosterUrl = item.PosterUrl;
        }

        if (string.IsNullOrEmpty(item.OriginalPosterUrl)) return await UndrawableAsync(item, loaded);

        var source = await EnsureLocalArtworkAsync(item.OriginalPosterUrl, cancellationToken);
        var physicalSourcePath = source.Path;

        if (string.IsNullOrEmpty(physicalSourcePath) || !File.Exists(physicalSourcePath)) return await UndrawableAsync(item, loaded, source.Failure);

        var parts = OverlayPartFacts.Of(item.MediaParts);

        string? actualContentRating = item.ContentRating ?? await _mediaRepo.GetParentContentRatingAsync(item.Id);

        var ratings = OverlayRatings.Of(item);
        if (item is Season season && await _mediaRepo.GetOverlayRatingsAsync(season.TvShowId) is { } showRatings)
        {
            ratings = ratings.OrShows(showRatings);
        }

        bool? seriesMultiAudio = !item.CanHavePlayableParts() && OverlayLayouts.Draws(template, OverlayAudioLanguages.ElementType)
            ? await SeriesHasMultipleAudioAsync(item)
            : null;
        var hasMultipleAudio = seriesMultiAudio ?? parts.HasMultipleAudio;

        var dto = new OverlayMediaDto
        {
            Id = item.Id,
            MediaType = mediaType,
            ContentRating = actualContentRating,
            Resolution = parts.Resolution,
            VideoFormat = parts.VideoFormat,
            AudioCodec = parts.AudioCodec,
            HasStinger = item.HasMidCreditsStinger || item.HasPostCreditsStinger,
            HasMultipleAudio = hasMultipleAudio,
            Edition = item.Edition,
            ServerAdminRating = ratings.ServerAdminRating,
            ThirdPartyRating1Name = ratings.Rating1Name,
            ThirdPartyRating1 = ratings.Rating1,
            ThirdPartyRating2Name = ratings.Rating2Name,
            ThirdPartyRating2 = ratings.Rating2,
            PosterUrl = item.PosterUrl,
            OriginalPosterUrl = item.OriginalPosterUrl
        };

        string generated;
        try
        {
            generated = await activeProvider.GenerateOverlayAsync(dto, physicalSourcePath, template.ConfigurationJson, _overlayDirectory, cancellationToken);
        }
        catch (ImageFormatException ex) when (source.Cached)
        {
            if (await ReadsAsImageAsync(physicalSourcePath, cancellationToken) != false)
            {
                _logger.LogError(ex, "Failed to draw the overlay for {Title} ({MediaItemId}) from {Source}.", item.Title, item.Id, item.OriginalPosterUrl);
            }
            else
            {
                ForgetCachedOriginal(physicalSourcePath);
                _logger.LogWarning("The saved copy of {Source} for {Title} ({MediaItemId}) is not an image Vora can read ({Problem}); it is downloaded again on the next try.", item.OriginalPosterUrl, item.Title, item.Id, ex.Message);
            }
            await UndrawableAsync(item, loaded, SourceFailure.ForNow);
            return OverlayRun.Failed;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Failed to draw the overlay for {Title} ({MediaItemId}) from {Source}.", item.Title, item.Id, item.OriginalPosterUrl);
            await UndrawableAsync(item, loaded, SourceFailure.ForNow);
            return OverlayRun.Failed;
        }
        var newPosterUrl = string.Equals(generated, physicalSourcePath, StringComparison.Ordinal) ? item.OriginalPosterUrl : generated;

        var drawn = new PosterOverlayState(newPosterUrl, item.OriginalPosterUrl, drawnAt, activeProvider.LayoutVersion);
        if (!await _mediaRepo.SetPosterOverlayAsync(new PosterOverlayWrite(item.Id, loaded, drawn)))
        {
            _logger.LogInformation("The overlay drawn for {Title} ({MediaItemId}) was not saved: its poster or overlay changed while it was drawn, because another draw or another change was saved first.", item.Title, item.Id);
            return OverlayRun.Unchanged;
        }
        _cache.Remove(FailedForNowKey(item.Id));

        var posterChanged = !string.Equals(newPosterUrl, loaded.PosterUrl, StringComparison.Ordinal);
        if (posterChanged)
        {
            CleanupOldOverlay(loaded.PosterUrl, item.OriginalPosterUrl);
        }

        if (seriesMultiAudio is bool drawnVerdict && await SeriesHasMultipleAudioAsync(item) != drawnVerdict
            && await _mediaRepo.SetPosterOverlayAsync(new PosterOverlayWrite(item.Id, drawn, drawn with { LastOverlayGeneratedAt = null })))
        {
            _taskQueue.QueueGenerateSeriesOverlaysAwaitingMultiAudio(item is Season drawnSeason ? drawnSeason.TvShowId : item.Id);
        }

        return posterChanged ? OverlayRun.Changed : OverlayRun.Unchanged;
    }

    private async Task<OverlayRun> UndrawableAsync(MediaItem item, PosterOverlayState loaded, SourceFailure failure = SourceFailure.Lasting)
    {
        if (loaded.LastOverlayGeneratedAt != null)
        {
            await _mediaRepo.SetPosterOverlayAsync(new PosterOverlayWrite(item.Id, loaded, loaded with { LastOverlayGeneratedAt = null }));
        }
        if (failure != SourceFailure.Lasting) RetryLibraryLater(item, failure == SourceFailure.ForNow);
        return OverlayRun.Unchanged;
    }

    private void RetryLibraryLater(MediaItem item, bool triedNow)
    {
        var key = FailedForNowKey(item.Id);
        var failures = (_cache.TryGetValue(key, out int earlier) ? earlier : 0) + (triedNow ? 1 : 0);
        if (triedNow) _cache.Set(key, failures, FailuresForNowRemembered);
        if (failures > RetriesAfterFailingForNow)
        {
            if (triedNow) _logger.LogWarning("The overlay for {Title} ({MediaItemId}) has failed {Failures} times in a row; it waits for its library's next overlay pass.", item.Title, item.Id, failures);
            return;
        }

        var libraryId = item.LibraryId;
        if (_gate.RunLater(libraryId, FailedDownloadRetryDelay + RetryAfterTheFailureExpires, services => services.GetRequiredService<ITaskQueueManager>().QueueGenerateLibraryPosterOverlays(libraryId)))
        {
            _logger.LogInformation("The overlay pass of library {LibraryId} runs again in about {Delay} for the posters that could not be drawn for now.", libraryId, InWords(FailedDownloadRetryDelay));
        }
    }

    private static string FailedForNowKey(Guid mediaItemId) => $"overlay-failed-for-now:{mediaItemId}";

    private enum SourceFailure
    {
        Lasting,
        ForNow,
        WaitingToRetry
    }

    private readonly record struct OverlaySource(string Path, SourceFailure Failure, bool Cached = false)
    {
        public static OverlaySource Missing => new(string.Empty, SourceFailure.Lasting);
        public static OverlaySource At(string path) => new(path, SourceFailure.Lasting);
        public static OverlaySource CachedAt(string path) => new(path, SourceFailure.Lasting, Cached: true);
        public static OverlaySource Unreachable(bool forNow) => new(string.Empty, forNow ? SourceFailure.ForNow : SourceFailure.Lasting);
        public static OverlaySource Waiting(bool forNow) => new(string.Empty, forNow ? SourceFailure.WaitingToRetry : SourceFailure.Lasting);
    }

    private sealed record FailedDownload(DateTime RetryAfter, bool ForNow);

    private async Task<bool> SeriesHasMultipleAudioAsync(MediaItem item)
    {
        var series = OverlayAudioLanguages.Series(await _mediaRepo.GetSeriesAudioTracksAsync(item.Id));
        return item is Season ? series.Seasons.Contains(item.Id) : series.Show;
    }

    private async Task<OverlaySource> EnsureLocalArtworkAsync(string urlOrPath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(urlOrPath)) return OverlaySource.Missing;

        if (Vora.Application.Artwork.LocalArtworkAddress.Is(urlOrPath))
        {
            var local = await _localArtwork.LocateAsync(urlOrPath);
            return local.Path is { } path ? OverlaySource.At(path) : OverlaySource.Unreachable(local.FolderOffline);
        }

        if (File.Exists(urlOrPath)) return OverlaySource.At(urlOrPath);

        if (urlOrPath.StartsWith(OverlayAddress.Prefix, StringComparison.OrdinalIgnoreCase))
        {
            var routeFileName = urlOrPath.Split('/').Last();
            var physicalRoutePath = SafePathResolver.ResolveContainedFilePath(_overlayDirectory, routeFileName);
            if (physicalRoutePath != null && File.Exists(physicalRoutePath)) return OverlaySource.At(physicalRoutePath);
        }

        if (!urlOrPath.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            return OverlaySource.Missing;
        }

        var fetchUrl = ProviderImageAddress.AtFullSize(urlOrPath);
        var safeName = OriginalArtworkCacheFileName(urlOrPath);
        if (safeName == null) return OverlaySource.Missing;
        var localPath = Path.Combine(_originalArtworkCacheDir, safeName);

        if (File.Exists(localPath)) return OverlaySource.CachedAt(localPath);

        var failedKey = FailedDownloadKey(fetchUrl);
        if (_cache.TryGetValue(failedKey, out FailedDownload? failed) && failed is not null)
        {
            _logger.LogDebug("Skipping artwork from {Url}: its last download failed; trying again after {RetryAfter:u}.", fetchUrl, failed.RetryAfter);
            return OverlaySource.Waiting(failed.ForNow);
        }

        byte[] imageBytes;
        try
        {
            var httpClient = _httpClientFactory.CreateClient();
            imageBytes = await httpClient.GetByteArrayAsync(fetchUrl, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            var forNow = ex is not HttpRequestException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.Gone };
            _cache.Set(failedKey, new FailedDownload(DateTime.UtcNow + FailedDownloadRetryDelay, forNow), FailedDownloadRetryDelay);
            _logger.LogError(ex, "Failed to download artwork from {Url}; trying it again in {Delay}.", fetchUrl, InWords(FailedDownloadRetryDelay));
            return OverlaySource.Unreachable(forNow);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to download artwork from {Url}.", fetchUrl);
            return OverlaySource.Unreachable(ex is IOException);
        }

        try
        {
            await WriteWholeAsync(localPath, imageBytes, cancellationToken);
            return OverlaySource.CachedAt(localPath);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Failed to save the artwork downloaded from {Url} to {Path}.", fetchUrl, localPath);
            return OverlaySource.Unreachable(ex is IOException);
        }
    }

    private static async Task<bool?> ReadsAsImageAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            await Image.IdentifyAsync(path, cancellationToken);
            return true;
        }
        catch (ImageFormatException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void ForgetCachedOriginal(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("The unreadable saved copy at {Path} could not be deleted ({Problem}).", path, ex.Message);
        }
    }

    private static async Task WriteWholeAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        var partial = $"{path}.{Guid.NewGuid():N}.part";
        try
        {
            await File.WriteAllBytesAsync(partial, bytes, cancellationToken);
            File.Move(partial, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(partial)) File.Delete(partial);
        }
    }

    public static string InWords(TimeSpan delay) =>
        delay.TotalHours >= 1 ? Count(delay.TotalHours, "hour")
        : delay.TotalMinutes >= 1 ? Count(delay.TotalMinutes, "minute")
        : Count(delay.TotalSeconds, "second");

    private static string Count(double amount, string unit) =>
        amount == 1 ? $"1 {unit}" : $"{amount:0.#} {unit}s";

    private static string FailedDownloadKey(string url) => $"overlay-artwork-download-failed:{url}";

    public static string? OriginalArtworkCacheFileName(string url)
    {
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return null;
        if (!Uri.TryCreate(ProviderImageAddress.AtFullSize(url), UriKind.Absolute, out var uri)) return null;
        var name = string.Concat(uri.AbsolutePath.Where(c => char.IsLetterOrDigit(c) || c == '.' || c == '-'));
        return name.Length == 0 ? null : SafeFileName.Make(name, OriginalArtworkCacheNameMaxBytes);
    }

    private async Task<bool> RevertToOriginalPosterAsync(IMediaRepository repository, PendingOverlay item)
    {
        var loaded = item.Loaded;

        if (!await repository.RevertPosterOverlayAsync(new PosterOverlayRevert(item.Id, loaded)))
        {
            _logger.LogInformation("The overlay of {Title} ({MediaItemId}) was not taken off: its poster or overlay changed first.", item.Title, item.Id);
            return false;
        }

        CleanupOldOverlay(loaded.PosterUrl, loaded.OriginalPosterUrl);
        return true;
    }

    private void CleanupOldOverlay(string? currentUrl, string? originalUrl)
    {
        if (string.IsNullOrWhiteSpace(currentUrl) || currentUrl == originalUrl) return;

        if (OverlayAddress.Is(currentUrl))
        {
            _thumbnails.RemoveThumbnailsForSource(currentUrl);

            var oldFileName = currentUrl.Split('/').Last();
            var oldPhysicalPath = SafePathResolver.ResolveContainedFilePath(_overlayDirectory, oldFileName);
            if (oldPhysicalPath == null)
            {
                _logger.LogWarning("An old overlay address names a file outside the artwork folder; no file was deleted.");
                return;
            }

            if (!File.Exists(oldPhysicalPath)) return;

            try
            {
                File.Delete(oldPhysicalPath);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to delete old overlay file at {Path}.", oldPhysicalPath);
            }
        }
    }
}
