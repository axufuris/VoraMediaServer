using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Application.Media.Dtos;

public class OnlineMarkerTargetDto
{
    public Guid MediaItemId { get; set; }
    public bool IsEpisode { get; set; }
    public bool IsMovie { get; set; }
    public string? TmdbId { get; set; }
    public string? TvdbId { get; set; }
    public string? ImdbId { get; set; }
    public string? EpisodeTvdbId { get; set; }
    public int? SeasonNumber { get; set; }
    public int? EpisodeNumber { get; set; }
    public TimeSpan? Duration { get; set; }
    public MarkerSource MarkerSource { get; set; }
    public bool FindMarkersOnPlayback { get; set; }
    public EpisodeOrdering EpisodeOrder { get; set; }
    public LibraryType LibraryType { get; set; }
    public List<string>? LockedFields { get; set; }
    public DateTime? OnlineMarkersCheckedAt { get; set; }
    public DateTime? MarkersAnalyzedAt { get; set; }

    public bool LooksUpOnline =>
        (IsMovie || IsEpisode) && LibraryType.DetectsMarkers() && MarkerSource is MarkerSource.OnlinePreferred or MarkerSource.OnlineOnly;

    public bool AreMarkersLocked =>
        LockedFields != null && LockedFields.Contains("Markers", StringComparer.OrdinalIgnoreCase);
}

public class MarkerShareCandidateDto
{
    public Guid MarkerId { get; set; }
    public Guid MediaItemId { get; set; }
    public MarkerType Type { get; set; }
    public TimeSpan Start { get; set; }
    public TimeSpan End { get; set; }
    public MarkerOrigin Origin { get; set; }
    public bool IsEpisode { get; set; }
    public string? TmdbId { get; set; }
    public string? TvdbId { get; set; }
    public string? ImdbId { get; set; }
    public string? EpisodeTvdbId { get; set; }
    public int? SeasonNumber { get; set; }
    public int? EpisodeNumber { get; set; }
    public TimeSpan? Duration { get; set; }
    public EpisodeOrdering EpisodeOrder { get; set; }
}
