using Vora.Application.Media.Dtos;
using Vora.Application.Metadata.Local;
using Vora.Application.Plugins;
using Vora.Application.Settings;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Plugins;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Local;
using LocalMetadataMode = Vora.Domain.Enums.LocalMetadataMode;

namespace Vora.Application.Metadata;

public interface IMetadataFetchService
{
    Task<(MetadataResult? Metadata, string ProviderId, string ProviderName)> GetTextMetadataAsync(MediaItem item);
    Task<IReadOnlyList<VideoResult>?> GetSeasonVideosAsync(Season season);
    Task<IReadOnlyList<VideoResult>?> GetVideosAsync(MediaItem item, CancellationToken cancellationToken = default);
    Task<ActorMetadataResult?> GetActorMetadataAsync(int tmdbId, int tvdbId);
    Task<((decimal? Rating1, string? Name1, decimal? Rating2, string? Name2) Ratings, List<MediaArtwork> Artwork)> GetSecondaryDataAsync(MediaItem item, bool forceOverride, CancellationToken cancellationToken = default);
    Task<List<MediaArtwork>> GetArtworkAsync(MediaItem item);
    Task<(decimal? Rating1, string? Name1, decimal? Rating2, string? Name2)> GetRatingsAsync(MediaItem item, CancellationToken cancellationToken = default);
    (decimal? Rating1, string? Name1, decimal? Rating2, string? Name2) GetRatingsInMetadata(MediaItem item, MetadataResult? metadata, string metadataProviderId);
    (decimal? Rating1, string? Name1, decimal? Rating2, string? Name2) GetSeasonRatings(MediaLibrary? library, decimal? seasonScore, string metadataProviderId);
    (decimal? Rating1, string? Name1, decimal? Rating2, string? Name2) GetStoredSeasonRatings(MediaLibrary library, StoredSeasonRatings season);
    Task<bool> CanAskRatingsProvidersAsync(MediaLibrary library);
    Task<(bool Slot1, bool Slot2)> WantedRatingSlotsAsync(MediaLibrary library);
    Task<FetchedScore[]> GetMoreRatingsAsync(MediaItem item, CancellationToken cancellationToken = default);
    FetchedScore[] GetMoreRatingsInMetadata(MediaItem item, MetadataResult? metadata, string metadataProviderId);
    Task<IReadOnlySet<string>> SwitchedOffRatingsProvidersAsync();
    IReadOnlyDictionary<string, string> RatingSourceNames { get; }
}

public class MetadataFetchService : IMetadataFetchService
{
    private const string TmdbMetadataProviderId = "tmdb_metadata";
    private const string TvdbMetadataProviderId = "tvdb_metadata";
    private const string TmdbArtworkProviderId = "tmdb_artwork";

    private readonly IEnumerable<IMetadataProvider> _providers;
    private readonly IEnumerable<IRatingsProvider> _ratingsProviders;
    private readonly IEnumerable<IArtworkProvider> _artworkProviders;
    private readonly ILocalMediaReader _localMedia;
    private readonly IVideoFrameArtworkService _frames;
    private readonly ISystemSettingsRepository _settings;
    private readonly Dictionary<Guid, bool> _trustedShowDocuments = new();
    private readonly Dictionary<(string Provider, string Show, int Season), IReadOnlyDictionary<int, MetadataResult>?> _seasonEpisodes = new();

    public MetadataFetchService(
        IEnumerable<IMetadataProvider> providers,
        IEnumerable<IRatingsProvider> ratingsProviders,
        IEnumerable<IArtworkProvider> artworkProviders,
        ILocalMediaReader localMedia,
        IVideoFrameArtworkService frames,
        ISystemSettingsRepository settings)
    {
        _providers = providers;
        _ratingsProviders = ratingsProviders;
        _artworkProviders = artworkProviders;
        _localMedia = localMedia;
        _frames = frames;
        _settings = settings;
    }

