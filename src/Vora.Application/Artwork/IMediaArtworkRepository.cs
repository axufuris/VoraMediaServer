using Vora.Domain.Entities.Media;

namespace Vora.Application.Artwork;

public interface IMediaArtworkRepository
{
    Task<MediaArtwork?> GetArtworkByIdAsync(Guid id);
    Task<IEnumerable<MediaArtwork>> GetMediaArtworkAsync(Guid mediaItemId);
    Task ReplaceMediaArtworkAsync(Guid mediaItemId, IEnumerable<MediaArtwork> artwork);
    Task ReplaceProviderMediaArtworkAsync(Guid mediaItemId, IEnumerable<MediaArtwork> artwork);
    Task ClearArtworkForLibraryAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task ClearProviderArtworkAsync(IReadOnlyCollection<Guid> mediaItemIds);
    Task<HashSet<string>> GetUploadedArtworkUrlsAsync(IReadOnlyCollection<Guid> mediaItemIds);
    Task<(Guid MediaItemId, string Url)[]> GetProviderPosterUrlsAsync(IReadOnlyCollection<Guid> mediaItemIds);
    Task AddMediaArtworkAsync(MediaArtwork artwork);
    Task DeleteMediaArtworkAsync(Guid id);
}
