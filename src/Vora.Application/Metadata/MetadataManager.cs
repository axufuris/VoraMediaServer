using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Application.Actors;
using Vora.Application.Analysis;
using Vora.Application.Artwork;
using Vora.Application.Media;
using Vora.Application.Media.Dtos;
using Vora.Application.Metadata.Local;
using Vora.Application.Posters;
using Vora.Application.Requests;
using Vora.Application.Settings;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Local;

namespace Vora.Application.Metadata;

public interface IMetadataManager
{
    Task TriggerLibraryMetadataRefreshAsync(Guid libraryId, string? libraryName = null, bool forceOverride = false, CancellationToken cancellationToken = default);
    Task TriggerLibraryEnrichmentAsync(Guid libraryId, bool forceOverride = false, DateTime? fullyRefreshedBefore = null, CancellationToken cancellationToken = default);
    Task TriggerActorMetadataRefreshAsync(CancellationToken cancellationToken = default);
    Task TriggerMediaTvdbResolutionAsync(CancellationToken cancellationToken = default);
    Task TriggerLibraryRatingsRefreshAsync(Guid libraryId, string? name = null, bool forceOverride = false, DateTime? checkedBefore = null, CancellationToken cancellationToken = default);
    Task TriggerMediaItemArtworkRefreshAsync(Guid mediaItemId, bool forceOverride = false, CancellationToken cancellationToken = default);
    Task TriggerMediaItemMetadataRefreshAsync(Guid mediaItemId, bool forceOverride = false, CancellationToken cancellationToken = default);
    Task RefreshTitleAsync(Guid mediaItemId, bool forceOverride = false, CancellationToken cancellationToken = default);
    Task<MatchApplied> ApplyMatchAsync(Guid mediaItemId, ExternalIdSet chosen, CancellationToken cancellationToken = default);
    Task TriggerLibraryArtworkRefreshAsync(Guid libraryId, bool forceOverride = false, CancellationToken cancellationToken = default);
    Task<bool> RefreshShowEpisodeRatingsAsync(Guid showId, IReadOnlyList<Guid> episodeIds, bool forceOverride = false, CancellationToken cancellationToken = default);
    Task RefreshMetadataAsync(Guid mediaItemId, bool forceOverride = false, bool notify = true);
    Task<IReadOnlyList<Guid>> TriggerLibraryLocalMetadataSyncAsync(Guid libraryId, DateTime? since = null, CancellationToken cancellationToken = default);
    Task TriggerLibraryVideosRefreshAsync(Guid libraryId, CancellationToken cancellationToken = default);
}

public class MetadataManager : IMetadataManager
{
    private const int ActorBatchSize = 50;
    private const int NotificationBatchSize = 10;

    private readonly IMediaRepository _repository;
    private readonly IActorRepository _actorRepository;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IClientNotifier _notifier;
    private readonly IMetadataFetchService _fetchService;
    private readonly IMetadataMappingService _mappingService;
    private readonly ISystemSettingsRepository _settingsRepository;
    private readonly IEnumerable<Vora.Plugins.Interfaces.IMetadataProvider> _metadataProviders;
    private readonly Vora.Plugins.Interfaces.ITaskProgressReporter _progress;
    private readonly ILocalMetadataChangeFinder _localChanges;
    private readonly ISeasonRatingsRefresher _seasonRatings;
    private readonly IOverlaySweepService _overlaySweep;
    private readonly IMediaArtworkRepository _artworkRepository;
    private readonly ILogger<MetadataManager> _logger;

    private const string TvdbMetadataProviderId = "tvdb_metadata";
    private const string TmdbMetadataProviderId = "tmdb_metadata";

    public MetadataManager(
        IMediaRepository repository,
        IActorRepository actorRepository,
        IServiceScopeFactory scopeFactory,
        IClientNotifier notifier,
        IMetadataFetchService fetchService,
        IMetadataMappingService mappingService,
        ISystemSettingsRepository settingsRepository,
        IEnumerable<Vora.Plugins.Interfaces.IMetadataProvider> metadataProviders,
        Vora.Plugins.Interfaces.ITaskProgressReporter progress,
        ILocalMetadataChangeFinder localChanges,
        ISeasonRatingsRefresher seasonRatings,
        IOverlaySweepService overlaySweep,
        IMediaArtworkRepository artworkRepository,
        ILogger<MetadataManager> logger)
    {
        _repository = repository;
        _actorRepository = actorRepository;
        _scopeFactory = scopeFactory;
        _notifier = notifier;
        _fetchService = fetchService;
        _mappingService = mappingService;
        _settingsRepository = settingsRepository;
        _metadataProviders = metadataProviders;
        _progress = progress;
        _localChanges = localChanges;
        _seasonRatings = seasonRatings;
        _overlaySweep = overlaySweep;
        _artworkRepository = artworkRepository;
        _logger = logger;
    }

