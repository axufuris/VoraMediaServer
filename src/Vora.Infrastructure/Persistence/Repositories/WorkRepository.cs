using Microsoft.EntityFrameworkCore;
using Vora.Application.Books;
using Vora.Application.Books.Joining;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class WorkRepository(VoraDbContext context) : IWorkRepository
{
    public async Task<IReadOnlyList<BookToName>> GetWithoutOtherHalfAsync(string providerId, DateTime askAgainBefore, int most, CancellationToken cancellationToken = default)
    {
        var books = await context.Books.AsNoTracking()
            .Where(b => b.MissingSince == null && b.Authors != null && b.WorkLinkSource != BookWorkLinkSource.Manual)
            .OrderByDescending(b => b.AddedAt)
            .ThenBy(b => b.Id)
            .Select(b => new
            {
                b.Id,
                b.LibraryId,
                b.Title,
                b.Authors,
                b.Format,
                b.WorkId,
                WasAsked = context.CatalogLinks.Any(l => l.MediaItemId == b.Id && l.ProviderId == providerId && (l.ExternalId != null || l.CheckedAt >= askAgainBefore))
            })
            .ToListAsync(cancellationToken);

        var known = books.Select(b => new KnownBook(b.Id, b.LibraryId, BookNames.SplitPeople(b.Authors).FirstOrDefault() ?? string.Empty, b.Format, b.WorkId)).ToList();
        var alone = BooksToAskAgain.WithoutOtherHalf(known).ToDictionary(b => b.Id, b => b.Author);
        return books.Where(b => !b.WasAsked && alone.ContainsKey(b.Id)).Take(most).Select(b => new BookToName(b.Id, BookNames.WithoutEdition(b.Title), alone[b.Id])).ToList();
    }

    public async Task SaveAsync(Guid bookId, string providerId, string? workId, CancellationToken cancellationToken = default)
    {
        if (!await context.Books.AnyAsync(b => b.Id == bookId, cancellationToken)) return;

        var link = await context.CatalogLinks.FirstOrDefaultAsync(l => l.MediaItemId == bookId && l.ProviderId == providerId, cancellationToken);
        if (link == null) context.CatalogLinks.Add(link = new CatalogLink { MediaItemId = bookId, ProviderId = providerId });
        link.ExternalId = workId;
        link.CheckedAt = DateTime.UtcNow;
        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
    }
}
