using Vora.Plugins.Dtos;

namespace Vora.Plugins.Interfaces;

public interface IMetadataProvider : IVoraPlugin
{
    Task<MetadataResult?> FetchMovieMetadataAsync(string query, int? year = null, CancellationToken cancellationToken = default);
    Task<MetadataResult?> FetchTvShowMetadataAsync(string query, int? year = null, CancellationToken cancellationToken = default);
    Task<MetadataResult?> FetchMovieMetadataByIdAsync(string id, string source, CancellationToken cancellationToken = default);
    Task<MetadataResult?> FetchTvShowMetadataByIdAsync(string id, string source, CancellationToken cancellationToken = default);
    Task<MetadataResult?> FetchEpisodeMetadataAsync(string showTmdbId, int seasonNumber, int episodeNumber, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<int, MetadataResult>?> FetchSeasonEpisodesAsync(string showId, int seasonNumber, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyDictionary<int, MetadataResult>?>(null);
    Task<MetadataResult?> FetchSeasonMetadataAsync(string showId, string source, int seasonNumber, CancellationToken cancellationToken = default)
        => Task.FromResult<MetadataResult?>(null);
    Task<IReadOnlyList<VideoResult>?> FetchSeasonVideosAsync(string showId, string source, int seasonNumber, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<VideoResult>?>(null);
    Task<IReadOnlyList<VideoResult>?> FetchVideosAsync(string tmdbId, bool isShow, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<VideoResult>?>(null);
    Task<ActorMetadataResult?> FetchActorMetadataAsync(int personId, CancellationToken cancellationToken = default);
    Task<string?> FetchCollectionOverviewAsync(int collectionId, CancellationToken cancellationToken = default)
        => Task.FromResult<string?>(null);
    Task<int?> FindCollectionIdAsync(string name, CancellationToken cancellationToken = default)
        => Task.FromResult<int?>(null);
    Task<List<string>?> FetchKeywordsAsync(string tmdbId, bool isShow, CancellationToken cancellationToken = default)
        => Task.FromResult<List<string>?>(null);
    Task<IReadOnlyList<MetadataSearchCandidate>> SearchMovieCandidatesAsync(string query, int? year = null, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<MetadataSearchCandidate>>([]);
    Task<IReadOnlyList<MetadataSearchCandidate>> SearchTvShowCandidatesAsync(string query, int? year = null, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<MetadataSearchCandidate>>([]);
}