    public async Task<(MetadataResult? Metadata, string ProviderId, string ProviderName)> GetTextMetadataAsync(MediaItem item)
    {
        var providerIdToUse = MetadataProviderIdFor(item.Library, TitleIsUnmatched(item));
        var primaryProvider = PrimaryProvider(providerIdToUse);

        if (primaryProvider == null) return (null, string.Empty, string.Empty);

        var readsOnlyLocal = primaryProvider.Id == LocalMetadataProvider.ProviderId;
        var mode = readsOnlyLocal ? LocalMetadataMode.Prefer : item.Library?.LocalMetadataMode ?? LocalMetadataMode.Off;

        var local = await ReadTrustedDocumentAsync(item, mode);
        if (readsOnlyLocal) return (local?.Document, primaryProvider.Id, primaryProvider.ProviderName);

        if (local != null) AdoptIdentity(item, local);

        var namedOnlyByTheDocument = local != null && LocalIdentity.Ids(local.Document).IsEmpty && IdsOf(item).IsEmpty;
        var metadata = namedOnlyByTheDocument
            ? await FetchMetadataForItemAsync(item, primaryProvider, local?.Document.Title, local?.Document.ReleaseDate?.Year)
            : await FetchMetadataForItemAsync(item, primaryProvider);

        if (local == null || mode != LocalMetadataMode.Prefer) return (metadata, primaryProvider.Id, primaryProvider.ProviderName);

        return metadata == null
            ? (local.Document, LocalMetadataProvider.ProviderId, LocalMetadataProvider.LocalProviderName)
            : (LocalMetadataMerge.Overlay(metadata, local.Document), primaryProvider.Id, primaryProvider.ProviderName);
    }

    public async Task<IReadOnlyList<VideoResult>?> GetSeasonVideosAsync(Season season)
    {
        if (StaysLocal(season)) return null;

        var provider = PrimaryProvider(MetadataProviderIdOf(season));
        return provider == null ? null : await SeasonVideosAsync(provider, season, CancellationToken.None);
    }

    public async Task<IReadOnlyList<VideoResult>?> GetVideosAsync(MediaItem item, CancellationToken cancellationToken = default)
    {
        if (StaysLocal(item)) return null;

        var provider = PrimaryProvider(MetadataProviderIdOf(item));
        if (provider == null || !await _settings.IsPluginOnAsync(provider.Id)) return null;

        var online = item switch
        {
            Season season => await SeasonVideosAsync(provider, season, cancellationToken),
            Movie or TvShow when !string.IsNullOrEmpty(item.TmdbId) => await provider.FetchVideosAsync(item.TmdbId, item is TvShow, cancellationToken),
            _ => null
        };
        if (online == null || item.Library?.LocalMetadataMode != LocalMetadataMode.Prefer) return online;

        var local = await ReadTrustedDocumentAsync(item, LocalMetadataMode.Prefer);
        return local == null ? online : LocalMetadataMerge.Videos(online, local.Document.Videos);
    }

    private static async Task<IReadOnlyList<VideoResult>?> SeasonVideosAsync(IMetadataProvider provider, Season season, CancellationToken cancellationToken)
    {
        var show = season.TvShow;
        if (show == null) return null;

        if (provider.Id == TvdbMetadataProviderId && !string.IsNullOrEmpty(show.TvdbId))
            return await provider.FetchSeasonVideosAsync(show.TvdbId, "tvdb", season.SeasonNumber, cancellationToken);

        return string.IsNullOrEmpty(show.TmdbId) ? null : await provider.FetchSeasonVideosAsync(show.TmdbId, "tmdb", season.SeasonNumber, cancellationToken);
    }

    private async Task<LocalDocument?> ReadTrustedDocumentAsync(MediaItem item, LocalMetadataMode mode)
    {
        if (mode == LocalMetadataMode.Off) return null;

        if (item.CanBeMatchedToAProvider()) return Trusted(item, await _localMedia.ReadDocumentAsync(item.Id));

        if (mode != LocalMetadataMode.Prefer) return null;

        var show = item switch
        {
            Season season => season.TvShow,
            Episode episode => episode.Season?.TvShow,
            _ => null
        };
        if (show == null || !await ShowDocumentIsTrustedAsync(show)) return null;

        return await _localMedia.ReadDocumentAsync(item.Id);
    }

    private async Task<bool> ShowDocumentIsTrustedAsync(TvShow show)
    {
        if (_trustedShowDocuments.TryGetValue(show.Id, out var known)) return known;

        var local = await _localMedia.ReadDocumentAsync(show.Id);
        var trusted = local == null ? !HasFixedIdentity(show) : Trusted(show, local) != null;
        _trustedShowDocuments[show.Id] = trusted;
        return trusted;
    }

