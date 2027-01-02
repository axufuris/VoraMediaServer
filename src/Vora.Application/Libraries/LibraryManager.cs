using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Application.Books;
using Vora.Application.Books.Scanning;
using Vora.Application.Analysis;
using Vora.Application.Analysis.OnlineMarkers;
using Vora.Application.Libraries.Requests;
using Vora.Application.Libraries.ViewModels;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Notifications;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Application.Watchers;
using Vora.Domain.Entities.Library;
using Vora.Domain.Enums;
using Vora.Plugins;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Local;

namespace Vora.Application.Libraries;

public interface ILibraryManager
{
    Task<Guid> CreateLibraryAsync(CreateLibraryRequest request);
    Task<IEnumerable<LibrarySummaryVM>> GetLibrariesAsync(bool hasAllAccess, List<Guid> allowedLibs);
    Task<MediaLibraryVM?> GetLibraryByIdAsync(Guid id);
    Task UpdateLibraryAsync(Guid id, UpdateLibraryRequest request);
    Task TriggerLibraryFolderAndFileScanAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task ReportUnreachableFoldersAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task<List<ScanUnit>> DiscoverScanUnitsAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task<Guid?> ScanAndEnrichUnitAsync(Guid libraryId, LibraryType libraryType, IReadOnlyList<string> filePaths, bool forceOverride, DateTime? fullyRefreshedBefore = null, CancellationToken cancellationToken = default);
    Task<ScanFileResult> TriggerFileScanAsync(Guid libraryId, string filePath, CancellationToken cancellationToken = default);
    Task<Guid?> TriggerMusicFileScanAsync(Guid libraryId, string filePath, CancellationToken cancellationToken = default);
    Task<Guid?> TriggerMusicFileRereadAsync(Guid libraryId, string filePath, CancellationToken cancellationToken = default);
    Task DeleteLibraryAsync(Guid id, CancellationToken cancellationToken = default);
    Task ToggleWatchingAsync(Guid libraryId, bool enable);
    Task<EpisodeNamePreviewVM> PreviewEpisodeFileNamesAsync(PreviewEpisodeFileNamesRequest request);
    Task<List<SharedFolderVM>> FindSharedFoldersAsync(FindSharedFoldersRequest request);
    Task<bool> LeaveOutFolderAsync(Guid libraryId, string folderPath);
}

public class LibraryManager : ILibraryManager
{
    private readonly ILibraryRepository _repository;
    private readonly IServiceProvider _serviceProvider;
    private readonly IFolderWatcherService _folderWatcher;
    private readonly ITaskQueueManager _taskQueueManager;
    private readonly IClientNotifier _notifier;
    private readonly IMemoryCache _cache;

    public LibraryManager(ILibraryRepository repository, IServiceProvider serviceProvider, IFolderWatcherService folderWatcher, ITaskQueueManager taskQueueManager, IClientNotifier notifier, IMemoryCache cache)
    {
        _cache = cache;
        _repository = repository;
        _serviceProvider = serviceProvider;
        _folderWatcher = folderWatcher;
        _taskQueueManager = taskQueueManager;
        _notifier = notifier;
    }

