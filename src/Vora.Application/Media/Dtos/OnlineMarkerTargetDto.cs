using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;

namespace Vora.Application.Media.Dtos;

public class MarkerTitleDto
{
    public bool IsEpisode { get; set; }
    public RemoteExternalIdsDto ExternalIds { get; set; } = new();
    public RemoteExternalIdsDto? EpisodeIds { get; set; }
    public int? SeasonNumber { get; set; }
    public int? EpisodeNumber { get; set; }
    public int? EndEpisodeNumber { get; set; }
    public TimeSpan? Duration { get; set; }
    public string? FilePath { get; set; }
    public EpisodeOrdering EpisodeOrder { get; set; }

    public bool HoldsSeveralEpisodes => EpisodeNumber is { } first && EndEpisodeNumber is { } last && last > first;
}

public class OnlineMarkerTargetDto : MarkerTitleDto
{
    public Guid MediaItemId { get; set; }
    public bool IsMovie { get; set; }
    public MarkerSource MarkerSource { get; set; }
    public bool FindMarkersOnPlayback { get; set; }
    public bool EnableIntroDetection { get; set; }
    public bool EnableCreditsDetection { get; set; }
    public LibraryType LibraryType { get; set; }
    public List<string>? LockedFields { get; set; }
    public DateTime? OnlineMarkersCheckedAt { get; set; }

    public bool LooksUpOnline =>
        (IsMovie || IsEpisode)
        && LibraryType.DetectsMarkers()
        && MarkerSources.LooksOnline(MarkerSource)
        && (EnableIntroDetection || EnableCreditsDetection);

    public bool AreMarkersLocked =>
        LockedFields != null && LockedFields.Contains(Vora.Application.Analysis.MarkerLock.Field, StringComparer.OrdinalIgnoreCase);

    public bool TakesOnline(MarkerType type) =>
        !HoldsSeveralEpisodes || type is MarkerType.Intro or MarkerType.Recap;

    public bool Wants(MarkerType type) => type switch
    {
        MarkerType.Intro or MarkerType.Recap => EnableIntroDetection,
        MarkerType.Credits => EnableCreditsDetection,
        _ => true,
    };
}

public class LibraryMarkerSettingsDto
{
    public Guid Id { get; set; }
    public LibraryType Type { get; set; }
    public MarkerSource MarkerSource { get; set; }
    public bool EnableIntroDetection { get; set; }
    public bool EnableCreditsDetection { get; set; }
    public bool FindMarkersOnPlayback { get; set; }

    public bool LooksUpOnline =>
        Type.DetectsMarkers() && MarkerSources.LooksOnline(MarkerSource) && (EnableIntroDetection || EnableCreditsDetection);
}

public class MarkerShareCandidateDto
{
    public Guid MarkerId { get; set; }
    public Guid MediaItemId { get; set; }
    public MarkerType Type { get; set; }
    public TimeSpan Start { get; set; }
    public TimeSpan End { get; set; }
    public MarkerTitleDto Title { get; set; } = new();
}