    private static LocalDocument? Trusted(MediaItem title, LocalDocument? local)
    {
        if (local == null) return null;

        if (HasFixedIdentity(title))
        {
            var declared = LocalIdentity.Ids(local.Document);
            var own = IdsOf(title);
            return LocalIdentity.SharesAnId(declared, own) && !LocalIdentity.Contradicts(declared, own) ? local : null;
        }

        return LocalIdentity.Trusted(local.Document, local.ParsedYear, local.TaggedIds) == null ? null : local;
    }

    private static bool HasFixedIdentity(MediaItem title) =>
        MediaMatchManager.IdentityChosenByHand(title.LockedFields)
        || title.IsLocked(nameof(title.TmdbId))
        || title.IsLocked(nameof(title.ImdbId))
        || title.IsLocked(nameof(title.TvdbId));

    private static ExternalIdSet IdsOf(MediaItem item) => ExternalIdSet.From(item.TmdbId, item.ImdbId, item.TvdbId);

    private static void AdoptIdentity(MediaItem item, LocalDocument local)
    {
        if (!item.CanBeMatchedToAProvider() || HasFixedIdentity(item)) return;

        var declared = LocalIdentity.Merge(local.TaggedIds, LocalIdentity.Ids(local.Document));
        if (declared.IsEmpty) return;

        if (LocalIdentity.Contradicts(declared, IdsOf(item)))
        {
            item.TmdbId = declared.TmdbId;
            item.ImdbId = declared.ImdbId;
            item.TvdbId = declared.TvdbId;
            return;
        }

        if (string.IsNullOrWhiteSpace(item.TmdbId)) item.TmdbId = declared.TmdbId;
        if (string.IsNullOrWhiteSpace(item.ImdbId)) item.ImdbId = declared.ImdbId;
        if (string.IsNullOrWhiteSpace(item.TvdbId)) item.TvdbId = declared.TvdbId;
    }

    // Route by whichever id space the person came from. It used to take
    // _providers.FirstOrDefault(); registration order comes from assembly
    // reflection, so "first" was arbitrary — it could land on
    // LocalMetadataProvider, whose actor fetch returns null unconditionally and
    // silently enriched nobody, or hand a TMDB id to TVDB, which would resolve
    // it in TVDB's own people id space and answer about a different person.
    public async Task<ActorMetadataResult?> GetActorMetadataAsync(int tmdbId, int tvdbId)
    {
        var providerId = tmdbId > 0 ? TmdbMetadataProviderId
            : tvdbId > 0 ? TvdbMetadataProviderId
            : null;

        if (providerId == null) return null;

        var provider = _providers.FirstOrDefault(p => p.Id == providerId);
        if (provider == null) return null;

        return await provider.FetchActorMetadataAsync(tmdbId > 0 ? tmdbId : tvdbId);
    }

    public async Task<((decimal? Rating1, string? Name1, decimal? Rating2, string? Name2) Ratings, List<MediaArtwork> Artwork)> GetSecondaryDataAsync(MediaItem item, bool forceOverride, CancellationToken cancellationToken = default)
    {
        var artworkProviderIdToUse = StaysLocal(item) ? LocalArtworkProvider.ProviderId : item.Library?.ArtworkProviderId ?? TmdbArtworkProviderId;
        var needsArtworkRefresh = forceOverride || item.Artwork == null || !item.Artwork.Any() || !item.Artwork.Any(a => a.ProviderId == artworkProviderIdToUse);

        var localArtwork = needsArtworkRefresh ? await FindLocalArtworkAsync(item) : [];

        var ratingsTask = FetchRatingsDataAsync(item, cancellationToken);
        var artworkTask = needsArtworkRefresh
            ? FetchProviderArtworkAsync(item)
            : Task.FromResult(new List<MediaArtwork>());

        await Task.WhenAll(ratingsTask, artworkTask);

        return (await ratingsTask, [.. localArtwork, .. await artworkTask]);
    }

    public async Task<List<MediaArtwork>> GetArtworkAsync(MediaItem item)
    {
        var localArtwork = await FindLocalArtworkAsync(item);
        return [.. localArtwork, .. await FetchProviderArtworkAsync(item)];
    }

    public async Task<(decimal? Rating1, string? Name1, decimal? Rating2, string? Name2)> GetRatingsAsync(MediaItem item, CancellationToken cancellationToken = default)
    {
        return await FetchRatingsDataAsync(item, cancellationToken);
    }