    public async Task<Guid> CreateLibraryAsync(CreateLibraryRequest request)
    {
        if (!request.Type.CanBeCreated()) throw new ArgumentException("This kind of library isn't available yet.");

        request.FolderPaths = LibraryFolders.Normalize(request.FolderPaths);
        var regex = ResolveScannerRegex(request.Type, request.ScannerRegex);
        var detectsMarkers = request.Type.DetectsMarkers();
        var markerSource = detectsMarkers ? request.MarkerSource : Domain.Enums.MarkerSource.ServerDetection;
        var wantsMarkersByDefault = MarkerSources.LooksOnline(markerSource);

        var library = new MediaLibrary
        {
            Name = request.Name,
            Type = request.Type,
            FolderPaths = request.FolderPaths,
            ScannerRegex = regex,
            ExcludeFilters = request.ExcludeFilters ?? new List<string>(),

            MetadataProviderId = string.IsNullOrEmpty(request.MetadataProviderId) && !request.Type.HoldsBooks() ? "tmdb_metadata" : request.MetadataProviderId,
            ThirdPartyRating1ProviderId = request.ThirdPartyRating1ProviderId,
            ThirdPartyRating2ProviderId = request.ThirdPartyRating2ProviderId,
            ArtworkProviderId = request.ArtworkProviderId,
            LocalMetadataMode = LocalMetadataSettings.Mode(request.LocalMetadataMode, request.Type),
            PreferLocalArtwork = LocalMetadataSettings.PreferArtwork(request.PreferLocalArtwork, request.Type),
            EnableReadAlong = request.EnableReadAlong,
            SaveReadAlongBesideBooks = request.SaveReadAlongBesideBooks && request.Type == LibraryType.EBook,
            ReadComicTextAhead = request.ReadComicTextAhead && request.Type == LibraryType.Comic,

            FindExtras = request.FindExtras,
            OnlyShowTrailers = request.OnlyShowTrailers,
            EnableVideoPreviewThumbnails = request.EnableVideoPreviewThumbnails && request.Type.HasVideoContent(),
            EnableCreditsDetection = (request.EnableCreditsDetection ?? wantsMarkersByDefault) && detectsMarkers,
            EnablePreviewDetection = request.EnablePreviewDetection && detectsMarkers,
            MinimumCollectionSize = Vora.Application.Collections.CollectionVisibility.Clamp(request.MinimumCollectionSize, Vora.Application.Collections.CollectionVisibility.DefaultMinimum),
            DefaultAgeRating = request.Type.HoldsBooks() ? BookAgeRatings.Known(request.DefaultAgeRating) : null,
            HideProtectedBooks = request.HideProtectedBooks && request.Type == LibraryType.EBook,
            EnableRealTimeWatching = request.EnableRealTimeWatching,

            EpisodeSorting = (Domain.Enums.EpisodeSortOrder)request.EpisodeSorting,
            EpisodeOrder = (Domain.Enums.EpisodeOrdering)request.EpisodeOrder,
            UseSeasonTitles = request.UseSeasonTitles,
            SeasonsDisplay = (Domain.Enums.SeasonDisplayMode)request.SeasonsDisplay,
            EnableIntroDetection = (request.EnableIntroDetection ?? wantsMarkersByDefault) && detectsMarkers,
            MarkerSource = markerSource,
        };
        library.FindMarkersOnPlayback = request.FindMarkersOnPlayback && detectsMarkers && MarkerSources.LooksOnline(markerSource);

        var id = await _repository.CreateLibraryAsync(library);
        _cache.Remove(OnlineMarkerManager.PlaybackLibrariesCacheKey);
        await _notifier.NotifyLibrariesChangedAsync();

        if (request.EnableRealTimeWatching)
        {
            _folderWatcher.StartWatching(id, request.FolderPaths);
        }

        if (request.FolderPaths != null && request.FolderPaths.Any())
        {
            _taskQueueManager.QueueLibraryAdded(id, library.Name);
        }

        return id;
    }

    public async Task<IEnumerable<LibrarySummaryVM>> GetLibrariesAsync(bool hasAllAccess, List<Guid> allowedLibs)
    {
        var summaries = (await _repository.GetAllProjectedAsync(LibrarySummaryVM.Projection, hasAllAccess, allowedLibs))
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(s => s.Id)
            .ToList();

        foreach (var summary in summaries) summary.IsBeingWatched = _folderWatcher.IsWatching(summary.Id);
        return summaries;
    }

    public async Task<MediaLibraryVM?> GetLibraryByIdAsync(Guid id)
    {
        var library = await _repository.GetProjectedByIdAsync(id, MediaLibraryVM.Projection);
        if (library == null) return null;

        library.IsBeingWatched = _folderWatcher.IsWatching(library.Id);
        if (library.Type == nameof(LibraryType.TvShow) && LocalScannerPatterns.IsBuiltInTvEpisode(library.ScannerRegex))
        {
            library.ScannerRegex = null;
        }
        return library;
    }

    private const int EpisodeNamePreviewSample = 150;

