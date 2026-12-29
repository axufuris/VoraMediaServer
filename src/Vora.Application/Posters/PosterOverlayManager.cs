using Microsoft.Extensions.DependencyInjection;
﻿using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.FileSystem;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Domain.Entities.Media;
using Vora.Plugins;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Posters;

public interface IPosterOverlayManager
{
    Task<bool> RunLibraryOverlaySyncAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task<bool> GenerateOverlaysForMediaAsync(Guid mediaItemId, CancellationToken cancellationToken = default);
    Task<List<Guid>> GenerateOverlaysForShowSeasonsAsync(Guid showId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Guid>> GenerateSeriesOverlaysAwaitingMultiAudioAsync(Guid mediaItemId, CancellationToken cancellationToken = default);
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
    private readonly ILogger<PosterOverlayManager> _logger;
    private readonly string _overlayDirectory;
    private readonly string _originalArtworkCacheDir;

    private readonly IServiceScopeFactory _scopeFactory;
    private static readonly TimeSpan OrphanGracePeriod = TimeSpan.FromMinutes(10);
    private const int OriginalArtworkCacheNameMaxBytes = 255;
    private static readonly TimeSpan FailedDownloadRetryDelay = TimeSpan.FromHours(1);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> FailedDownloads = new(StringComparer.Ordinal);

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
            if (!fileName.Contains("_overlay_", StringComparison.Ordinal)) continue;
            if (referenced.Contains(fileName)) continue;
            if (File.GetLastWriteTimeUtc(path) > newerThan) continue;

            _thumbnails.RemoveThumbnailsForSource($"/api/artwork/custom/{fileName}");

            try
            {
                File.Delete(path);
                deleted++;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to delete orphaned overlay file at {Path}.", path);
            }
        }

        if (deleted > 0)
        {
            _logger.LogInformation("Swept {Count} orphaned poster-overlay file(s) from {Directory}.", deleted, _overlayDirectory);
        }

