using Microsoft.EntityFrameworkCore;
using Vora.Application.Books;
using Vora.Domain.Entities.Books;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class EditionRepository(VoraDbContext context) : IEditionRepository
{
    public async Task<bool> LinkAsync(Guid bookId, Guid otherId, CancellationToken cancellationToken = default)
    {
        var pair = await context.Books.Where(b => b.Id == bookId || b.Id == otherId).ToListAsync(cancellationToken);
        if (pair.FirstOrDefault(b => b.Id == bookId) is not { } book || pair.FirstOrDefault(b => b.Id == otherId) is not { } other) return false;

        if (other.WorkId == null) Separate(other);
        book.Work = null;
        book.WorkId = other.WorkId;
        book.WorkLinkSource = BookWorkLinkSource.Manual;
        other.WorkLinkSource = BookWorkLinkSource.Manual;
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> UnlinkAsync(Guid bookId, CancellationToken cancellationToken = default)
    {
        if (await context.Books.FirstOrDefaultAsync(b => b.Id == bookId, cancellationToken) is not { } book) return false;
        if (book.WorkId != null && !await context.Books.AnyAsync(b => b.Id != bookId && b.WorkId == book.WorkId, cancellationToken)) return true;
        Separate(book);
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    private void Separate(Book book)
    {
        var work = new BookWork { Title = book.Title, MatchKey = $"manual|{Guid.NewGuid():N}" };
        context.BookWorks.Add(work);
        book.WorkId = work.Id;
        book.WorkLinkSource = BookWorkLinkSource.Manual;
    }
}
