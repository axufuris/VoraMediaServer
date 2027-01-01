using Vora.Domain.Entities.Playlists;

namespace Vora.Application.Media.SmartPlaylists;

public interface ISmartPlaylistManager
{
    Task<List<SmartPlaylistSummaryVM>> ListAsync(Guid profileId, PlaylistAccessFilter access);
    Task<SmartPlaylistDetailVM?> GetAsync(Guid id, Guid profileId, PlaylistAccessFilter access);
    Task<SmartPlaylistSummaryVM> CreateAsync(Guid profileId, SmartPlaylistSaveRequest request);
    Task<SmartPlaylistSummaryVM?> UpdateAsync(Guid id, Guid profileId, SmartPlaylistSaveRequest request, PlaylistAccessFilter access);
    Task DeleteAsync(Guid id, Guid profileId);
    Task<int> PreviewCountAsync(Guid profileId, PlaylistAccessFilter access, PlaylistMediaType mediaType, SmartPlaylistDefinition definition);
    Task<SmartPlaylistItemsVM> GetItemsAsync(Guid id, Guid profileId, PlaylistAccessFilter access);
    Task<List<SmartPlaylistSummaryVM>> GetSharedByOthersAsync(Guid viewerProfileId, PlaylistAccessFilter access);
    Task<bool> SetSharedAsync(Guid id, Guid ownerProfileId, bool isShared);
    Task<Guid?> CopyAsync(Guid sourceId, Guid viewerProfileId, PlaylistAccessFilter access);
}

public sealed class SmartPlaylistSaveRequest
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? ArtworkUrl { get; set; }
    public PlaylistMediaType MediaType { get; set; } = PlaylistMediaType.Music;
    public SmartPlaylistDefinition Definition { get; set; } = new();
}

public sealed class SmartPlaylistSummaryVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? ArtworkUrl { get; set; }
    public PlaylistMediaType MediaType { get; set; }
    public int TrackCount { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public bool IsShared { get; set; }
    public bool IsOwner { get; set; }
    public string OwnerName { get; set; } = string.Empty;
}

public sealed class SmartPlaylistDetailVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? ArtworkUrl { get; set; }
    public PlaylistMediaType MediaType { get; set; }
    public SmartPlaylistDefinition Definition { get; set; } = new();
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public bool IsShared { get; set; }
    public bool IsOwner { get; set; }
    public string OwnerName { get; set; } = string.Empty;
}

public sealed class SmartPlaylistItemsVM
{
    public PlaylistMediaType MediaType { get; set; }
    public List<Vora.Application.Media.ViewModels.ArtistTrackVM>? Tracks { get; set; }
    public List<SmartPlaylistMovieVM>? Movies { get; set; }
    public List<SmartPlaylistEpisodeVM>? Episodes { get; set; }
    public List<Vora.Application.Books.ViewModels.BookListItemVM>? Books { get; set; }
    public List<Vora.Application.Comics.ViewModels.ComicIssueListItemVM>? ComicIssues { get; set; }
}

public sealed class SmartPlaylistMovieVM
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public int? Year { get; set; }
    public string? PosterUrl { get; set; }
    public string? BackgroundUrl { get; set; }
    public int? DurationSeconds { get; set; }
    public string? ContentRating { get; set; }
    public bool IsWatched { get; set; }
}

public sealed class SmartPlaylistEpisodeVM
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? ShowTitle { get; set; }
    public int? SeasonNumber { get; set; }
    public int? EpisodeNumber { get; set; }
    public int? EndEpisodeNumber { get; set; }
    public string? PosterUrl { get; set; }
    public int? DurationSeconds { get; set; }
    public string? ContentRating { get; set; }
    public bool IsWatched { get; set; }
}
