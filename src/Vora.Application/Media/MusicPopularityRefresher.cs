using Microsoft.Extensions.Logging;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.MusicBrainz;

namespace Vora.Application.Media;

public interface IMusicPopularityRefresher
{
    Task<int> RefreshDueArtistsAsync(CancellationToken cancellationToken);
    Task<int> RefreshLibraryArtistsAsync(Guid libraryId, DateTime refreshedBefore, CancellationToken cancellationToken);
}

public class MusicPopularityRefresher : IMusicPopularityRefresher
{
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(30);
    public const int MaxArtistsPerRun = 500;
    public const int TopTracksPerArtist = 100;
    public const int TopAlbumsPerArtist = 50;
    public const int MaxTagsPerArtist = 10;
    public const int MaxBiographyLength = 8000;
    public const string MusicBrainzTagSource = "musicbrainz";
    public const string LastFmTagSource = "lastfm";

    private static readonly TimeSpan PauseBetweenArtists = TimeSpan.FromMilliseconds(750);

    private readonly IMusicRepository _repository;
    private readonly IMusicDataSources _sources;
    private readonly IArtistMusicBrainzIds _musicBrainzIds;
    private readonly ITaskProgressReporter _progress;
    private readonly ILogger<MusicPopularityRefresher> _logger;
    private readonly Func<TimeSpan, CancellationToken, Task> _pause;

    public MusicPopularityRefresher(
        IMusicRepository repository,
        IMusicDataSources sources,
        IArtistMusicBrainzIds musicBrainzIds,
        ITaskProgressReporter progress,
        ILogger<MusicPopularityRefresher> logger)
        : this(repository, sources, musicBrainzIds, progress, logger, Task.Delay)
    {
    }

    internal MusicPopularityRefresher(
        IMusicRepository repository,
        IMusicDataSources sources,
        IArtistMusicBrainzIds musicBrainzIds,
        ITaskProgressReporter progress,
        ILogger<MusicPopularityRefresher> logger,
        Func<TimeSpan, CancellationToken, Task> pause)
    {
        _repository = repository;
        _sources = sources;
        _musicBrainzIds = musicBrainzIds;
        _progress = progress;
        _logger = logger;
        _pause = pause;
    }

    private sealed record Sources(IReadOnlyList<IArtistPopularityProvider> Popularity, IReadOnlyList<IArtistInfoProvider> ArtistInfo)
    {
        public bool IsEmpty => Popularity.Count == 0 && ArtistInfo.Count == 0;
    }

    // Result is the first provider that knows the artist (its totals, tags and
    // biography) with each top list taken from the first provider that had one.
    private sealed record PopularityAnswer(ArtistPopularity Result, MusicPopularitySource? Source, MusicPopularitySource? TrackSource, MusicPopularitySource? AlbumSource);

    public async Task<int> RefreshDueArtistsAsync(CancellationToken cancellationToken)
    {
        var sources = await SourcesAsync(cancellationToken);
        if (sources.IsEmpty) return 0;

        var due = await _repository.GetArtistsDueForPopularityRefreshAsync(DateTime.UtcNow - StaleAfter, MaxArtistsPerRun);
        return await RefreshAsync(sources, due, cancellationToken);
    }

    public async Task<int> RefreshLibraryArtistsAsync(Guid libraryId, DateTime refreshedBefore, CancellationToken cancellationToken)
    {
        var sources = await SourcesAsync(cancellationToken);
        if (sources.IsEmpty)
        {
            _logger.LogWarning("Music popularity was not refreshed: ListenBrainz, MusicBrainz and Last.fm are all turned off on the Plugins page.");
            return 0;
        }

        var artists = await _repository.GetLibraryArtistsForPopularityRefreshAsync(libraryId, refreshedBefore);
        return await RefreshAsync(sources, artists, cancellationToken);
    }

    private async Task<Sources> SourcesAsync(CancellationToken cancellationToken) =>
        new(await _sources.PopularityAsync(cancellationToken), await _sources.ArtistInfoAsync(cancellationToken));