        return deleted;
    }

    public async Task<bool> RunLibraryOverlaySyncAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        var layoutVersion = _providers.FirstOrDefault()?.LayoutVersion ?? 0;
        var templates = OverlayLayouts.InEffect(await _templateRepo.GetAllTemplatesAsync(), libraryId);

        if (!templates.Any())
        {
            var itemsToRevert = await _mediaRepo.GetItemsPendingOverlayGenerationAsync(libraryId, DateTime.UtcNow, layoutVersion);
            foreach (var item in itemsToRevert.Where(m => !string.IsNullOrEmpty(m.OriginalPosterUrl)))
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

        var itemsToProcess = await _mediaRepo.GetItemsPendingOverlayGenerationAsync(libraryId, templates.Select(t => t.UpdatedAt).Max(), layoutVersion);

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

    public async Task<IReadOnlyList<Guid>> GenerateSeriesOverlaysAwaitingMultiAudioAsync(Guid mediaItemId, CancellationToken cancellationToken = default)
    {
        var awaiting = await _mediaRepo.GetSeriesPostersAwaitingOverlayAsync(mediaItemId);
        if (awaiting.Count == 0) return [];

        var allTemplates = await _templateRepo.GetAllTemplatesAsync();
        var drawn = new List<Guid>();
        foreach (var library in awaiting.GroupBy(poster => poster.LibraryId))
        {
            var inEffect = OverlayLayouts.InEffect(allTemplates, library.Key);
            var onShows = OverlayLayouts.DrawnOn(inEffect, "TvShow", OverlayAudioLanguages.ElementType);
            var onSeasons = OverlayLayouts.DrawnOn(inEffect, "Season", OverlayAudioLanguages.ElementType);

            foreach (var poster in library.Where(poster => poster.IsShow ? onShows : onSeasons))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (await GenerateOverlaysForMediaAsync(poster.Id, allTemplates, cancellationToken)) drawn.Add(poster.Id);
            }
        }

        return drawn;
    }

    public Task<bool> GenerateOverlaysForMediaAsync(Guid mediaItemId, CancellationToken cancellationToken = default) =>
        GenerateOverlaysForMediaAsync(mediaItemId, null, cancellationToken);

    private async Task<bool> GenerateOverlaysForMediaAsync(Guid mediaItemId, List<Vora.Domain.Entities.Posters.OverlayTemplate>? allTemplates, CancellationToken cancellationToken)
    {
        var item = await _mediaRepo.GetForPosterOverlayAsync(mediaItemId);
        if (item == null) return false;

        var templates = OverlayLayouts.InEffect(allTemplates ?? await _templateRepo.GetAllTemplatesAsync(), item.LibraryId);

        if (!templates.Any()) return true;

        var activeProvider = _providers.FirstOrDefault();
        if (activeProvider == null) return false;

        try
        {
            await ProcessSingleItemAsync(item, templates, activeProvider, cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to generate overlay for {MediaItemId}.", item.Id);
            return false;
        }
    }

    private async Task ProcessSingleItemAsync(MediaItem item, IEnumerable<Vora.Domain.Entities.Posters.OverlayTemplate> templates, IOverlayProvider activeProvider, CancellationToken cancellationToken = default)
    {
        string mediaType = item switch
        {
            Movie => "Movie",
            TvShow => "TvShow",
            Season => "Season",
            Episode => "Episode",
            _ => item.GetType().Name
        };

        var template = OverlayLayouts.For(templates, mediaType);

        if (template == null || string.IsNullOrWhiteSpace(template.ConfigurationJson) || template.ConfigurationJson == "[]")
        {
            if (item.LastOverlayGeneratedAt != null && !string.IsNullOrEmpty(item.OriginalPosterUrl))
            {
                await RevertToOriginalPosterAsync(_mediaRepo, item);
            }
            return;
        }

        if (string.IsNullOrEmpty(item.OriginalPosterUrl))
        {
            item.OriginalPosterUrl = item.PosterUrl;
        }

        if (string.IsNullOrEmpty(item.OriginalPosterUrl)) return;

        string? physicalSourcePath = await EnsureLocalArtworkAsync(item.OriginalPosterUrl, cancellationToken);

        if (string.IsNullOrEmpty(physicalSourcePath) || !File.Exists(physicalSourcePath)) return;

        // Badge attributes come from the best (highest-resolution) part, not an
        // arbitrary one — so when a 4K file is added alongside an existing 1080p,
        // the resolution/video/audio badges reflect the 4K version.
        var bestPart = item.MediaParts
            .OrderByDescending(p => VideoResolution.Height(p.Resolution))
            .ThenBy(p => p.Id)
            .FirstOrDefault();
        var bestVideoTrack = CoverImageTracks.MainVideoTrack(bestPart?.VideoTracks);

        // The audio badge advertises the best audio the title has, across every
        // part (a lossless/Atmos track on a 1080p file still counts even if the
        // 4K only carries EAC3). Rank by quality tier first, then channels.
        var bestAudioTrack = item.MediaParts
            .SelectMany(p => p.AudioTracks)
            .OrderByDescending(AudioQualityTier)
            .ThenByDescending(a => a.Channels ?? 0)
            .FirstOrDefault();

        string? actualContentRating = item.ContentRating ?? await _mediaRepo.GetParentContentRatingAsync(item.Id);

        var ratings = OverlayRatings.Of(item);
        if (item is Season season && await _mediaRepo.GetOverlayRatingsAsync(season.TvShowId) is { } showRatings)
        {
            ratings = ratings.OrShows(showRatings);
        }

        var hasMultipleAudio = item is TvShow or Season
            ? OverlayLayouts.Draws(template, OverlayAudioLanguages.ElementType) && await SeriesHasMultipleAudioAsync(item)
            : OverlayAudioLanguages.HasMultiple(item.MediaParts.SelectMany(p => p.AudioTracks));

        var dto = new OverlayMediaDto
        {
            Id = item.Id,
            MediaType = mediaType,
            ContentRating = actualContentRating,
            Resolution = bestPart?.Resolution,
            VideoFormat = bestVideoTrack?.HdrType,
            AudioCodec = bestAudioTrack?.Codec,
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

        var generated = await activeProvider.GenerateOverlayAsync(dto, physicalSourcePath, template.ConfigurationJson, _overlayDirectory, cancellationToken);
        var newPosterUrl = string.Equals(generated, physicalSourcePath, StringComparison.Ordinal) ? item.OriginalPosterUrl : generated;

        if (!string.Equals(newPosterUrl, item.PosterUrl, StringComparison.Ordinal))
        {
            CleanupOldOverlay(item.PosterUrl, item.OriginalPosterUrl);
            item.PosterUrl = newPosterUrl;
        }

        item.LastOverlayGeneratedAt = DateTime.UtcNow;
        item.OverlayLayoutVersion = activeProvider.LayoutVersion;

        await _mediaRepo.UpdateMediaItemAsync(item);
    }

    private async Task<bool> SeriesHasMultipleAudioAsync(MediaItem item)
    {
        var series = OverlayAudioLanguages.Series(await _mediaRepo.GetSeriesAudioTracksAsync(item.Id));
        return item is Season ? series.Seasons.Contains(item.Id) : series.Show;
    }

    private async Task<string> EnsureLocalArtworkAsync(string urlOrPath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(urlOrPath)) return string.Empty;

        if (Vora.Application.Artwork.LocalArtworkAddress.Is(urlOrPath))
        {
            return await _localArtwork.ResolveAsync(urlOrPath) ?? string.Empty;
        }

        if (File.Exists(urlOrPath)) return urlOrPath;

        if (urlOrPath.StartsWith("/api/artwork/custom/", StringComparison.OrdinalIgnoreCase))
        {
            var routeFileName = urlOrPath.Split('/').Last();
            var physicalRoutePath = SafePathResolver.ResolveContainedFilePath(_overlayDirectory, routeFileName);
            if (physicalRoutePath != null && File.Exists(physicalRoutePath)) return physicalRoutePath;
        }

        if (!urlOrPath.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        var fetchUrl = UpgradeArtworkUrlForOverlay(urlOrPath);
        var safeName = OriginalArtworkCacheFileName(urlOrPath);
        if (safeName == null) return string.Empty;
        var localPath = Path.Combine(_originalArtworkCacheDir, safeName);

        if (File.Exists(localPath)) return localPath;

        if (FailedDownloads.TryGetValue(fetchUrl, out var retryAfter) && retryAfter > DateTime.UtcNow)
        {
            _logger.LogDebug("Skipping artwork from {Url}: its last download failed; trying again after {RetryAfter:u}.", fetchUrl, retryAfter);
            return string.Empty;
        }

        try
        {
            var httpClient = _httpClientFactory.CreateClient();
            var imageBytes = await httpClient.GetByteArrayAsync(fetchUrl, cancellationToken);
            await File.WriteAllBytesAsync(localPath, imageBytes, cancellationToken);

            FailedDownloads.TryRemove(fetchUrl, out _);
            return localPath;
        }
        catch (Exception ex)
        {
            FailedDownloads[fetchUrl] = DateTime.UtcNow + FailedDownloadRetryDelay;
            _logger.LogError(ex, "Failed to download artwork from {Url}; trying it again in {Delay}.", fetchUrl, FailedDownloadRetryDelay);
            return string.Empty;
        }
    }

    public static string? OriginalArtworkCacheFileName(string url)
    {
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return null;
        if (!Uri.TryCreate(UpgradeArtworkUrlForOverlay(url), UriKind.Absolute, out var uri)) return null;
        var name = string.Concat(uri.AbsolutePath.Where(c => char.IsLetterOrDigit(c) || c == '.' || c == '-'));
        return name.Length == 0 ? null : SafeFileName.Make(name, OriginalArtworkCacheNameMaxBytes);
    }

    private static string UpgradeArtworkUrlForOverlay(string url)
    {
        if (url.StartsWith("https://image.tmdb.org/t/p/", StringComparison.OrdinalIgnoreCase))
        {
            var remainder = url.Substring("https://image.tmdb.org/t/p/".Length);
            var slashIndex = remainder.IndexOf('/');
            if (slashIndex > 0)
            {
                var sizeSegment = remainder.Substring(0, slashIndex);
                if (!string.Equals(sizeSegment, "original", StringComparison.OrdinalIgnoreCase))
                {
                    return $"https://image.tmdb.org/t/p/original{remainder.Substring(slashIndex)}";
                }
            }
        }

        return url;
    }

    private static int AudioQualityTier(Domain.Entities.Media.MediaAudioTrack track)
    {
        var codec = track.Codec?.ToLowerInvariant() ?? string.Empty;
        var title = track.Title?.ToLowerInvariant() ?? string.Empty;
        if (codec.Contains("truehd") || codec.Contains("dts-hd") || title.Contains("atmos")) return 3;
        if (codec.Contains("eac3") || codec.Contains("ac3") || (track.Channels ?? 0) >= 6) return 2;
        return 1;
    }

    private async Task RevertToOriginalPosterAsync(IMediaRepository repository, MediaItem item)
    {
        var overlayUrl = item.PosterUrl;
        var originalUrl = item.OriginalPosterUrl;
        var episodeBackdropWasOverlay = item is Episode && item.BackgroundUrl == item.PosterUrl;

        item.PosterUrl = originalUrl;
        if (episodeBackdropWasOverlay) item.BackgroundUrl = null;
        item.LastOverlayGeneratedAt = null;
        await repository.UpdateMediaItemAsync(item);

        CleanupOldOverlay(overlayUrl, originalUrl);
    }

    private void CleanupOldOverlay(string? currentUrl, string? originalUrl)
    {
        if (string.IsNullOrWhiteSpace(currentUrl) || currentUrl == originalUrl) return;

        if (currentUrl.StartsWith("/api/artwork/custom/", StringComparison.OrdinalIgnoreCase) && currentUrl.Contains("_overlay_"))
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
