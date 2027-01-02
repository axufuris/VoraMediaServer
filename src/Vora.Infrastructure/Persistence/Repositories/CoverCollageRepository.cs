using Microsoft.EntityFrameworkCore;
using Vora.Application.Artwork.Collages;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class CoverCollageRepository(VoraDbContext context) : ICoverCollageRepository
{
    public async Task<CoverCollage?> GetAsync(IReadOnlyList<Guid> mediaItemIds, CancellationToken cancellationToken = default)
    {
        var items = await context.MediaItems
            .AsNoTracking()
            .Where(media => mediaItemIds.Contains(media.Id) && (media is Book || media is ComicIssue) && media.PosterUrl != null)
            .Select(media => new { media.Id, Url = media.PosterUrl ?? string.Empty, IsAudiobook = media is Book && ((Book)media).Format == BookFormat.Audiobook })
            .ToDictionaryAsync(media => media.Id, cancellationToken);
        var covers = mediaItemIds.Where(items.ContainsKey).Select(id => items[id]).Where(item => !CoverCollageAddress.Is(item.Url)).ToList();
        return covers.Count == 0 ? null : new CoverCollage(covers.TrueForAll(item => item.IsAudiobook), covers.ConvertAll(item => item.Url));
    }
}
