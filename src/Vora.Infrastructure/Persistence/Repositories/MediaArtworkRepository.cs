using Microsoft.EntityFrameworkCore;
using Vora.Application.Artwork;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class MediaArtworkRepository(VoraDbContext context) : IMediaArtworkRepository
{
    public Task<MediaArtwork?> GetArtworkByIdAsync(Guid id) =>
        context.Set<MediaArtwork>().FindAsync(id).AsTask();

    public async Task<IEnumerable<MediaArtwork>> GetMediaArtworkAsync(Guid mediaItemId) =>
        await context.Set<MediaArtwork>()
            .AsNoTracking()
            .Where(a => a.MediaItemId == mediaItemId)
            .ToListAsync();

    public async Task ReplaceMediaArtworkAsync(Guid mediaItemId, IEnumerable<MediaArtwork> artwork)
    {
        var existing = await context.Set<MediaArtwork>().Where(a => a.MediaItemId == mediaItemId).ToListAsync();
        context.Set<MediaArtwork>().RemoveRange(existing);
        await context.Set<MediaArtwork>().AddRangeAsync(artwork);
        await context.SaveChangesAsync();
    }

    // Replaces only provider-sourced rows, preserving the user's manual uploads.
    public async Task ReplaceProviderMediaArtworkAsync(Guid mediaItemId, IEnumerable<MediaArtwork> artwork)
    {
        var existing = await context.Set<MediaArtwork>()
            .Where(a => a.MediaItemId == mediaItemId && !a.IsUserUploaded)
            .ToListAsync();
        context.Set<MediaArtwork>().RemoveRange(existing);
        await context.Set<MediaArtwork>().AddRangeAsync(artwork);
        await context.SaveChangesAsync();
    }

    public Task ClearArtworkForLibraryAsync(Guid libraryId, CancellationToken cancellationToken = default) =>
        context.Set<MediaArtwork>()
            .Where(a => a.MediaItem.LibraryId == libraryId && !a.IsUserUploaded)
            .ExecuteDeleteAsync(cancellationToken);

    public Task ClearProviderArtworkAsync(IReadOnlyCollection<Guid> mediaItemIds) =>
        context.Set<MediaArtwork>()
            .Where(a => mediaItemIds.Contains(a.MediaItemId) && !a.IsUserUploaded)
            .ExecuteDeleteAsync();

    public async Task<HashSet<string>> GetUploadedArtworkUrlsAsync(IReadOnlyCollection<Guid> mediaItemIds) =>
        (await context.Set<MediaArtwork>()
            .AsNoTracking()
            .Where(a => mediaItemIds.Contains(a.MediaItemId) && a.IsUserUploaded)
            .Select(a => a.Url)
            .ToListAsync())
        .ToHashSet(StringComparer.Ordinal);

    public async Task<(Guid MediaItemId, string Url)[]> GetProviderPosterUrlsAsync(IReadOnlyCollection<Guid> mediaItemIds) =>
        (await context.Set<MediaArtwork>()
            .AsNoTracking()
            .Where(a => mediaItemIds.Contains(a.MediaItemId) && !a.IsUserUploaded && a.Kind == ArtworkKind.Poster)
            .Select(a => new { a.MediaItemId, a.Url })
            .ToListAsync())
        .Select(a => (a.MediaItemId, a.Url))
        .ToArray();

    public async Task AddMediaArtworkAsync(MediaArtwork artwork)
    {
        await context.Set<MediaArtwork>().AddAsync(artwork);
        await context.SaveChangesAsync();
    }

    public async Task DeleteMediaArtworkAsync(Guid id)
    {
        var artwork = await context.Set<MediaArtwork>().FindAsync(id);
        if (artwork == null)
        {
            return;
        }

        context.Set<MediaArtwork>().Remove(artwork);
        await context.SaveChangesAsync();
    }
}