    private async Task<int> RefreshAsync(Sources sources, IReadOnlyList<PopularityRefreshTarget> due, CancellationToken cancellationToken)
    {
        if (due.Count == 0) return 0;

        var outForRun = new HashSet<string>(StringComparer.Ordinal);
        var musicBrainzOut = false;
        var refreshed = 0;
        var leftForNextRun = 0;
        for (var i = 0; i < due.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var target = due[i];
            _progress.Report($"Fetching popularity {i + 1}/{due.Count}: {target.ArtistName}");

            var artist = await _repository.GetArtistCatalogForUpdateAsync(target.ArtistId);
            if (artist == null) continue;

            // MusicBrainz not answering takes only MusicBrainz out of the run, the way
            // a provider out of API calls is: an artist with a stored id still goes to
            // ListenBrainz, and one without goes to Last.fm by name.
            var resolution = musicBrainzOut
                ? StoredId(artist)
                : await WhileBusyAsync(
                    () => _musicBrainzIds.ResolveAsync(artist.Name, artist.MusicBrainzId, cancellationToken),
                    r => r.Outcome == ArtistIdLookup.Unavailable, "MusicBrainz", artist.Name, cancellationToken);
            if (resolution.Outcome == ArtistIdLookup.Unavailable && !musicBrainzOut)
            {
                musicBrainzOut = true;
                outForRun.Add(MusicBrainzMetadataProvider.PluginId);
                _logger.LogWarning(
                    "MusicBrainz is not answering; the rest of this music popularity refresh goes without it. Artists without a stored MusicBrainz id are asked of the other sources by name, and are asked again on the next run.");
            }
            var idUnknown = resolution.Outcome == ArtistIdLookup.Unavailable;
            if (resolution.MusicBrainzId != null && string.IsNullOrWhiteSpace(artist.MusicBrainzId) && !artist.IsLocked(nameof(Artist.MusicBrainzId)))
            {
                artist.MusicBrainzId = resolution.MusicBrainzId;
            }
            var query = QueryFor(artist, resolution.MusicBrainzId);

            var popularity = await AskPopularityAsync(sources.Popularity, query, outForRun, cancellationToken);
            if (sources.Popularity.Count > 0 && popularity == null)
            {
                StopWarning(refreshed, due.Count, string.Join(" and ", sources.Popularity.Select(p => p.ProviderName)));
                break;
            }
            if (idUnknown && popularity?.Result.Outcome != PopularityLookupOutcome.Found)
            {
                // Without its id the artist is unknown to ListenBrainz, which is not the
                // same as having no listeners: keep its figures and ask again next run.
                leftForNextRun++;
                continue;
            }

            var needsBiography = string.IsNullOrWhiteSpace(artist.Biography) && !artist.IsLocked(nameof(Artist.Biography));
            var info = await AskArtistInfoAsync(sources.ArtistInfo, query, needsBiography, outForRun, cancellationToken);
            if (sources.Popularity.Count == 0 && info == null && sources.ArtistInfo.All(p => outForRun.Contains(p.Id)))
            {
                StopWarning(refreshed, due.Count, string.Join(" and ", sources.ArtistInfo.Select(p => p.ProviderName)));
                break;
            }

            var stamped = artist.PopularityRefreshedAt;
            Apply(artist, popularity?.Result, popularity?.Source, info, DateTime.UtcNow, popularity?.TrackSource, popularity?.AlbumSource);
            if (idUnknown)
            {
                // Figures by name for now; the artist stays due so the next run, with
                // MusicBrainz back, gives it its id and ListenBrainz's figures.
                artist.PopularityRefreshedAt = stamped;
            }

            var tags = TagsFrom(info, popularity?.Result);
            if (tags != null)
            {
                await _repository.StageArtistTagsAsync(artist.Id, tags.Value.Tags.Take(MaxTagsPerArtist).ToList(), tags.Value.Source);
            }
            await _repository.SaveMusicChangesAsync(cancellationToken);
            refreshed++;

            await _pause(PauseBetweenArtists, cancellationToken);
        }

        _progress.Report(null);

        if (refreshed > 0)
        {
            _logger.LogInformation("Refreshed music popularity for {Refreshed} artist(s).", refreshed);
        }
        if (leftForNextRun > 0)
        {
            _logger.LogInformation(
                "{Left} artist(s) without a stored MusicBrainz id were left for the next run because MusicBrainz was not answering.", leftForNextRun);
        }

        return refreshed;
    }

    private static ArtistIdResolution StoredId(Artist artist) =>
        !string.IsNullOrWhiteSpace(artist.MusicBrainzId) && Guid.TryParse(artist.MusicBrainzId, out _)
            ? ArtistIdResolution.Of(artist.MusicBrainzId.Trim())
            : ArtistIdResolution.Unavailable;

    internal static ArtistQuery QueryFor(Artist artist, string? musicBrainzId)
    {
        var recordings = Ids(artist.Albums.SelectMany(a => a.Tracks).Select(t => t.MusicBrainzRecordingId));
        var releaseGroups = Ids(artist.Albums.Select(a => a.MusicBrainzId));
        return new ArtistQuery(artist.Name, musicBrainzId) { RecordingMusicBrainzIds = recordings, ReleaseGroupMusicBrainzIds = releaseGroups };
    }