    // Folder-name id tags (e.g. " [imdb-tt123]", or a malformed empty " [imdb-]")
    // and a trailing "(year)" both pollute a title search and can stop a title
    // from matching at all (the year is already passed as a separate param).
    // Strip them before falling back to a title lookup.
    private async Task<MetadataResult?> FetchMetadataForItemAsync(MediaItem item, IMetadataProvider provider, string? searchTitle = null, int? searchYear = null)
    {
        if (item is Movie movie)
        {
            if (provider.Id == "tvdb_metadata" && !string.IsNullOrEmpty(movie.TvdbId))
            {
                var res = await provider.FetchMovieMetadataByIdAsync(movie.TvdbId, "tvdb");
                if (res != null) return res;
            }

            if (provider.Id == "tvdb_metadata" && !string.IsNullOrEmpty(movie.ImdbId))
            {
                var res = await provider.FetchMovieMetadataByIdAsync(movie.ImdbId, "imdb");
                if (res != null) return res;
            }

            if (!string.IsNullOrEmpty(movie.TmdbId))
            {
                var res = await provider.FetchMovieMetadataByIdAsync(movie.TmdbId, "tmdb");
                if (res != null) return res;
            }

            if (!string.IsNullOrEmpty(movie.ImdbId))
            {
                var res = await provider.FetchMovieMetadataByIdAsync(movie.ImdbId, "imdb");
                if (res != null) return res;
            }

            var (movieQuery, movieYear) = MediaMatchIds.SearchTerms(searchTitle ?? movie.Title, searchYear ?? movie.ReleaseDate?.Year);
            return await provider.FetchMovieMetadataAsync(movieQuery, movieYear);
        }

        if (item is TvShow tvShow)
        {
            if (provider.Id == "tvdb_metadata" && !string.IsNullOrEmpty(tvShow.TvdbId))
            {
                var res = await provider.FetchTvShowMetadataByIdAsync(tvShow.TvdbId, "tvdb");
                if (res != null) return res;
            }

            if (provider.Id == "tvdb_metadata" && !string.IsNullOrEmpty(tvShow.ImdbId))
            {
                var res = await provider.FetchTvShowMetadataByIdAsync(tvShow.ImdbId, "imdb");
                if (res != null) return res;
            }

            if (!string.IsNullOrEmpty(tvShow.TmdbId))
            {
                var res = await provider.FetchTvShowMetadataByIdAsync(tvShow.TmdbId, "tmdb");
                if (res != null) return res;
            }

            if (!string.IsNullOrEmpty(tvShow.ImdbId))
            {
                var res = await provider.FetchTvShowMetadataByIdAsync(tvShow.ImdbId, "imdb");
                if (res != null) return res;
            }

            var (showQuery, showYear) = MediaMatchIds.SearchTerms(searchTitle ?? tvShow.Title, searchYear ?? tvShow.ReleaseDate?.Year);
            return await provider.FetchTvShowMetadataAsync(showQuery, showYear);
        }

        if (item is Season season)
        {
            var show = season.TvShow;
            if (show == null) return null;

            if (provider.Id == "tvdb_metadata" && !string.IsNullOrEmpty(show.TvdbId))
                return await provider.FetchSeasonMetadataAsync(show.TvdbId, "tvdb", season.SeasonNumber);

            if (!string.IsNullOrEmpty(show.TmdbId))
                return await provider.FetchSeasonMetadataAsync(show.TmdbId, "tmdb", season.SeasonNumber);

            return null;
        }

        if (item is Episode episode)
        {
            if (provider.Id == "tvdb_metadata" && !string.IsNullOrEmpty(episode.Season?.TvShow?.TvdbId))
            {
                return await FetchEpisodeFromItsSeasonAsync(provider, episode.Season.TvShow.TvdbId, episode.Season.SeasonNumber, episode.EpisodeNumber);
            }

            if (!string.IsNullOrEmpty(episode.Season?.TvShow?.TmdbId))
            {
                return await FetchEpisodeFromItsSeasonAsync(provider, episode.Season.TvShow.TmdbId, episode.Season.SeasonNumber, episode.EpisodeNumber);
            }
        }

        return null;
    }

    private async Task<MetadataResult?> FetchEpisodeFromItsSeasonAsync(IMetadataProvider provider, string showId, int seasonNumber, int episodeNumber)
    {
        var key = (provider.Id, showId, seasonNumber);
        if (!_seasonEpisodes.TryGetValue(key, out var seasonEpisodes))
        {
            seasonEpisodes = await provider.FetchSeasonEpisodesAsync(showId, seasonNumber);
            _seasonEpisodes[key] = seasonEpisodes;
        }

        if (seasonEpisodes != null && seasonEpisodes.TryGetValue(episodeNumber, out var episode)) return episode;

        return await provider.FetchEpisodeMetadataAsync(showId, seasonNumber, episodeNumber);
    }