    public async Task<EpisodeNamePreviewVM> PreviewEpisodeFileNamesAsync(PreviewEpisodeFileNamesRequest request)
    {
        var folders = request.FolderPaths.Where(path => !string.IsNullOrWhiteSpace(path)).ToList();
        if (folders.Count == 0) throw new ArgumentException("Add a folder to the library to check its file names.");

        using var scope = _serviceProvider.CreateScope();
        var scanner = await ResolveScannerAsync(scope.ServiceProvider)
            ?? throw new InvalidOperationException("No local media scanner is installed.");
        var pattern = LocalScannerPatterns.IsBuiltInTvEpisode(request.ScannerRegex) ? null : request.ScannerRegex;
        var preview = await scanner.PreviewEpisodeFileNamesAsync(folders, pattern, request.ExcludeFilters ?? [], EpisodeNamePreviewSample);
        return EpisodeNamePreviewVM.From(preview);
    }

    public async Task<List<SharedFolderVM>> FindSharedFoldersAsync(FindSharedFoldersRequest request)
    {
        var folders = LibraryFolders.Normalize(request.FolderPaths.Where(path => !string.IsNullOrWhiteSpace(path)));
        var filters = request.ExcludeFilters ?? [];
        var others = await _repository.GetAllProjectedAsync(l => new { l.Id, l.Name, l.Type, l.FolderPaths, l.ExcludeFilters });
        var read = LibraryMediaFiles.ExtensionsFor(request.Type);

        return (from other in others
                where other.Id != request.LibraryId && other.Type != LibraryType.LiveTv && LibraryMediaFiles.ExtensionsFor(other.Type).Intersect(read).Any()
                from folder in folders
                from theirs in other.FolderPaths
                let overlap = LibraryFolders.Overlap(folder, theirs)
                where overlap switch
                {
                    FolderOverlap.Inside => !LibraryFileFilter.IsInExcludedFolder(folder + "/x", other.ExcludeFilters),
                    FolderOverlap.Around => !LibraryFileFilter.IsInExcludedFolder(theirs + "/x", filters),
                    null => false,
                    _ => true
                }
                orderby other.Name, folder
                select new SharedFolderVM
                {
                    LibraryId = other.Id,
                    LibraryName = other.Name,
                    LibraryType = other.Type.ToString(),
                    FolderPath = folder,
                    OtherFolderPath = theirs,
                    Overlap = overlap ?? FolderOverlap.Same
                }).ToList();
    }

    public async Task<bool> LeaveOutFolderAsync(Guid libraryId, string folderPath)
    {
        var folder = LibraryFolders.Normalize([folderPath])[0].Trim();
        if (await _repository.GetForUpdateAsync(libraryId) is not { } library) return false;
        if (!library.FolderPaths.Any(own => LibraryFolders.Overlap(folder, own) == FolderOverlap.Inside)) throw new ArgumentException("That folder isn't inside one of the library's folders.");
        if (LibraryFileFilter.IsInExcludedFolder(folder + "/x", library.ExcludeFilters)) return true;

        library.ExcludeFilters = [.. library.ExcludeFilters, folder];
        await _repository.UpdateLibraryAsync(library);
        await _repository.CleanUpOrphanedMediaAsync(libraryId);
        await _notifier.NotifyLibraryUpdatedAsync(libraryId);
        return true;
    }

    private static string? ResolveScannerRegex(LibraryType type, string? requested)
    {
        if (type == LibraryType.TvShow)
        {
            if (LocalScannerPatterns.IsBuiltInTvEpisode(requested)) return null;
            if (EpisodeFileNames.ProblemWith(requested) is { } problem) throw new ArgumentException(problem);
            return requested?.Trim();
        }
        if (type.HoldsBooks())
        {
            if (string.IsNullOrWhiteSpace(requested)) return null;
            if (BookNamePatterns.ProblemWith(type, requested) is { } wrong) throw new ArgumentException(wrong);
            return requested.Trim();
        }
        return string.IsNullOrWhiteSpace(requested) ? DefaultScannerRegex(type) : requested;
    }

