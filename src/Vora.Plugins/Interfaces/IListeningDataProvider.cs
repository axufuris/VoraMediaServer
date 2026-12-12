namespace Vora.Plugins.Interfaces;

public interface IListeningDataProvider : IVoraPlugin
{
    Task<bool> IsConfiguredAsync(CancellationToken cancellationToken);
}

public interface IScrobblingProvider : IListeningDataProvider
{
    Task<bool> ScrobbleAsync(string credential, ScrobbleTrack track, DateTime playedAt, CancellationToken cancellationToken);

    Task<bool> UpdateNowPlayingAsync(string credential, ScrobbleTrack track, CancellationToken cancellationToken);
}

public interface IWebAuthScrobblingProvider : IScrobblingProvider
{
    Task<string?> GetAuthTokenAsync(CancellationToken cancellationToken);

    Task<string> BuildAuthUrlAsync(string token, CancellationToken cancellationToken);

    Task<ListeningSession?> ExchangeTokenForSessionAsync(string token, CancellationToken cancellationToken);
}

public interface IUserTokenScrobblingProvider : IScrobblingProvider
{
    Task<UserTokenCheck> ValidateTokenAsync(string token, CancellationToken cancellationToken);
}

public interface IArtistPopularityProvider : IListeningDataProvider
{
    string PopularitySource { get; }

    Task<ArtistPopularity> GetArtistPopularityAsync(ArtistQuery artist, int trackLimit, int albumLimit, CancellationToken cancellationToken);
}

public interface ISimilarArtistProvider : IListeningDataProvider
{
    string SimilaritySource { get; }

    Task<IReadOnlyList<SimilarArtistResult>> GetSimilarArtistsAsync(ArtistQuery artist, int limit, CancellationToken cancellationToken);
}

public sealed record ArtistQuery(string Name, string? MusicBrainzId)
{
    // The MusicBrainz recording and release-group ids of the artist's songs and
    // albums in the library, so a provider that can look them up one by one
    // (ListenBrainz) gives every tagged song and album a figure, not only the
    // ones in the artist's top lists.
    public IReadOnlyList<string> RecordingMusicBrainzIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ReleaseGroupMusicBrainzIds { get; init; } = Array.Empty<string>();
}

public enum PopularityLookupOutcome
{
    Found = 0,
    NotFound = 1,
    Unavailable = 2,
}

public sealed class ArtistPopularity
{
    public PopularityLookupOutcome Outcome { get; init; }
    public long? Listeners { get; init; }
    public long? Plays { get; init; }
    public IReadOnlyList<NamedPopularity> TopTracks { get; init; } = Array.Empty<NamedPopularity>();
    public IReadOnlyList<NamedPopularity> TopAlbums { get; init; } = Array.Empty<NamedPopularity>();
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
    public string? Biography { get; init; }
    public string? Problem { get; init; }

    public static ArtistPopularity NotFound { get; } = new() { Outcome = PopularityLookupOutcome.NotFound };
    public static ArtistPopularity Unavailable { get; } = new() { Outcome = PopularityLookupOutcome.Unavailable };

    public static ArtistPopularity UnavailableBecause(string problem) => new() { Outcome = PopularityLookupOutcome.Unavailable, Problem = problem };
}

public sealed class NamedPopularity
{
    public required string Name { get; init; }
    public string? MusicBrainzId { get; init; }
    public long? Listeners { get; init; }
    public long? Plays { get; init; }
}

public sealed class ScrobbleTrack
{
    public required string Artist { get; init; }
    public required string Title { get; init; }
    public string? Album { get; init; }
    public int? DurationSeconds { get; init; }
    public string? RecordingMusicBrainzId { get; init; }
    public string? ReleaseGroupMusicBrainzId { get; init; }
    public string? ArtistMusicBrainzId { get; init; }
}

public sealed class ListeningSession
{
    public required string SessionKey { get; init; }
    public required string Username { get; init; }
}

public enum UserTokenOutcome
{
    Valid = 0,
    Invalid = 1,
    Unavailable = 2,
}

public sealed class UserTokenCheck
{
    public UserTokenOutcome Outcome { get; init; }
    public string? UserName { get; init; }

    public static UserTokenCheck Invalid { get; } = new() { Outcome = UserTokenOutcome.Invalid };
    public static UserTokenCheck Unavailable { get; } = new() { Outcome = UserTokenOutcome.Unavailable };
}

public sealed class SimilarArtistResult
{
    public required string Name { get; init; }
    public string? MusicBrainzId { get; init; }
    public double Score { get; init; }
}