    public (decimal? Rating1, string? Name1, decimal? Rating2, string? Name2) GetRatingsInMetadata(MediaItem item, MetadataResult? metadata, string metadataProviderId)
    {
        if (item.Library == null || metadata == null || StaysLocal(item)) return (null, null, null, null);

        var (provider1, provider2) = RatingsProvidersOf(item.Library);
        var score = metadata.Rating is > 0 ? metadata.Rating : null;
        var name1 = SourceCarriedBy(provider1, metadataProviderId);
        var name2 = SourceCarriedBy(provider2, metadataProviderId);

        return (name1 == null ? null : score, name1, name2 == null ? null : score, name2);
    }

    public (decimal? Rating1, string? Name1, decimal? Rating2, string? Name2) GetSeasonRatings(MediaLibrary? library, decimal? seasonScore, string metadataProviderId)
    {
        if (library == null || seasonScore is not > 0) return (null, null, null, null);

        var (provider1, provider2) = RatingsProvidersOf(library);
        var name1 = SourceCarriedBy(provider1, metadataProviderId);
        var name2 = SourceCarriedBy(provider2, metadataProviderId);

        return (name1 == null ? null : seasonScore, name1, name2 == null ? null : seasonScore, name2);
    }

    public (decimal? Rating1, string? Name1, decimal? Rating2, string? Name2) GetStoredSeasonRatings(MediaLibrary library, StoredSeasonRatings season)
    {
        var providerIdToUse = MetadataProviderIdFor(library, season.ShowIsUnmatched);
        var metadataProviderId = PrimaryProvider(providerIdToUse)?.Id ?? providerIdToUse;
        if (metadataProviderId == TmdbMetadataProviderId && !season.HasTmdbId) return (null, null, null, null);

        return GetSeasonRatings(library, season.Score, metadataProviderId);
    }

    private static string MetadataProviderIdFor(MediaLibrary? library, bool titleIsUnmatched) =>
        StaysLocal(library, titleIsUnmatched) ? LocalMetadataProvider.ProviderId : library?.MetadataProviderId ?? TmdbMetadataProviderId;

    private IMetadataProvider? PrimaryProvider(string providerId) =>
        _providers.FirstOrDefault(p => p.Id == providerId) ?? _providers.FirstOrDefault();

    private static string? SourceCarriedBy(IRatingsProvider? provider, string metadataProviderId) =>
        provider is { } carried && carried.ScoreComesWithMetadataFrom == metadataProviderId ? carried.RatingSourceName : null;

    public async Task<bool> CanAskRatingsProvidersAsync(MediaLibrary library)
    {
        var (provider1, provider2) = await SwitchedOnRatingsProvidersOfAsync(library);
        if (provider1?.IsCurrentlyAvailable == true || provider2?.IsCurrentlyAvailable == true) return true;

        foreach (var provider in MoreRatingsProvidersOf(library))
        {
            if (provider.IsCurrentlyAvailable && await _settings.IsPluginOnAsync(provider.Id)) return true;
        }
        return false;
    }

    public async Task<FetchedScore[]> GetMoreRatingsAsync(MediaItem item, CancellationToken cancellationToken = default)
    {
        if (item.Library == null || StaysLocal(item)) return [];

        var slots = new List<Task<FetchedScore>>();
        foreach (var provider in MoreRatingsProvidersOf(item.Library))
        {
            var stored = item.MoreRatings.FirstOrDefault(score => score.Name == provider.RatingSourceName);
            slots.Add(FetchMoreSlotAsync(item, provider, stored, cancellationToken));
        }

        return await Task.WhenAll(slots);
    }

    private async Task<FetchedScore> FetchMoreSlotAsync(MediaItem item, IRatingsProvider provider, ThirdPartyScore? stored, CancellationToken cancellationToken)
    {
        if (!await _settings.IsPluginOnAsync(provider.Id)) return FetchedScore.SwitchedOff(provider.RatingSourceName);

        var (rating, name) = await FetchSlotAsync(item, provider, stored?.Value, stored?.Name, cancellationToken);
        return name == null ? FetchedScore.NotAsked(provider.RatingSourceName) : FetchedScore.Asked(name, rating);
    }

