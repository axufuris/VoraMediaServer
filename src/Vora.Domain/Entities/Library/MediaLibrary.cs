using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Domain.Entities.Library;

public class MediaLibrary
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public LibraryType Type { get; set; }

    public List<string> FolderPaths { get; set; } = new();
    public string? ScannerRegex { get; set; }

    // Substrings that, if present in a file's name, cause the scanner to skip
    // the file entirely (e.g. ".TDARR" for files still awaiting transcode).
    public List<string> ExcludeFilters { get; set; } = new();

    public string MetadataProviderId { get; set; } = "tmdb_metadata";
    public string? ArtworkProviderId { get; set; }
    public string? ThirdPartyRating1ProviderId { get; set; }
    public string? ThirdPartyRating2ProviderId { get; set; }

    public LocalMetadataMode LocalMetadataMode { get; set; } = LocalMetadataMode.Off;
    public bool PreferLocalArtwork { get; set; }

    public bool EnableReadAlong { get; set; } = true;
    public bool ReadComicTextAhead { get; set; }
    public bool SaveReadAlongBesideBooks { get; set; }

    public string? DefaultAgeRating { get; set; }
    public bool HideProtectedBooks { get; set; }

    public bool EnableRealTimeWatching { get; set; } = true;
    public bool FindExtras { get; set; } = true;
    public bool OnlyShowTrailers { get; set; }
    public bool EnableVideoPreviewThumbnails { get; set; }

    public int MinimumCollectionSize { get; set; } = 3;

    public bool EnableCreditsDetection { get; set; }
    public bool EnablePreviewDetection { get; set; }
    public bool EnableIntroDetection { get; set; } = true;
    public MarkerSource MarkerSource { get; set; } = MarkerSource.ServerDetection;
    public bool FindMarkersOnPlayback { get; set; }

    public EpisodeSortOrder EpisodeSorting { get; set; } = EpisodeSortOrder.OldestFirst;
    public EpisodeOrdering EpisodeOrder { get; set; } = EpisodeOrdering.TheTvdb;
    public SeasonDisplayMode SeasonsDisplay { get; set; } = SeasonDisplayMode.Show;
    public bool UseSeasonTitles { get; set; } = true;

    public virtual ICollection<MediaItem> MediaItems { get; set; } = new List<MediaItem>();
}
