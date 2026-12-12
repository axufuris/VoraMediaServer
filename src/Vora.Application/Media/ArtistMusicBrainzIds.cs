using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Vora.Domain.Entities.Media;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Media;

public enum ArtistIdLookup
{
    Found = 0,
    NoMatch = 1,
    Unavailable = 2,
}

public sealed record ArtistIdResolution(ArtistIdLookup Outcome, string? MusicBrainzId)
{
    public static ArtistIdResolution NoMatch { get; } = new(ArtistIdLookup.NoMatch, null);
    public static ArtistIdResolution Unavailable { get; } = new(ArtistIdLookup.Unavailable, null);
    public static ArtistIdResolution Of(string id) => new(ArtistIdLookup.Found, id);
}

public interface IArtistMusicBrainzIds
{
    Task<ArtistIdResolution> ResolveAsync(string artistName, string? knownId, CancellationToken cancellationToken);
}

public class ArtistMusicBrainzIds : IArtistMusicBrainzIds
{
    public const int MinimumScore = 90;
    public static readonly TimeSpan RememberMissFor = TimeSpan.FromDays(7);

    private readonly IMusicBrainzArtistSearch? _search;
    private readonly IMemoryCache _cache;
    private readonly ILogger<ArtistMusicBrainzIds> _logger;

    public ArtistMusicBrainzIds(IEnumerable<IMusicBrainzArtistSearch> searches, IMemoryCache cache, ILogger<ArtistMusicBrainzIds> logger)
    {
        _search = searches.FirstOrDefault();
        _cache = cache;
        _logger = logger;
    }

    public async Task<ArtistIdResolution> ResolveAsync(string artistName, string? knownId, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(knownId) && Guid.TryParse(knownId, out _)) return ArtistIdResolution.Of(knownId.Trim());

        var key = MusicNameKey.Normalize(artistName);
        if (key.Length == 0) return ArtistIdResolution.NoMatch;
        if (_cache.TryGetValue(MissKey(key), out _)) return ArtistIdResolution.NoMatch;
        if (_search == null) return ArtistIdResolution.Unavailable;

        var result = await _search.SearchArtistsAsync(artistName, cancellationToken);
        if (!result.Answered) return ArtistIdResolution.Unavailable;

        var id = Pick(artistName, result.Candidates);
        if (id == null)
        {
            _cache.Set(MissKey(key), true, RememberMissFor);
            _logger.LogDebug("MusicBrainz has no unambiguous match for artist {Artist}; not asking again for {Days} days.", artistName, (int)RememberMissFor.TotalDays);
            return ArtistIdResolution.NoMatch;
        }
        return ArtistIdResolution.Of(id);
    }

    internal static string? Pick(string artistName, IReadOnlyList<MusicBrainzArtistCandidate> candidates)
    {
        var key = MusicNameKey.Normalize(artistName);
        var exact = candidates
            .Where(c => c.Score >= MinimumScore && MusicNameKey.Normalize(c.Name) == key && Guid.TryParse(c.MusicBrainzId, out _))
            .OrderByDescending(c => c.Score)
            .ToList();
        if (exact.Count == 0) return null;
        if (exact.Count > 1 && exact[1].Score == exact[0].Score && !string.Equals(exact[0].MusicBrainzId, exact[1].MusicBrainzId, StringComparison.OrdinalIgnoreCase)) return null;
        return exact[0].MusicBrainzId.ToLowerInvariant();
    }

    private static string MissKey(string normalizedName) => "musicbrainz-artist-miss:" + normalizedName;
}