    public FetchedScore[] GetMoreRatingsInMetadata(MediaItem item, MetadataResult? metadata, string metadataProviderId)
    {
        if (item.Library == null || metadata == null || StaysLocal(item)) return [];

        var score = metadata.Rating is > 0 ? metadata.Rating : null;
        return MoreRatingsProvidersOf(item.Library)
            .Select(provider => SourceCarriedBy(provider, metadataProviderId) is { } carried
                ? FetchedScore.Asked(carried, score)
                : FetchedScore.NotAsked(provider.RatingSourceName))
            .ToArray();
    }

    private List<IRatingsProvider> MoreRatingsProvidersOf(MediaLibrary library)
    {
        var (provider1, provider2) = RatingsProvidersOf(library);
        var taken = new HashSet<string>(StringComparer.Ordinal);
        if (provider1 != null) taken.Add(provider1.RatingSourceName);
        if (provider2 != null) taken.Add(provider2.RatingSourceName);

        var providers = new List<IRatingsProvider>();
        foreach (var providerId in library.MoreRatingProviderIds)
        {
            if (RatingsProvider(providerId) is { } provider && taken.Add(provider.RatingSourceName)) providers.Add(provider);
        }
        return providers;
    }

    public async Task<(bool Slot1, bool Slot2)> WantedRatingSlotsAsync(MediaLibrary library) =>
        (await IsWantedAsync(library.ThirdPartyRating1ProviderId), await IsWantedAsync(library.ThirdPartyRating2ProviderId));

    public async Task<IReadOnlySet<string>> SwitchedOffRatingsProvidersAsync()
    {
        var off = new HashSet<string>();
        foreach (var id in _ratingsProviders.Select(provider => provider.Id).Distinct())
        {
            if (!await _settings.IsPluginOnAsync(id)) off.Add(id);
        }
        return off;
    }

    private async Task<bool> IsWantedAsync(string? providerId) =>
        !string.IsNullOrEmpty(providerId) && await _settings.IsPluginOnAsync(providerId);

    private (IRatingsProvider? Slot1, IRatingsProvider? Slot2) RatingsProvidersOf(MediaLibrary library) =>
        (RatingsProvider(library.ThirdPartyRating1ProviderId), RatingsProvider(library.ThirdPartyRating2ProviderId));

    private async Task<(IRatingsProvider? Slot1, IRatingsProvider? Slot2)> SwitchedOnRatingsProvidersOfAsync(MediaLibrary library)
    {
        var (provider1, provider2) = RatingsProvidersOf(library);
        return (await SwitchedOnAsync(provider1), await SwitchedOnAsync(provider2));
    }

    private async Task<IRatingsProvider?> SwitchedOnAsync(IRatingsProvider? provider) =>
        provider != null && await _settings.IsPluginOnAsync(provider.Id) ? provider : null;

    private IRatingsProvider? RatingsProvider(string? providerId) =>
        string.IsNullOrEmpty(providerId) ? null : _ratingsProviders.FirstOrDefault(p => p.Id == providerId);

    private async Task<(decimal? Rating1, string? Name1, decimal? Rating2, string? Name2)> FetchRatingsDataAsync(MediaItem item, CancellationToken cancellationToken = default)
    {
        if (item.Library == null || StaysLocal(item)) return (null, null, null, null);

        var (provider1, provider2) = await SwitchedOnRatingsProvidersOfAsync(item.Library);
        var slot1 = FetchSlotAsync(item, provider1, item.ThirdPartyRating1, item.ThirdPartyRating1Name, cancellationToken);
        var slot2 = FetchSlotAsync(item, provider2, item.ThirdPartyRating2, item.ThirdPartyRating2Name, cancellationToken);

        await Task.WhenAll(slot1, slot2);

        var (rating1, name1) = await slot1;
        var (rating2, name2) = await slot2;
        return (rating1, name1, rating2, name2);
    }