    private static string DefaultScannerRegex(LibraryType type) => type switch
    {
        LibraryType.Movie => @"^(?<Title>.*?(?=\s*\(\d{4}\)|\s*\{|\s*\[|$))(?:\s*\((?<Year>\d{4})\))?(?:\s*\{(?<Provider>imdb|tmdb|tvdb)-(?<ProviderId>[^}]+)\})?",
        LibraryType.TvShow => LocalScannerPatterns.TvEpisode,
        LibraryType.Music => @"^(?<Artist>[^_]+)_(?<Album>[^_]+)_(?:(?<Disc>\d{1,2})-)?(?<Track>\d{1,3})_(?<TrackTitle>.+)",
        _ => @"^(?<Title>.+)"
    };

    private static bool SameProvider(string? current, string? requested) =>
        string.Equals(string.IsNullOrWhiteSpace(current) ? null : current, string.IsNullOrWhiteSpace(requested) ? null : requested, StringComparison.Ordinal);

    public async Task UpdateLibraryAsync(Guid id, UpdateLibraryRequest request)
    {
        var library = await _repository.GetForUpdateAsync(id);
        if (library == null) throw new InvalidOperationException("Library not found");

        var previousPaths = (library.FolderPaths ?? new List<string>()).ToList();
        var newPaths = LibraryFolders.Normalize(request.FolderPaths ?? new List<string>());

        var addedPaths = newPaths.Except(previousPaths, StringComparer.OrdinalIgnoreCase).ToList();
        var removedPaths = previousPaths.Except(newPaths, StringComparer.OrdinalIgnoreCase).ToList();
        var pathsChanged = addedPaths.Any() || removedPaths.Any();

        bool artworkProviderChanged = library.ArtworkProviderId != request.ArtworkProviderId;
        bool ratingsSourcesChanged = !SameProvider(library.ThirdPartyRating1ProviderId, request.ThirdPartyRating1ProviderId)
            || !SameProvider(library.ThirdPartyRating2ProviderId, request.ThirdPartyRating2ProviderId);
        var localMetadataMode = request.LocalMetadataMode is int requestedMode
            ? LocalMetadataSettings.Mode(requestedMode, library.Type)
            : library.LocalMetadataMode;
        var preferLocalArtwork = request.PreferLocalArtwork is bool requestedPreference
            ? LocalMetadataSettings.PreferArtwork(requestedPreference, library.Type)
            : library.PreferLocalArtwork;
        bool localMetadataChanged = library.LocalMetadataMode != localMetadataMode || library.PreferLocalArtwork != preferLocalArtwork;
        var requestedThumbnails = request.EnableVideoPreviewThumbnails &&
            library.Type.HasVideoContent();
        bool thumbnailsTurnedOff = library.EnableVideoPreviewThumbnails && !requestedThumbnails;
        bool linkedVideosWidened = LinkedVideoSettings.Widens(library.FindExtras, library.OnlyShowTrailers, request.FindExtras, request.OnlyShowTrailers);
        bool wasLookingOnline = MarkerSources.LooksOnline(library.MarkerSource);
        bool wasOnlineOnly = library.MarkerSource == Domain.Enums.MarkerSource.OnlineOnly;
        bool introWasOn = library.EnableIntroDetection;
        bool creditsWereOn = library.EnableCreditsDetection;

        bool renamed = library.Name != request.Name;
        library.Name = request.Name;
        library.FolderPaths = newPaths;
        var leftOutBefore = library.ExcludeFilters.Where(LibraryFileFilter.IsFolderPath).ToList();
        library.ExcludeFilters = request.ExcludeFilters ?? new List<string>();
        var leftOutNow = library.ExcludeFilters.Where(LibraryFileFilter.IsFolderPath).ToList();
        bool leavesOutMore = leftOutNow.Except(leftOutBefore, StringComparer.OrdinalIgnoreCase).Any();
        bool takesFolderBack = leftOutBefore.Except(leftOutNow, StringComparer.OrdinalIgnoreCase).Any();
        library.MetadataProviderId = request.MetadataProviderId;
        library.FindExtras = request.FindExtras;
        library.OnlyShowTrailers = request.OnlyShowTrailers;
        library.EnableVideoPreviewThumbnails = requestedThumbnails;
        library.EnableCreditsDetection = request.EnableCreditsDetection && library.Type.DetectsMarkers();
        library.EnablePreviewDetection = request.EnablePreviewDetection && library.Type.DetectsMarkers();
        library.MinimumCollectionSize = Vora.Application.Collections.CollectionVisibility.Clamp(request.MinimumCollectionSize, library.MinimumCollectionSize);
        library.DefaultAgeRating = library.Type.HoldsBooks() ? BookAgeRatings.Known(request.DefaultAgeRating) : null;
        library.HideProtectedBooks = (request.HideProtectedBooks ?? library.HideProtectedBooks) && library.Type == LibraryType.EBook;

        library.EpisodeSorting = (Domain.Enums.EpisodeSortOrder)request.EpisodeSorting;
        library.EpisodeOrder = (Domain.Enums.EpisodeOrdering)request.EpisodeOrder;
        library.UseSeasonTitles = request.UseSeasonTitles;
        library.SeasonsDisplay = (Domain.Enums.SeasonDisplayMode)request.SeasonsDisplay;
        library.EnableIntroDetection = request.EnableIntroDetection && library.Type.DetectsMarkers();
        var markerSource = library.Type.DetectsMarkers() ? request.MarkerSource ?? library.MarkerSource : Domain.Enums.MarkerSource.ServerDetection;
        library.MarkerSource = markerSource;
        bool asksOnlineForMore = MarkerSources.LooksOnline(markerSource)
            && (!wasLookingOnline || (library.EnableIntroDetection && !introWasOn) || (library.EnableCreditsDetection && !creditsWereOn));
        bool startsDecoding = wasOnlineOnly && markerSource != Domain.Enums.MarkerSource.OnlineOnly;
        library.FindMarkersOnPlayback = (request.FindMarkersOnPlayback ?? library.FindMarkersOnPlayback) && MarkerSources.LooksOnline(markerSource);
        library.ThirdPartyRating1ProviderId = request.ThirdPartyRating1ProviderId;
        library.ThirdPartyRating2ProviderId = request.ThirdPartyRating2ProviderId;
        library.ArtworkProviderId = request.ArtworkProviderId;
        library.LocalMetadataMode = localMetadataMode;
        library.PreferLocalArtwork = preferLocalArtwork;
        var readAlongWidened = library.Type is LibraryType.EBook or LibraryType.Audiobook
            && ((request.EnableReadAlong == true && !library.EnableReadAlong) || (request.SaveReadAlongBesideBooks == true && !library.SaveReadAlongBesideBooks));
        library.EnableReadAlong = request.EnableReadAlong ?? library.EnableReadAlong;
        library.SaveReadAlongBesideBooks = (request.SaveReadAlongBesideBooks ?? library.SaveReadAlongBesideBooks) && library.Type == LibraryType.EBook;

        var readsComicTextNow = request.ReadComicTextAhead == true && !library.ReadComicTextAhead && library.Type == LibraryType.Comic;
        library.ReadComicTextAhead = (request.ReadComicTextAhead ?? library.ReadComicTextAhead) && library.Type == LibraryType.Comic;

        library.EnableRealTimeWatching = request.EnableRealTimeWatching;
        library.ScannerRegex = ResolveScannerRegex(library.Type, request.ScannerRegex);

        await _repository.UpdateLibraryAsync(library);
        _cache.Remove(OnlineMarkerManager.PlaybackLibrariesCacheKey);
        if (renamed) await _notifier.NotifyLibrariesChangedAsync();

        if (LinkedVideoSettings.ExcludesAny(library.FindExtras, library.OnlyShowTrailers)
            && await _repository.RemoveUnwantedLinkedVideosAsync(library.Id) > 0)
        {
            await _notifier.NotifyLibraryUpdatedAsync(library.Id);
        }

        if (linkedVideosWidened && library.Type.HasLinkedVideos())
        {
            _taskQueueManager.QueueRefreshLibraryVideos(library.Id, library.Name);
        }

        if (asksOnlineForMore)
        {
            await _repository.ForgetOnlineMarkerChecksAsync(library.Id);
            _taskQueueManager.QueueSyncOnlineMarkers(library.Id, library.Name);
        }

        if (startsDecoding)
        {
            await _repository.ForgetMarkerAnalysisAsync(library.Id);
        }

        if (ratingsSourcesChanged)
        {
            await _repository.ForgetRatingsChecksAsync(library.Id);
            _taskQueueManager.QueueRefreshLibraryRatings(library.Id);
        }

        if (removedPaths.Any() || leavesOutMore)
        {
            await _repository.CleanUpOrphanedMediaAsync(library.Id);
            await _notifier.NotifyLibraryUpdatedAsync(library.Id);
        }

        if ((pathsChanged || takesFolderBack) && newPaths.Any())
        {
            _taskQueueManager.QueueLibraryUpdated(library.Id, library.Name);
        }

        if (library.EnableRealTimeWatching)
        {
            _folderWatcher.StopWatching(library.Id);
            _folderWatcher.StartWatching(library.Id, newPaths);
        }
        else
        {
            _folderWatcher.StopWatching(library.Id);
        }

        if (artworkProviderChanged)
        {
            _taskQueueManager.QueueArtworkProviderSwap(library.Id, library.Name);
        }

        if (localMetadataChanged)
        {
            _taskQueueManager.QueueLocalMetadataSync(library.Id, library.Name);
        }

        if (readAlongWidened) _taskQueueManager.QueueFindReadAlong();
        if (readsComicTextNow) _taskQueueManager.QueueReadComicText(library.Id, library.Name);

        if (thumbnailsTurnedOff)
        {
            _taskQueueManager.QueueRemoveLibraryVideoThumbnails(library.Id, library.Name);
        }
    }