    public async Task<IReadOnlyList<Guid>> TriggerLibraryLocalMetadataSyncAsync(Guid libraryId, DateTime? since = null, CancellationToken cancellationToken = default)
    {
        var changes = await _localChanges.FindAsync(libraryId, since, cancellationToken);
        if (changes.IsEmpty) return [];

        await _repository.ClearMetadataRefreshAsync(changes.Documents.Select(source => source.Id).ToList());

        var changedByTitle = changes.Documents
            .GroupBy(source => source.TvShowId ?? source.Id)
            .ToDictionary(group => group.Key, group => group.ToList());

        await ProcessLibraryItemsAsync(libraryId, changedByTitle.Keys, "local", async titleId =>
        {
            using var scope = _scopeFactory.CreateScope();
            var scopedManager = scope.ServiceProvider.GetRequiredService<IMetadataManager>();
            await RefreshTitleFromLocalMetadataAsync(scopedManager, titleId, changedByTitle[titleId], cancellationToken);
        }, cancellationToken);

        await ProcessLibraryItemsAsync(libraryId, changes.Artwork, "artwork", id => RefreshArtworkAsync(id), cancellationToken);

        return changes.Artwork;
    }

    private async Task RefreshTitleFromLocalMetadataAsync(IMetadataManager scopedManager, Guid titleId, IReadOnlyList<LocalMediaSourceDto> changed, CancellationToken cancellationToken)
    {
        var title = changed.FirstOrDefault(source => source.Id == titleId);
        if (title != null)
        {
            var isShow = title.Kind == LocalMediaSourceDto.TvShow;
            var identityBefore = isShow ? await IdentityOfAsync(titleId) : null;
            await scopedManager.RefreshMetadataAsync(titleId);

            if (isShow && identityBefore != await IdentityOfAsync(titleId))
            {
                await _repository.ClearMetadataRefreshAsync(await _repository.GetEpisodeIdsForShowAsync(titleId));
                await scopedManager.TriggerMediaItemMetadataRefreshAsync(titleId, false, cancellationToken);
                return;
            }
        }

        var children = changed.Where(source => source.Id != titleId).ToList();
        foreach (var child in children)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await scopedManager.RefreshMetadataAsync(child.Id, notify: false);
        }

