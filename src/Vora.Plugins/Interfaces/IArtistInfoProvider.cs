namespace Vora.Plugins.Interfaces;

public interface IArtistInfoProvider : IVoraPlugin
{
    Task<ArtistInfo> GetArtistInfoAsync(ArtistQuery artist, bool includeBiography, CancellationToken cancellationToken);
}

public sealed class ArtistInfo
{
    public PopularityLookupOutcome Outcome { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
    public string? Biography { get; init; }
    public string? BiographySource { get; init; }

    public static ArtistInfo NotFound { get; } = new() { Outcome = PopularityLookupOutcome.NotFound };
    public static ArtistInfo Unavailable { get; } = new() { Outcome = PopularityLookupOutcome.Unavailable };
}

public interface IMusicBrainzArtistSearch
{
    Task<MusicBrainzArtistSearchResult> SearchArtistsAsync(string name, CancellationToken cancellationToken);
}

public sealed class MusicBrainzArtistSearchResult
{
    public bool Answered { get; init; }
    public IReadOnlyList<MusicBrainzArtistCandidate> Candidates { get; init; } = Array.Empty<MusicBrainzArtistCandidate>();

    public static MusicBrainzArtistSearchResult NoAnswer { get; } = new() { Answered = false };
}

public sealed record MusicBrainzArtistCandidate(string MusicBrainzId, string Name, int Score);

public interface IListeningTokenSource
{
    Task<string?> GetLinkedTokenAsync(string providerId, CancellationToken cancellationToken);
}