    private Task<(decimal? Rating, string? Name)> FetchSlotAsync(MediaItem item, IRatingsProvider? provider, decimal? stored, string? storedName, CancellationToken cancellationToken)
    {
        if (provider == null) return Task.FromResult<(decimal?, string?)>((null, null));

        if (item is Season || (item is Episode && provider.ScoreComesWithMetadataFrom == MetadataProviderIdOf(item)))
        {
            var kept = storedName == provider.RatingSourceName ? stored : null;
            return Task.FromResult<(decimal?, string?)>((kept, provider.RatingSourceName));
        }

        // A provider that's configured but temporarily unavailable (e.g. its
        // rate-limit circuit breaker is open) is treated as "not consulted": we
        // skip the fetch AND return a null slot name. ApplyRatingsAsync only
        // clears a slot when its name is non-null, so a null name leaves any
        // existing rating in place instead of wiping it during the outage.
        if (!provider.IsCurrentlyAvailable) return Task.FromResult<(decimal?, string?)>((null, null));

        return AskAsync();

        async Task<(decimal?, string?)> AskAsync()
        {
            var rating = await provider.FetchRatingAsync(item.ImdbId, item.TmdbId, item.TvdbId, item.GetType().Name, cancellationToken);
            return rating == null && !provider.IsCurrentlyAvailable ? (null, null) : (rating, provider.RatingSourceName);
        }
    }

    public IReadOnlyDictionary<string, string> RatingSourceNames =>
        _ratingsProviders
            .GroupBy(provider => provider.Id)
            .ToDictionary(group => group.Key, group => group.First().RatingSourceName);

    private static string MetadataProviderIdOf(MediaItem item) => item.Library?.MetadataProviderId ?? TmdbMetadataProviderId;

    private static bool TakesItsPictureFromItsMetadata(MediaItem item) => item is Episode;

    private static bool UsesLocalArtworkProvider(MediaItem item) =>
        StaysLocal(item) || item.Library?.ArtworkProviderId == LocalArtworkProvider.ProviderId;

    private static bool StaysLocal(MediaItem item) =>
        StaysLocal(item.Library, TitleIsUnmatched(item));

    private static bool StaysLocal(MediaLibrary? library, bool titleIsUnmatched) =>
        (library is { } known && !known.Type.LooksUpMetadataOnline()) || titleIsUnmatched;

    private static bool TitleIsUnmatched(MediaItem item) => TitleOf(item)?.IsLocked(MediaMatchManager.UnmatchedLock) == true;

    private static MediaItem? TitleOf(MediaItem item) => item switch
    {
        Episode episode => episode.Season?.TvShow,
        Season season => season.TvShow,
        _ => item
    };

    private async Task<List<MediaArtwork>> FindLocalArtworkAsync(MediaItem item)
    {
        if (item?.Library == null) return [];
        if (!item.Library.PreferLocalArtwork && !UsesLocalArtworkProvider(item)) return [];

        var found = await _localMedia.FindArtworkAsync(item.Id);
        if (!StaysLocal(item)) return found;

        var frames = await _frames.GetFrameArtworkAsync(item,
            needsPoster: found.All(a => a.Kind != Vora.Domain.Enums.ArtworkKind.Poster),
            needsBackdrop: found.All(a => a.Kind != Vora.Domain.Enums.ArtworkKind.Backdrop));
        return [.. found, .. frames];
    }

    private async Task<List<MediaArtwork>> FetchProviderArtworkAsync(MediaItem item)
    {
        var artworkEntities = new List<MediaArtwork>();
        if (item?.Library == null || UsesLocalArtworkProvider(item) || TakesItsPictureFromItsMetadata(item)) return artworkEntities;

        var providerIdToUse = item.Library.ArtworkProviderId ?? TmdbArtworkProviderId;
        var provider = _artworkProviders.FirstOrDefault(p => p.Id == providerIdToUse) ?? _artworkProviders.FirstOrDefault(p => p.Id == TmdbArtworkProviderId);
        if (provider == null) return artworkEntities;

        var localPath = item.MediaParts.FirstOrDefault()?.FilePath;
        if (!string.IsNullOrEmpty(localPath)) localPath = Path.GetDirectoryName(localPath);

        var results = await provider.GetArtworkAsync(item.TmdbId, item.TvdbId, item.ImdbId, item.GetType().Name, localPath, item.Title);

        artworkEntities.AddRange(results.Select(r => new MediaArtwork
        {
            MediaItemId = item.Id,
            Url = r.Url,
            Kind = (Vora.Domain.Enums.ArtworkKind)r.Kind,
            Language = r.Language,
            Width = r.Width,
            Height = r.Height,
            VoteAverage = r.VoteAverage,
            ProviderId = provider.Id
        }));

        return artworkEntities;
    }
}