    public async Task DeleteLibraryAsync(Guid id, CancellationToken cancellationToken = default)
    {
        // Stop the watcher first. It holds the library id in its active set, so
        // without this it keeps polling the folders of a library that no longer
        // exists — a timer running against a network share for the rest of the
        // process's life — and keeps handing the queue work to reject.
        _folderWatcher.StopWatching(id);

        using var scope = _serviceProvider.CreateScope();
        var itemIds = (await scope.ServiceProvider.GetRequiredService<Vora.Application.Media.IMediaRepository>().GetAllMediaItemIdsByLibraryAsync(id)).ToHashSet();
        await _taskQueueManager.WaitForLibraryTasksToStopAsync(id, itemIds, cancellationToken);

        var thumbnailManager = scope.ServiceProvider.GetRequiredService<Vora.Application.Thumbnails.IVideoThumbnailManager>();
        await thumbnailManager.PurgeLibraryThumbnailFilesAsync(id, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        await _repository.DeleteLibraryAsync(id, cancellationToken);
        await _notifier.NotifyLibrariesChangedAsync();
    }

    public async Task TriggerLibraryFolderAndFileScanAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        var library = await _repository.GetProjectedByIdAsync(libraryId, l => new { l.Id, l.Name, l.Type });
        if (library == null) return;

        using var scope = _serviceProvider.CreateScope();
        var notifier = scope.ServiceProvider.GetRequiredService<IClientNotifier>();
        var settingsRepo = scope.ServiceProvider.GetRequiredService<ISystemSettingsRepository>();

        var settings = await settingsRepo.GetSettingsAsync();
        var activeScannerId = settings.LocalMediaScannerProviderId;

        var scanners = scope.ServiceProvider.GetServices<ILocalMediaScannerProvider>();
        var scanner = scanners.FirstOrDefault(s => s.Id == activeScannerId) ?? scanners.FirstOrDefault();

        if (scanner == null) throw new InvalidOperationException("No Local Media Scanner plugins are installed!");

        // The scanner plugin contract has no cancellation token, so the in-flight
        // whole-library scan runs to completion; cancel is honored up to here.
        cancellationToken.ThrowIfCancellationRequested();
        if (library.Type == LibraryType.Movie)
            await scanner.ScanMovieLibraryAsync(library.Id);
        else if (library.Type == LibraryType.TvShow)
            await scanner.ScanTvShowLibraryAsync(library.Id);
        else if (library.Type == LibraryType.Music)
            await scanner.ScanMusicLibraryAsync(library.Id);
        else if (library.Type == LibraryType.HomeVideo)
            await scanner.ScanHomeVideoLibraryAsync(library.Id);

        await notifier.NotifyLibraryUpdatedAsync(library.Id);
    }

