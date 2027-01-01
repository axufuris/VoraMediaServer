using Microsoft.EntityFrameworkCore;
using Vora.Application.Artwork.Drawn;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class DrawnCoverRepository(VoraDbContext context) : IDrawnCoverRepository
{
    public async Task<DrawnCover?> GetAsync(Guid mediaItemId, CancellationToken cancellationToken = default)
    {
        var item = await context.MediaItems
            .AsNoTracking()
            .Where(media => media.Id == mediaItemId && (media is Book || media is ComicSeries || media is ComicIssue))
            .Select(media => new
            {
                media.Title,
                IsBook = media is Book,
                IsAudiobook = media is Book && ((Book)media).Format == BookFormat.Audiobook,
                Authors = media is Book ? ((Book)media).Authors : null,
                SeriesTitle = media is ComicIssue ? ((ComicIssue)media).ComicSeries.Title : null
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (item == null) return null;

        if (item.IsBook) return new DrawnCover(item.IsAudiobook ? DrawnCoverKind.Audiobook : DrawnCoverKind.EBook, item.Title, null, item.Authors);
        return item.SeriesTitle == null
            ? new DrawnCover(DrawnCoverKind.Comic, item.Title, null, null)
            : DrawnCover.OfIssue(item.SeriesTitle, item.Title);
    }
}