        if (children.Count > 0) await _notifier.NotifyMediaItemUpdatedAsync(titleId);
    }

    private Task<ExternalIdSet?> IdentityOfAsync(Guid mediaItemId) =>
        _repository.GetProjectedAsync(mediaItemId, m => ExternalIdSet.From(m.TmdbId, m.ImdbId, m.TvdbId));

    public async Task TriggerActorMetadataRefreshAsync(CancellationToken cancellationToken = default)
    {
        var ids = await _actorRepository.GetActorIdsMissingMetadataAsync(ActorBatchSize);
        foreach (var id in ids)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var actor = await _actorRepository.GetActorByIdAsync(id);
                if (actor == null || actor.IsCustom) continue;

                var metadata = await _fetchService.GetActorMetadataAsync(actor.TmdbId, actor.TvdbId);
                if (metadata == null) continue;

                actor.Biography = metadata.Biography;
                actor.Birthday = metadata.Birthday;
                actor.Deathday = metadata.Deathday;
                actor.PlaceOfBirth = metadata.PlaceOfBirth;
                actor.ImdbId = metadata.ImdbId;
                actor.HomePage = metadata.HomePage;

                await _actorRepository.UpdateActorAsync(actor);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Actor metadata refresh failed for {ActorId}.", id);
            }
        }
    }

    public async Task TriggerLibraryMetadataRefreshAsync(Guid libraryId, string? libraryName = null, bool forceOverride = false, CancellationToken cancellationToken = default)
    {
        var ids = forceOverride
            ? await _repository.GetEnrichableMediaIdsAsync(libraryId)
            : await _repository.GetMediaIdsMissingMetadataAsync(libraryId);

        await ProcessLibraryItemsAsync(libraryId, ids, "metadata", async id =>
        {
            using var scope = _scopeFactory.CreateScope();
            var scopedManager = scope.ServiceProvider.GetRequiredService<IMetadataManager>();
            await scopedManager.RefreshMetadataAsync(id, forceOverride);
        }, cancellationToken);
    }

    public async Task TriggerLibraryRatingsRefreshAsync(Guid libraryId, string? name = null, bool forceOverride = false, DateTime? checkedBefore = null, CancellationToken cancellationToken = default)
    {
        try
        {
            await _seasonRatings.RefreshLibraryAsync(libraryId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not set the ratings of the seasons in library {LibraryId} from their own scores.", libraryId);
        }

        // Non-force runs fetch items still missing any configured rating slot, so
        // re-runs fill in items skipped when the provider's daily quota tripped
        // — instead of re-spending the quota on already-rated items every pass.
        var switchedOff = await _fetchService.SwitchedOffRatingsProvidersAsync();
        var ids = forceOverride
            ? await _repository.GetEnrichableMediaIdsAsync(libraryId, ratingsCheckedBefore: checkedBefore)
            : await _repository.GetMediaIdsMissingRatingsAsync(libraryId, _fetchService.RatingSourceNames, switchedOff);

        var finished = await ProcessLibraryItemsUntilAsync(libraryId, ids, "ratings", id => RefreshRatingsAsync(id, forceOverride), cancellationToken);
        if (!finished)
        {
            LogRatingsPassStopped(libraryId);
            return;
        }

        await RefreshLibraryEpisodeRatingsAsync(libraryId, forceOverride, checkedBefore, switchedOff, cancellationToken);
    }

    private async Task RefreshLibraryEpisodeRatingsAsync(Guid libraryId, bool forceOverride, DateTime? checkedBefore, IReadOnlySet<string> switchedOff, CancellationToken cancellationToken)
    {
        var episodes = await _repository.GetEpisodeIdsToRateAsync(libraryId, missingOnly: !forceOverride, checkedBefore, switchedOff);
        if (episodes.Count == 0) return;

        var shows = episodes.GroupBy(episode => episode.ShowId).ToList();
        var titles = await _repository.GetDisplayTitlesByIdsAsync(shows.Select(show => show.Key).ToList());
        var done = 0;
        var showsDone = 0;

        foreach (var show in shows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var episodeIds = show.Select(episode => episode.EpisodeId).ToList();
            done += episodeIds.Count;
            var title = titles.TryGetValue(show.Key, out var t) && !string.IsNullOrWhiteSpace(t) ? t : "…";
            _progress.Report($"{ProgressLabel("ratings")} — {title} episodes ({done}/{episodes.Count})");

            var keepGoing = true;
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var scopedManager = scope.ServiceProvider.GetRequiredService<IMetadataManager>();
                keepGoing = await scopedManager.RefreshShowEpisodeRatingsAsync(show.Key, episodeIds, forceOverride, cancellationToken);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Library ratings refresh failed for the episodes of {TvShowId}.", show.Key);
            }

            if (++showsDone % NotificationBatchSize == 0) await _notifier.NotifyLibraryUpdatedAsync(libraryId);

            if (!keepGoing)
            {
                LogRatingsPassStopped(libraryId);
                break;
            }
        }

        await _notifier.NotifyLibraryUpdatedAsync(libraryId);
    }

    public async Task<bool> RefreshShowEpisodeRatingsAsync(Guid showId, IReadOnlyList<Guid> episodeIds, bool forceOverride = false, CancellationToken cancellationToken = default)
    {
        var keepGoing = true;
        foreach (var episodeId in episodeIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                keepGoing = await RefreshRatingsAsync(episodeId, forceOverride, notify: false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Episode ratings refresh failed for {EpisodeId}.", episodeId);
            }

            if (!keepGoing) break;
        }

        if (episodeIds.Count > 0) await _notifier.NotifyMediaItemUpdatedAsync(showId);
        return keepGoing;
    }

    private void LogRatingsPassStopped(Guid libraryId) =>
        _logger.LogInformation("Ratings refresh for library {LibraryId} stopped: none of its ratings providers can be asked right now. The rest is picked up by the next ratings pass.", libraryId);

    public async Task TriggerLibraryArtworkRefreshAsync(Guid libraryId, bool forceOverride = false, CancellationToken cancellationToken = default)
    {
        // Non-force runs only fetch items missing a poster, so adding a folder (or
        // the nightly scan) doesn't re-pull artwork for the whole library — only
        // genuinely new items. Force still refreshes everything.
        var ids = forceOverride
            ? await _repository.GetEnrichableMediaIdsAsync(libraryId)
            : await _repository.GetMediaIdsMissingArtworkAsync(libraryId);
        await ProcessLibraryItemsAsync(libraryId, ids, "artwork", id => RefreshArtworkAsync(id, forceOverride), cancellationToken);
    }

    public async Task TriggerLibraryVideosRefreshAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        var ids = await _repository.GetLinkedVideoOwnerIdsAsync(libraryId);
        await ProcessLibraryItemsAsync(libraryId, ids, "videos", id => RefreshVideosAsync(id, cancellationToken), cancellationToken);
    }

    private async Task RefreshVideosAsync(Guid mediaItemId, CancellationToken cancellationToken)
    {
        var item = await _repository.GetForVideosSyncAsync(mediaItemId);
        if (item?.Library is not { FindExtras: true }) return;

        var videos = await _fetchService.GetVideosAsync(item, cancellationToken);
        if (videos == null) return;

        await _mappingService.ApplyVideosAsync(item, videos);
        await _repository.SaveChangesAsync();
    }

    public async Task TriggerLibraryEnrichmentAsync(Guid libraryId, bool forceOverride = false, DateTime? fullyRefreshedBefore = null, CancellationToken cancellationToken = default)
    {
        // Enrich each item fully (metadata → artwork → ratings) before moving to
        // the next, so posters fill in progressively during a first scan instead
        // of after three separate whole-library phases. For a non-forced pass the
        // set of work is identical to running those phases — same guard sets,
        // same leaf refresh calls — only the grouping (by item vs by operation)
        // differs.
        if (forceOverride)
        {
            var titles = await _repository.GetEnrichableMediaIdsAsync(libraryId, fullyRefreshedBefore);
            await ProcessLibraryItemsAsync(libraryId, titles, "enrich", async id =>
            {
                using var scope = _scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IMetadataManager>().RefreshTitleAsync(id, forceOverride: true, cancellationToken);
                await _repository.MarkFullyRefreshedAsync(id);
            }, cancellationToken);
            return;
        }

        var metaIds = (await _repository.GetMediaIdsMissingMetadataAsync(libraryId)).ToList();
        var metaSet = metaIds.ToHashSet();
        var artSet = (await _repository.GetMediaIdsMissingArtworkAsync(libraryId)).ToHashSet();
        var switchedOff = await _fetchService.SwitchedOffRatingsProvidersAsync();
        var ratSet = (await _repository.GetMediaIdsMissingRatingsAsync(libraryId, _fetchService.RatingSourceNames, switchedOff)).ToHashSet();

        var ordered = new List<Guid>(metaIds);
        var seen = new HashSet<Guid>(metaIds);
        foreach (var id in artSet) if (seen.Add(id)) ordered.Add(id);
        foreach (var id in ratSet) if (seen.Add(id)) ordered.Add(id);

        await ProcessLibraryItemsAsync(libraryId, ordered, "enrich", async id =>
        {
            if (metaSet.Contains(id))
            {
                using var scope = _scopeFactory.CreateScope();
                var scopedManager = scope.ServiceProvider.GetRequiredService<IMetadataManager>();
                await scopedManager.RefreshMetadataAsync(id);
            }
            if (artSet.Contains(id)) await RefreshArtworkAsync(id);
            if (ratSet.Contains(id)) await RefreshRatingsAsync(id);
        }, cancellationToken);

        await RefreshLibraryEpisodeRatingsAsync(libraryId, forceOverride: false, checkedBefore: null, switchedOff, cancellationToken);
    }

    public async Task TriggerMediaItemMetadataRefreshAsync(Guid mediaItemId, bool forceOverride = false, CancellationToken cancellationToken = default)
    {
        var itemType = await _repository.GetProjectedAsync(mediaItemId, m => m.GetType().Name);
        if (itemType == null) return;

        if (itemType == nameof(Season))
        {
            var showId = await ShowOfSeasonAsync(mediaItemId);
            if (showId != null) await TriggerMediaItemMetadataRefreshAsync(showId.Value, forceOverride, cancellationToken);
            return;
        }

        await RefreshItemMetadataAsync(mediaItemId, forceOverride, notify: true, withRatingsAndArtwork: true);

        if (itemType == nameof(TvShow)) await RefreshSeasonsAndEpisodesAsync(mediaItemId, forceOverride, cancellationToken);
    }

    public async Task RefreshTitleAsync(Guid mediaItemId, bool forceOverride = false, CancellationToken cancellationToken = default)
    {
        var itemType = await _repository.GetProjectedAsync(mediaItemId, m => m.GetType().Name);
        if (itemType == null) return;

        if (itemType == nameof(Season))
        {
            var showId = await ShowOfSeasonAsync(mediaItemId);
            if (showId != null) await RefreshTitleAsync(showId.Value, forceOverride, cancellationToken);
            return;
        }

        await RefreshItemMetadataAsync(mediaItemId, forceOverride, notify: true, withRatingsAndArtwork: false);

        if (itemType == nameof(TvShow)) await RefreshSeasonsAndEpisodesAsync(mediaItemId, forceOverride, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        if (itemType != nameof(Episode)) await RefreshArtworkAsync(mediaItemId, forceOverride);
        await RefreshRatingsAsync(mediaItemId, forceOverride);
    }

    public async Task<MatchApplied> ApplyMatchAsync(Guid mediaItemId, ExternalIdSet chosen, CancellationToken cancellationToken = default)
    {
        var title = await _repository.GetForMetadataSyncAsync(mediaItemId);
        if (title == null || !title.CanBeMatchedToAProvider())
        {
            _logger.LogWarning("The title {MediaItemId} a Fix match was queued for is no longer in the library; nothing was matched.", mediaItemId);
            return new MatchApplied(MatchOutcome.TitleGone, string.Empty);
        }

        var before = MatchIdentity.Of(title);
        var ids = chosen;
        MatchIdentity.Choose(title, ids);
        if (!LooksUpOnline(title))
        {
            await _repository.UpdateMediaItemAsync(title);
            return new MatchApplied(MatchOutcome.Kept, title.Title);
        }

        (MetadataResult? Metadata, string ProviderId, string ProviderName) textFetch;
        try
        {
            textFetch = await _fetchService.GetTextMetadataAsync(title);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex,
                "The Fix match of \"{Title}\" ({MediaItemId}) to {Ids} changed nothing: the provider failed while looking the chosen title up. It keeps its match and everything it had; try the Fix match again later.",
                title.Title, title.Id, MediaMatchIds.Describe(ids));
            return new MatchApplied(MatchOutcome.LookupFailed, title.Title);
        }
        finally
        {
            before.RestoreTo(title);
        }

        if (textFetch.Metadata is not { } found || !LocalIdentity.SharesAnId(LocalIdentity.Ids(found), ids))
        {
            _logger.LogWarning(
                "The Fix match of \"{Title}\" ({MediaItemId}) to {Ids} changed nothing: the chosen title could not be looked up by its id. It keeps its match and everything it had; try the Fix match again later.",
                title.Title, title.Id, MediaMatchIds.Describe(ids));
            return new MatchApplied(MatchOutcome.LookupFailed, title.Title);
        }

        var matchedBefore = ExternalIdSet.From(before.TmdbId, before.ImdbId, before.TvdbId);
        if (MediaMatchIds.SameTitle(matchedBefore, ids, found, title.Library?.MetadataProviderId))
        {
            MatchIdentity.Choose(title, ids);
            await _repository.UpdateMediaItemAsync(title);
            return new MatchApplied(MatchOutcome.Kept, title.Title);
        }

        cancellationToken.ThrowIfCancellationRequested();
        await ForgetOldMatchAsync(title, before, ids, found, textFetch.ProviderId, textFetch.ProviderName);
        return new MatchApplied(MatchOutcome.Forgotten, title.Title);
    }

    private static bool LooksUpOnline(MediaItem title) =>
        (title.Library?.Type.LooksUpMetadataOnline() ?? true)
        && title.Library?.MetadataProviderId != LocalMetadataProvider.ProviderId;

    private async Task ForgetOldMatchAsync(MediaItem title, MatchIdentity before, ExternalIdSet ids, MetadataResult found, string providerId, string providerName)
    {
        var show = title as TvShow;
        var episodes = show == null ? [] : await _repository.GetEpisodesForMatchResetAsync(show.Id);
        List<MediaItem> children = show == null ? [] : [.. show.Seasons, .. episodes];
        List<MediaItem> reset = [title, .. children];
        var itemIds = reset.Select(item => item.Id).ToList();
        var uploaded = await _artworkRepository.GetUploadedArtworkUrlsAsync(itemIds);
        IEnumerable<MediaItem> withOnlineMarkers = show == null ? [title] : episodes;

        await _repository.ClearMetadataRefreshAsync(itemIds);
        await _artworkRepository.ClearProviderArtworkAsync(itemIds);
        if (children.Count > 0) await _repository.RemoveLookedUpLinksAsync(children);
        await _repository.RemoveOnlineMarkersAsync(withOnlineMarkers.Where(item => !item.IsLocked(MarkerLock.Field)).Select(item => item.Id).ToList());
        if (!found.Cast.Any()) await _repository.RemoveMediaCastMembersAsync(title.Cast.ToList());

        try
        {
            await SaveDroppingReplacedOverlaysAsync(() => reset, async () =>
            {
                if (title is Movie movie)
                {
                    MetadataReset.ForgetMovieMatch(movie, uploaded);
                }
                else if (show != null)
                {
                    var episodeNames = new EpisodeFileNames(show.Library?.ScannerRegex);
                    MetadataReset.ForgetShowMatch(show, uploaded);
                    foreach (var season in show.Seasons) MetadataReset.ForgetSeasonMatch(season, uploaded);
                    foreach (var episode in episodes)
                    {
                        var placement = MetadataReset.PlacementOf(episode, episodeNames);
                        MetadataReset.ForgetEpisodeMatch(episode, MetadataReset.UnmatchedEpisodeTitle(placement, show.Title, episode), placement?.AirDate, uploaded);
                    }
                }
                MatchIdentity.Choose(title, ids);
                await _mappingService.ApplyTextMetadataAsync(title, found, true, providerId, providerName);
                foreach (var child in children) MetadataReset.TakeShowRating(child, title.ContentRating);
                await _repository.SaveChangesAsync();
            });
        }
        catch (Exception)
        {
            before.RestoreTo(title);
            throw;
        }
    }

    private async Task<Guid?> ShowOfSeasonAsync(Guid seasonId) =>
        (await _repository.GetForBasicUpdateAsync(seasonId) as Season)?.TvShowId;

    private async Task RefreshSeasonsAndEpisodesAsync(Guid showId, bool forceOverride, CancellationToken cancellationToken)
    {
        if (await _repository.GetForMetadataSyncAsync(showId) is TvShow tvShow)
        {
            foreach (var season in tvShow.Seasons)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await RefreshArtworkAsync(season.Id, forceOverride);
                await RefreshRatingsAsync(season.Id, forceOverride);
            }
        }

        var episodeIds = await _repository.GetEpisodeIdsForShowAsync(showId);
        // Enrich episodes on THIS scope so they share the fetch service's
        // season cache: each season's episode list is fetched once and every
        // episode of it reads its text, credits and still from that one answer.
        // (Enriching each episode in its own scope threw that cache away and
        // re-fetched the list per episode — a ~Nx request storm that saturated
        // the provider and stalled the scan.) A failing episode is isolated so
        // it can't abort the rest of the show.
        foreach (var epId in episodeIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                // Suppress the per-episode SignalR fan-out (episode + season +
                // show, ×N episodes re-notifies the same show/seasons over and
                // over). One notification for the show after the loop is enough
                // during a bulk scan; the episode counts refresh with it.
                await RefreshItemMetadataAsync(epId, forceOverride, notify: false, withRatingsAndArtwork: false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Episode metadata refresh failed for {EpisodeId}.", epId);
            }
        }

        if (episodeIds.Count > 0) await _notifier.NotifyMediaItemUpdatedAsync(showId);
    }

    public async Task TriggerMediaItemArtworkRefreshAsync(Guid mediaItemId, bool forceOverride = false, CancellationToken cancellationToken = default)
    {
        var itemInfo = await _repository.GetProjectedAsync(mediaItemId, m => new { m.Id, Type = m.GetType().Name });
        if (itemInfo == null) return;

        await RefreshArtworkAsync(mediaItemId, forceOverride);

        if (itemInfo.Type == nameof(TvShow))
        {
            await RefreshChildSeasonsAsync(mediaItemId, forceOverride, RefreshArtworkAsync, cancellationToken);
        }
    }

    public Task RefreshMetadataAsync(Guid mediaItemId, bool forceOverride = false, bool notify = true) =>
        RefreshItemMetadataAsync(mediaItemId, forceOverride, notify, withRatingsAndArtwork: true);

    private async Task RefreshItemMetadataAsync(Guid mediaItemId, bool forceOverride, bool notify, bool withRatingsAndArtwork)
    {
        var item = await _repository.GetForMetadataSyncAsync(mediaItemId);
        if (item == null || !item.CanBeEnriched()) return;

        var seasonNeedsPoster = item is Season && string.IsNullOrEmpty(item.PosterUrl);
        var showHasSeasonMissingArtwork = item is TvShow show
            && show.Seasons.Any(s => s.MissingSince == null && string.IsNullOrEmpty(s.PosterUrl));

        if (!forceOverride && item.LastMetadataRefresh.HasValue && !seasonNeedsPoster && !showHasSeasonMissingArtwork) return;

        var textFetch = await _fetchService.GetTextMetadataAsync(item);

        if (textFetch.Metadata is { } metadata)
        {
            var seasonsWithoutVideos = item is TvShow fetchedShow ? SeasonsToAskForVideos(fetchedShow, forceOverride) : [];
            await SaveDroppingReplacedOverlaysAsync(item, async () =>
            {
                await _mappingService.ApplyTextMetadataAsync(item, metadata, forceOverride, textFetch.ProviderId, textFetch.ProviderName);
                await TryResolveMovieTvdbIdAsync(item, forceOverride);
                return true;
            });
            await RefreshSeasonVideosAsync(seasonsWithoutVideos);
            await ResolveRequestForAsync(item);
        }
        else if (item is Season season)
        {
            season.LastMetadataRefresh = DateTime.UtcNow;
            await _repository.UpdateMediaItemAsync(season);
        }

        if (item is Episode)
        {
            await SaveDroppingReplacedOverlaysAsync(item, async () =>
            {
                var ratingsInMetadata = _fetchService.GetRatingsInMetadata(item, textFetch.Metadata, textFetch.ProviderId);
                var artwork = await _fetchService.GetArtworkAsync(item);
                return await _mappingService.ApplySecondaryDataAsync(item, ratingsInMetadata, artwork, forceOverride);
            });
        }
        else if (withRatingsAndArtwork)
        {
            await SaveDroppingReplacedOverlaysAsync(item, async () =>
            {
                var secondaryFetch = await _fetchService.GetSecondaryDataAsync(item, forceOverride);
                return await _mappingService.ApplySecondaryDataAsync(item, secondaryFetch.Ratings, secondaryFetch.Artwork, forceOverride);
            });
        }

        if (notify) await NotifyItemAndParentsAsync(item);
    }

    private Task SaveDroppingReplacedOverlaysAsync(MediaItem item, Func<Task<bool>> changeAsync) =>
        SaveDroppingReplacedOverlaysAsync(() => OverlayAddress.DrawnWith(item), async () =>
        {
            if (await changeAsync()) await _repository.UpdateMediaItemAsync(item);
        });

    private async Task SaveDroppingReplacedOverlaysAsync(Func<IReadOnlyList<MediaItem>> drawnWith, Func<Task> saveAsync)
    {
        var saving = drawnWith();
        var drawnBefore = OverlayAddress.OwnedBy(OverlayAddress.On(saving), saving);
        var saved = false;
        try
        {
            await saveAsync();
            saved = true;
        }
        finally
        {
            await DropReplacedOverlaysAsync(saved ? drawnWith() : saving, drawnBefore, saved);
        }
    }

    private async Task DropReplacedOverlaysAsync(IReadOnlyList<MediaItem> saving, IReadOnlySet<string> drawnBefore, bool saved)
    {
        if (drawnBefore.Count == 0) return;

        var stillShown = saved ? OverlayAddress.On(saving) : await StoredArtworkAddressesAsync(saving, drawnBefore);
        var replaced = drawnBefore.Where(url => !stillShown.Contains(url)).ToList();
        if (replaced.Count > 0) _overlaySweep.SweepPhysicalOverlays(replaced);
    }

    private async Task<IReadOnlySet<string>> StoredArtworkAddressesAsync(IReadOnlyList<MediaItem> saving, IReadOnlySet<string> drawnBefore)
    {
        try
        {
            return (await _repository.GetArtworkAddressesAsync(saving.Select(item => item.Id).ToList())).ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't read back the saved posters of {MediaItemId}; the overlays they replaced are left to the orphan sweep.", saving[0].Id);
            return drawnBefore;
        }
    }

    private static List<Guid> SeasonsToAskForVideos(TvShow show, bool forceOverride) =>
        show.Seasons
            .Where(season => season.MissingSince == null && (forceOverride || season.LastMetadataRefresh == null))
            .Select(season => season.Id)
            .ToList();

    private async Task RefreshSeasonVideosAsync(IReadOnlyList<Guid> seasonIds)
    {
        foreach (var seasonId in seasonIds)
        {
            try
            {
                if (await _repository.GetForMetadataSyncAsync(seasonId) is not Season season) continue;

                var videos = await _fetchService.GetSeasonVideosAsync(season);
                if (videos == null) continue;

                await _mappingService.ApplyVideosAsync(season, videos);
                await _repository.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Season video refresh failed for {SeasonId}.", seasonId);
            }
        }
    }

    private async Task ResolveRequestForAsync(MediaItem item)
    {
        var type = item switch { Movie => "Movie", TvShow => "TvShow", _ => null };
        if (type == null || string.IsNullOrWhiteSpace(item.TmdbId)) return;

        try
        {
            using var scope = _scopeFactory.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IRequestManager>().ResolveRequestAsync(item.TmdbId, type, item.Id);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't mark the request for \"{Title}\" as available.", item.Title);
        }
    }

    private async Task RefreshArtworkAsync(Guid mediaItemId, bool forceOverride = false)
    {
        var item = await _repository.GetForMetadataSyncAsync(mediaItemId);
        if (item?.Library == null || !item.CanBeEnriched()) return;

        var artworkEntities = await _fetchService.GetArtworkAsync(item);

        await SaveDroppingReplacedOverlaysAsync(item, () => _mappingService.ApplyArtworkAsync(item, artworkEntities, forceOverride));

        await NotifyItemAndParentsAsync(item);
    }

    private async Task<bool> RefreshRatingsAsync(Guid mediaItemId, bool forceOverride = false, bool notify = true)
    {
        var item = await _repository.GetForRatingsRefreshAsync(mediaItemId);
        if (item == null || !item.CanBeEnriched()) return true;

        var ratingsData = await _fetchService.GetRatingsAsync(item);

        var updated = await _mappingService.ApplyRatingsAsync(item, ratingsData, forceOverride);

        // Stamp "checked" only when every configured provider that's switched on was
        // actually consulted this pass. FetchRatingsDataAsync returns a null slot name when a provider
        // was skipped (its rate-limit breaker was open), so a null name means "not
        // consulted" — don't stamp then, so the item is retried once quota frees up.
        // A non-null name with a null rating means the provider genuinely has no
        // score, and the timestamp lets the sweep stop re-asking every night.
        var (wants1, wants2) = item.Library == null ? (false, false) : await _fetchService.WantedRatingSlotsAsync(item.Library);
        var consulted1 = !wants1 || ratingsData.Name1 != null;
        var consulted2 = !wants2 || ratingsData.Name2 != null;
        if (consulted1 && consulted2)
        {
            item.RatingsCheckedAt = DateTime.UtcNow;
            updated = true;
        }

        if (updated)
        {
            await _repository.UpdateMediaItemAsync(item);
        }

        if (notify) await NotifyItemAndParentsAsync(item);

        return item.Library == null || await _fetchService.CanAskRatingsProvidersAsync(item.Library);
    }

    private async Task RefreshChildSeasonsAsync(Guid showId, bool forceOverride, Func<Guid, bool, Task> refreshFn, CancellationToken cancellationToken = default)
    {
        var tvShow = await _repository.GetForMetadataSyncAsync(showId) as TvShow;
        if (tvShow == null) return;

        foreach (var season in tvShow.Seasons)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await refreshFn(season.Id, forceOverride);
        }
    }

    // Movies come from TMDB and never carry a TVDB id, so the TVDB artwork
    // provider (which needs one) can't contribute. When the admin opts in, look
    // the movie up on TVDB — by IMDb id first, then title/year — and store the
    // resolved TVDB id so TVDB posters/backdrops become available.
    private async Task TryResolveMovieTvdbIdAsync(MediaItem item, bool forceOverride)
    {
        if (item is not Movie movie) return;
        if (!string.IsNullOrWhiteSpace(movie.TvdbId)) return;
        if (movie.IsLocked(nameof(movie.TvdbId)) && !forceOverride) return;

        var settings = await _settingsRepository.GetSettingsAsync();
        if (!settings.ResolveMovieTvdbIds) return;

        await ResolveTvdbIdForMovieAsync(movie);
    }

    private async Task ResolveTvdbIdForMovieAsync(Movie movie)
    {
        var provider = _metadataProviders.FirstOrDefault(p => p.Id == TvdbMetadataProviderId);
        if (provider == null) return;

        try
        {
            Vora.Plugins.Dtos.MetadataResult? result = null;
            if (!string.IsNullOrWhiteSpace(movie.ImdbId))
            {
                result = await provider.FetchMovieMetadataByIdAsync(movie.ImdbId, "imdb");
            }
            if (string.IsNullOrWhiteSpace(result?.TvdbId) && !string.IsNullOrWhiteSpace(movie.Title))
            {
                result = await provider.FetchMovieMetadataAsync(movie.Title, movie.ReleaseDate?.Year);
            }

            if (!string.IsNullOrWhiteSpace(result?.TvdbId))
            {
                movie.TvdbId = result.TvdbId;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "TVDB id resolution failed for movie {MediaItemId}.", movie.Id);
        }
    }

    // Shows carry their TVDB id in TMDB's external_ids (now mapped), so for an
    // existing show we just re-read its TMDB metadata rather than TVDB-searching.
    private async Task ResolveTvdbIdForShowAsync(TvShow show)
    {
        if (string.IsNullOrWhiteSpace(show.TmdbId)) return;
        var provider = _metadataProviders.FirstOrDefault(p => p.Id == TmdbMetadataProviderId);
        if (provider == null) return;

        try
        {
            var result = await provider.FetchTvShowMetadataByIdAsync(show.TmdbId, "tmdb");
            if (!string.IsNullOrWhiteSpace(result?.TvdbId))
            {
                show.TvdbId = result.TvdbId;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "TVDB id resolution failed for show {MediaItemId}.", show.Id);
        }
    }

    // Triggered explicitly by the admin "Resolve now" button, so it runs
    // regardless of the persisted toggle (which only gates the automatic,
    // during-refresh path) — otherwise clicking before saving silently no-ops.
    public async Task TriggerMediaTvdbResolutionAsync(CancellationToken cancellationToken = default)
    {
        var ids = await _repository.GetMediaIdsMissingTvdbIdAsync();
        var total = ids.Count;
        var count = 0;

        foreach (var id in ids)
        {
            cancellationToken.ThrowIfCancellationRequested();
            count++;
            var item = await _repository.GetForBasicUpdateAsync(id);
            if (item == null || !string.IsNullOrWhiteSpace(item.TvdbId) || item.IsLocked(nameof(item.TvdbId))) continue;

            _progress.Report($"Resolving TVDB ids — {item.Title} ({count}/{total})");

            if (item is Movie movie) await ResolveTvdbIdForMovieAsync(movie);
            else if (item is TvShow show) await ResolveTvdbIdForShowAsync(show);

            if (!string.IsNullOrWhiteSpace(item.TvdbId))
            {
                await _repository.UpdateMediaItemAsync(item);
            }
        }

        _progress.Report(null);
    }

    private Task ProcessLibraryItemsAsync(Guid libraryId, IEnumerable<Guid> ids, string operation, Func<Guid, Task> refreshFn, CancellationToken cancellationToken = default) =>
        ProcessLibraryItemsUntilAsync(libraryId, ids, operation, async id =>
        {
            await refreshFn(id);
            return true;
        }, cancellationToken);

    private async Task<bool> ProcessLibraryItemsUntilAsync(Guid libraryId, IEnumerable<Guid> ids, string operation, Func<Guid, Task<bool>> refreshFn, CancellationToken cancellationToken = default)
    {
        var idList = ids as IReadOnlyList<Guid> ?? ids.ToList();
        var total = idList.Count;
        var titles = await _repository.GetDisplayTitlesByIdsAsync(idList);
        var label = ProgressLabel(operation);

        var count = 0;
        var keepGoing = true;
        foreach (var id in idList)
        {
            cancellationToken.ThrowIfCancellationRequested();
            count++;
            var title = titles.TryGetValue(id, out var t) && !string.IsNullOrWhiteSpace(t) ? t : "…";
            _progress.Report($"{label} — {title} ({count}/{total})");

            try
            {
                keepGoing = await refreshFn(id);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Library {Operation} refresh failed for {MediaItemId}.", operation, id);
            }

            if (count % NotificationBatchSize == 0)
            {
                await _notifier.NotifyLibraryUpdatedAsync(libraryId);
            }

            if (!keepGoing) break;
        }

        await _notifier.NotifyLibraryUpdatedAsync(libraryId);
        return keepGoing;
    }

    private static string ProgressLabel(string operation) => operation switch
    {
        "metadata" => "Fetching metadata",
        "artwork" => "Fetching artwork",
        "ratings" => "Fetching ratings",
        "enrich" => "Fetching details",
        "local" => "Reading local metadata",
        "videos" => "Fetching trailers and extras",
        _ => $"Processing {operation}"
    };

    private async Task NotifyItemAndParentsAsync(MediaItem item)
    {
        await _notifier.NotifyMediaItemUpdatedAsync(item.Id);

        if (item is Episode episode && episode.Season != null)
        {
            await _notifier.NotifyMediaItemUpdatedAsync(episode.SeasonId);
            await _notifier.NotifyMediaItemUpdatedAsync(episode.Season.TvShowId);
        }
        else if (item is Season season)
        {
            await _notifier.NotifyMediaItemUpdatedAsync(season.TvShowId);
        }
    }
}