    public Task ReportUnreachableFoldersAsync(Guid libraryId, CancellationToken cancellationToken = default) =>
        ReportUnreachableFoldersAsync(libraryId, LibraryFolders.CanOpen, OperatingSystem.IsWindows(), cancellationToken);

    internal async Task ReportUnreachableFoldersAsync(Guid libraryId, Func<string, bool> canOpen, bool windows, CancellationToken cancellationToken)
    {
        var library = await _repository.GetProjectedByIdAsync(libraryId, l => new LibraryFolderList(l.Name, l.FolderPaths));
        if (library == null) return;

        var unreachable = LibraryFolders.Unreachable(library.FolderPaths, canOpen);
        if (unreachable.Count == 0) return;

        cancellationToken.ThrowIfCancellationRequested();
        using var scope = _serviceProvider.CreateScope();
        scope.ServiceProvider.GetService<ILogger<LibraryManager>>()?.LogWarning("Library {Library} has {Count} folder(s) Vora can't open: {Folders}", library.Name, unreachable.Count, string.Join(", ", unreachable));

        var context = JsonSerializer.Serialize(new { kind = "unreachable-library-folders", libraryId });
        await scope.ServiceProvider.GetRequiredService<IAdminNotificationManager>().RaiseAsync(
            AdminNotificationSeverity.Warning,
            "A library folder can't be opened",
            LibraryFolders.UnreachableMessage(library.Name, unreachable, windows),
            context,
            deduplicateByContext: true);
    }