    private static IReadOnlyList<string> Ids(IEnumerable<string?> values)
    {
        var ids = values
            .Where(v => !string.IsNullOrWhiteSpace(v) && Guid.TryParse(v, out _))
            .Select(v => v!.Trim().ToLowerInvariant())
            .Distinct()
            .ToList();
        return ids.Count == 0 ? Array.Empty<string>() : ids;
    }

    // MusicBrainz answers "busy" (503) now and then even at one request a second.
    // One such answer used to end the whole run; it is asked again after a wait,
    // and the run stops only when it is still not answering.
    internal static readonly TimeSpan[] BusyRetryWaits = { TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60) };

    private async Task<T> WhileBusyAsync<T>(Func<Task<T>> ask, Func<T, bool> busy, string service, string artistName, CancellationToken cancellationToken)
    {
        var answer = await ask();
        foreach (var wait in BusyRetryWaits)
        {
            if (!busy(answer)) break;
            _logger.LogDebug("{Service} did not answer for {Artist}; asking again in {Seconds} s.", service, artistName, (int)wait.TotalSeconds);
            await _pause(wait, cancellationToken);
            answer = await ask();
        }
        return answer;
    }

    private void StopWarning(int refreshed, int due, string service) =>
        _logger.LogWarning(
            "Stopping the music popularity refresh after {Refreshed} of {Due} artists: {Service} is not answering. The rest are asked on the next run.",
            refreshed, due, service);

    private async Task<PopularityAnswer?> AskPopularityAsync(
        IReadOnlyList<IArtistPopularityProvider> providers, ArtistQuery query, HashSet<string> outForRun, CancellationToken cancellationToken)
    {
        PopularityAnswer? notFound = null;
        ArtistPopularity? found = null;
        MusicPopularitySource? source = null;
        IReadOnlyList<NamedPopularity> tracks = Array.Empty<NamedPopularity>();
        IReadOnlyList<NamedPopularity> albums = Array.Empty<NamedPopularity>();
        MusicPopularitySource? trackSource = null;
        MusicPopularitySource? albumSource = null;

        foreach (var provider in providers)
        {
            // The first provider that knows the artist gives its totals. A later one
            // is asked only for a top list that answer left empty, such as
            // ListenBrainz without a user token beside a Last.fm Pro key.
            if (found != null && tracks.Count > 0 && albums.Count > 0) break;
            if (outForRun.Contains(provider.Id)) continue;

            var result = await provider.GetArtistPopularityAsync(query, TopTracksPerArtist, TopAlbumsPerArtist, cancellationToken);
            switch (result.Outcome)
            {
                case PopularityLookupOutcome.Found:
                    var from = SourceOf(provider.PopularitySource);
                    if (found == null)
                    {
                        found = result;
                        source = from;
                    }
                    if (tracks.Count == 0 && result.TopTracks.Count > 0)
                    {
                        tracks = result.TopTracks;
                        trackSource = from;
                    }
                    if (albums.Count == 0 && result.TopAlbums.Count > 0)
                    {
                        albums = result.TopAlbums;
                        albumSource = from;
                    }
                    break;
                case PopularityLookupOutcome.NotFound:
                    if (found == null) notFound ??= new PopularityAnswer(result, null, null, null);
                    break;
                default:
                    outForRun.Add(provider.Id);
                    _logger.LogDebug("{Provider} is not answering popularity lookups ({Problem}); the rest of this run goes without it.", provider.ProviderName, result.Problem ?? "no answer");
                    break;
            }
        }

        if (found == null) return notFound;
        var merged = new ArtistPopularity
        {
            Outcome = PopularityLookupOutcome.Found,
            Listeners = found.Listeners,
            Plays = found.Plays,
            TopTracks = tracks,
            TopAlbums = albums,
            Tags = found.Tags,
            Biography = found.Biography,
        };
        return new PopularityAnswer(merged, source, trackSource ?? source, albumSource ?? source);
    }

    private async Task<ArtistInfo?> AskArtistInfoAsync(
        IReadOnlyList<IArtistInfoProvider> providers, ArtistQuery query, bool includeBiography, HashSet<string> outForRun, CancellationToken cancellationToken)
    {
        ArtistInfo? notFound = null;
        foreach (var provider in providers)
        {
            if (outForRun.Contains(provider.Id)) continue;

            var info = await WhileBusyAsync(
                () => provider.GetArtistInfoAsync(query, includeBiography, cancellationToken),
                i => i.Outcome == PopularityLookupOutcome.Unavailable, provider.ProviderName, query.Name, cancellationToken);
            if (info.Outcome == PopularityLookupOutcome.Found) return info;
            if (info.Outcome == PopularityLookupOutcome.NotFound)
            {
                notFound ??= info;
                continue;
            }
            outForRun.Add(provider.Id);
            _logger.LogDebug("{Provider} is not answering artist lookups; the rest of this run goes without it.", provider.ProviderName);
        }
        return notFound;
    }

    internal static (IReadOnlyList<string> Tags, string Source)? TagsFrom(ArtistInfo? info, ArtistPopularity? popularity)
    {
        if (info is { Outcome: PopularityLookupOutcome.Found, Tags.Count: > 0 }) return (info.Tags, MusicBrainzTagSource);
        if (popularity is { Outcome: PopularityLookupOutcome.Found, Tags.Count: > 0 }) return (popularity.Tags, LastFmTagSource);
        return null;
    }

    internal static MusicPopularitySource? SourceOf(string? name) =>
        Enum.TryParse<MusicPopularitySource>(name, ignoreCase: true, out var source) ? source : null;

    internal static void Apply(
        Artist artist, ArtistPopularity? popularity, MusicPopularitySource? source, ArtistInfo? info, DateTime refreshedAt,
        MusicPopularitySource? trackSource = null, MusicPopularitySource? albumSource = null)
    {
        trackSource ??= source;
        albumSource ??= source;
        artist.PopularityRefreshedAt = refreshedAt;
        ApplyBiography(artist, popularity, info);

        if (popularity == null) return;
        if (popularity.Outcome == PopularityLookupOutcome.NotFound)
        {
            Clear(artist);
            return;
        }
        if (popularity.Outcome != PopularityLookupOutcome.Found) return;

        artist.GlobalListeners = popularity.Listeners;
        artist.GlobalPlays = popularity.Plays;
        artist.PopularitySource = popularity.Listeners == null && popularity.Plays == null ? null : source;

        var albums = new PopularityIndex(popularity.TopAlbums);
        var tracks = new PopularityIndex(popularity.TopTracks);

        foreach (var album in artist.Albums)
        {
            var a = albums.Find(album.MusicBrainzId, album.Title);
            album.GlobalPlays = a?.Plays;
            album.PopularitySource = album.GlobalPlays == null ? null : albumSource;

            foreach (var track in album.Tracks)
            {
                var t = tracks.Find(track.MusicBrainzRecordingId, track.Title);
                track.GlobalListeners = t?.Listeners;
                track.GlobalPlays = t?.Plays;
                track.PopularitySource = track.GlobalListeners == null && track.GlobalPlays == null ? null : trackSource;
            }
        }
    }

    private static void ApplyBiography(Artist artist, ArtistPopularity? popularity, ArtistInfo? info)
    {
        if (!string.IsNullOrWhiteSpace(artist.Biography) || artist.IsLocked(nameof(Artist.Biography))) return;

        string text;
        ArtistBiographySource? source;
        if (info is { Outcome: PopularityLookupOutcome.Found, Biography: { } fromInfo } && !string.IsNullOrWhiteSpace(fromInfo))
        {
            text = fromInfo;
            source = Enum.TryParse<ArtistBiographySource>(info.BiographySource, ignoreCase: true, out var parsed) ? parsed : null;
        }
        else if (popularity is { Outcome: PopularityLookupOutcome.Found, Biography: { } fromPopularity } && !string.IsNullOrWhiteSpace(fromPopularity))
        {
            text = fromPopularity;
            source = ArtistBiographySource.LastFm;
        }
        else
        {
            return;
        }

        artist.Biography = text.Length > MaxBiographyLength ? text[..MaxBiographyLength].TrimEnd() : text;
        artist.BiographySource = source;
    }

    private static void Clear(Artist artist)
    {
        artist.GlobalListeners = null;
        artist.GlobalPlays = null;
        artist.PopularitySource = null;
        foreach (var album in artist.Albums)
        {
            album.GlobalPlays = null;
            album.PopularitySource = null;
            foreach (var track in album.Tracks)
            {
                track.GlobalListeners = null;
                track.GlobalPlays = null;
                track.PopularitySource = null;
            }
        }
    }

    private sealed class PopularityIndex
    {
        private readonly Dictionary<string, NamedPopularity> _byMbid = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, NamedPopularity> _byName = new(StringComparer.Ordinal);

        public PopularityIndex(IEnumerable<NamedPopularity> items)
        {
            foreach (var item in items)
            {
                if (!string.IsNullOrWhiteSpace(item.MusicBrainzId)) _byMbid.TryAdd(item.MusicBrainzId.Trim(), item);
                var key = MusicNameKey.Normalize(item.Name);
                if (key.Length > 0) _byName.TryAdd(key, item);
            }
        }

        public NamedPopularity? Find(string? musicBrainzId, string name)
        {
            if (!string.IsNullOrWhiteSpace(musicBrainzId) && _byMbid.TryGetValue(musicBrainzId.Trim(), out var byId)) return byId;
            return _byName.TryGetValue(MusicNameKey.Normalize(name), out var byName) ? byName : null;
        }
    }
}
