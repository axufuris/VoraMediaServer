using System.Linq.Expressions;
using Vora.Domain.Entities.Library;
using Vora.Domain.Enums;

namespace Vora.Application.Libraries.ViewModels;

public class MediaLibraryVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public List<string> FolderPaths { get; set; } = new();
    public string? ScannerRegex { get; set; }
    public List<string> ExcludeFilters { get; set; } = new();
    public bool EnableRealTimeWatching { get; set; }
    public bool IsBeingWatched { get; set; }
    public int MinimumCollectionSize { get; set; }
    public string? DefaultAgeRating { get; set; }
    public bool HideProtectedBooks { get; set; }

    public string MetadataProviderId { get; set; } = string.Empty;
    public bool FindExtras { get; set; }
    public bool OnlyShowTrailers { get; set; }
    public bool EnableVideoPreviewThumbnails { get; set; }
    public bool EnableCreditsDetection { get; set; }
    public bool EnablePreviewDetection { get; set; }
    public string? ThirdPartyRating1ProviderId { get; set; }
    public string? ThirdPartyRating2ProviderId { get; set; }
    public string? ArtworkProviderId { get; set; }
    public int LocalMetadataMode { get; set; }
    public bool PreferLocalArtwork { get; set; }
    public bool EnableReadAlong { get; set; }
    public bool SaveReadAlongBesideBooks { get; set; }
    public bool ReadComicTextAhead { get; set; }

    public int EpisodeSorting { get; set; }
    public int EpisodeOrder { get; set; }
    public bool UseSeasonTitles { get; set; }
    public int SeasonsDisplay { get; set; }
    public bool EnableIntroDetection { get; set; }
    public MarkerSource MarkerSource { get; set; }
    public bool FindMarkersOnPlayback { get; set; }

    public static Expression<Func<MediaLibrary, MediaLibraryVM>> Projection =>
        l => new MediaLibraryVM
        {
            Id = l.Id,
            Name = l.Name,
            Type = l.Type == LibraryType.Movie ? "Movie"
                : l.Type == LibraryType.TvShow ? "TvShow"
                : l.Type == LibraryType.Music ? "Music"
                : l.Type == LibraryType.HomeVideo ? "HomeVideo"
                : l.Type == LibraryType.LiveTv ? "LiveTv"
                : l.Type == LibraryType.Audiobook ? "Audiobook"
                : l.Type == LibraryType.EBook ? "EBook"
                : l.Type == LibraryType.Comic ? "Comic"
                : "Unknown",
            FolderPaths = l.FolderPaths,
            ScannerRegex = l.ScannerRegex,
            ExcludeFilters = l.ExcludeFilters,
            MetadataProviderId = l.MetadataProviderId,
            FindExtras = l.FindExtras,
            OnlyShowTrailers = l.OnlyShowTrailers,
            EnableVideoPreviewThumbnails = l.EnableVideoPreviewThumbnails,
            EnableCreditsDetection = l.EnableCreditsDetection,
            EnablePreviewDetection = l.EnablePreviewDetection,
            EpisodeSorting = (int)l.EpisodeSorting,
            EpisodeOrder = (int)l.EpisodeOrder,
            UseSeasonTitles = l.UseSeasonTitles,
            SeasonsDisplay = (int)l.SeasonsDisplay,
            EnableIntroDetection = l.EnableIntroDetection,
            MarkerSource = l.MarkerSource,
            FindMarkersOnPlayback = l.FindMarkersOnPlayback,
            MinimumCollectionSize = l.MinimumCollectionSize,
            DefaultAgeRating = l.DefaultAgeRating,
            HideProtectedBooks = l.HideProtectedBooks,
            ThirdPartyRating1ProviderId = l.ThirdPartyRating1ProviderId,
            ThirdPartyRating2ProviderId = l.ThirdPartyRating2ProviderId,
            ArtworkProviderId = l.ArtworkProviderId,
            LocalMetadataMode = (int)l.LocalMetadataMode,
            PreferLocalArtwork = l.PreferLocalArtwork,
            EnableReadAlong = l.EnableReadAlong,
            SaveReadAlongBesideBooks = l.SaveReadAlongBesideBooks,
            ReadComicTextAhead = l.ReadComicTextAhead,
            EnableRealTimeWatching = l.EnableRealTimeWatching
        };
}