    public async Task<List<ScanUnit>> DiscoverScanUnitsAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        var library = await _repository.GetProjectedByIdAsync(libraryId, l => new { l.Type });
        if (library == null) return new List<ScanUnit>();

        using var scope = _serviceProvider.CreateScope();
        var scanner = await ResolveScannerAsync(scope.ServiceProvider);
        if (scanner == null) return new List<ScanUnit>();

        cancellationToken.ThrowIfCancellationRequested();
        return library.Type switch
        {
            LibraryType.Movie => await scanner.DiscoverMovieScanUnitsAsync(libraryId),
            LibraryType.TvShow => await scanner.DiscoverTvScanUnitsAsync(libraryId),
            _ => new List<ScanUnit>()
        };
    }

    public async Task<Guid?> ScanAndEnrichUnitAsync(Guid libraryId, LibraryType libraryType, IReadOnlyList<string> filePaths, bool forceOverride, DateTime? fullyRefreshedBefore = null, CancellationToken cancellationToken = default)
    {
        // One scope for the whole unit: the scanner (which creates the show/
        // seasons/episodes or movie) and the metadata manager (which fills the
        // posters) resolve the SAME scoped DbContext, so enrichment writes to
        // the very rows the scan just created — no second context to clobber
        // them. Each unit runs in its own scope, so parallel units stay isolated.
        using var scope = _serviceProvider.CreateScope();
        var sp = scope.ServiceProvider;
        var scanner = await ResolveScannerAsync(sp);
        if (scanner == null) return null;

        // Scanner plugin can't observe the token; checkpoint before it so a
        // cancelled unit doesn't start scanning, then thread the token through the
        // enrich half (which does accept it) so a long enrichment stops promptly.
        cancellationToken.ThrowIfCancellationRequested();
        var itemId = libraryType switch
        {
            LibraryType.Movie => await scanner.ScanMovieUnitAsync(libraryId, filePaths),
            LibraryType.TvShow => await scanner.ScanTvUnitAsync(libraryId, filePaths),
            _ => (Guid?)null
        };
        if (itemId == null) return null;

        cancellationToken.ThrowIfCancellationRequested();
        var media = sp.GetRequiredService<IMediaRepository>();
        if (forceOverride && fullyRefreshedBefore != null
            && await media.GetProjectedAsync(itemId.Value, m => m.FullyRefreshedAt) >= fullyRefreshedBefore)
        {
            return itemId;
        }

        await sp.GetRequiredService<IMetadataManager>().RefreshTitleAsync(itemId.Value, forceOverride, cancellationToken);
        if (forceOverride) await media.MarkFullyRefreshedAsync(itemId.Value);
        return itemId;
    }

    private async Task<ILocalMediaScannerProvider?> ResolveScannerAsync(IServiceProvider sp)
    {
        var settingsRepo = sp.GetRequiredService<ISystemSettingsRepository>();
        var settings = await settingsRepo.GetSettingsAsync();
        var scanners = sp.GetServices<ILocalMediaScannerProvider>();
        return scanners.FirstOrDefault(s => s.Id == settings.LocalMediaScannerProviderId) ?? scanners.FirstOrDefault();
    }

    public async Task<ScanFileResult> TriggerFileScanAsync(Guid libraryId, string filePath, CancellationToken cancellationToken = default)
    {
        var library = await _repository.GetProjectedByIdAsync(libraryId, l => new { l.Id, l.Type });
        if (library == null) return ScanFileResult.None;

        using var scope = _serviceProvider.CreateScope();
        var notifier = scope.ServiceProvider.GetRequiredService<IClientNotifier>();
        var settingsRepo = scope.ServiceProvider.GetRequiredService<ISystemSettingsRepository>();

        var settings = await settingsRepo.GetSettingsAsync();
        var activeScannerId = settings.LocalMediaScannerProviderId;

        var scanners = scope.ServiceProvider.GetServices<ILocalMediaScannerProvider>();
        var scanner = scanners.FirstOrDefault(s => s.Id == activeScannerId) ?? scanners.FirstOrDefault();
        if (scanner == null) return ScanFileResult.None;

        cancellationToken.ThrowIfCancellationRequested();
        ScanFileResult result;
        if (library.Type == LibraryType.Movie)
        {
            var movieId = await scanner.ScanMovieFileAsync(libraryId, filePath);
            result = new ScanFileResult(movieId, null, false);
        }
        else if (library.Type == LibraryType.TvShow)
        {
            result = await scanner.ScanTvFileAsync(libraryId, filePath);
        }
        else if (library.Type == LibraryType.HomeVideo)
        {
            result = new ScanFileResult(await scanner.ScanHomeVideoFileAsync(libraryId, filePath), null, false);
        }
        else
        {
            // Music goes through TriggerMusicFileScanAsync instead: a Track is not
            // a MediaItem the video post-processing pipeline can act on, so it must
            // not travel back as a ScanFileResult.
            result = ScanFileResult.None;
        }

        if (result.MediaItemId != null) await notifier.NotifyLibraryUpdatedAsync(libraryId);
        return result;
    }

    public Task<Guid?> TriggerMusicFileScanAsync(Guid libraryId, string filePath, CancellationToken cancellationToken = default) =>
        ScanMusicFileAsync(libraryId, async scanner => await scanner.ScanMusicFileAsync(libraryId, filePath) ?? await scanner.RereadMusicFileAsync(libraryId, filePath), cancellationToken);

    public Task<Guid?> TriggerMusicFileRereadAsync(Guid libraryId, string filePath, CancellationToken cancellationToken = default) =>
        ScanMusicFileAsync(libraryId, scanner => scanner.RereadMusicFileAsync(libraryId, filePath), cancellationToken);

    private async Task<Guid?> ScanMusicFileAsync(Guid libraryId, Func<ILocalMediaScannerProvider, Task<Guid?>> scan, CancellationToken cancellationToken)
    {
        var library = await _repository.GetProjectedByIdAsync(libraryId, l => new { l.Id, l.Type });
        if (library == null || library.Type != LibraryType.Music) return null;

        using var scope = _serviceProvider.CreateScope();
        var notifier = scope.ServiceProvider.GetRequiredService<IClientNotifier>();
        var scanner = await ResolveScannerAsync(scope.ServiceProvider);
        if (scanner == null) return null;

        cancellationToken.ThrowIfCancellationRequested();
        var trackId = await scan(scanner);
        if (trackId != null) await notifier.NotifyLibraryUpdatedAsync(libraryId);
        return trackId;
    }

    public async Task ToggleWatchingAsync(Guid libraryId, bool enable)
    {
        var library = await _repository.GetForUpdateAsync(libraryId);
        if (library == null) return;

        library.EnableRealTimeWatching = enable;
        await _repository.UpdateLibraryAsync(library);

        if (enable)
            _folderWatcher.StartWatching(libraryId, library.FolderPaths);
        else
            _folderWatcher.StopWatching(libraryId);
    }
}