using Microsoft.EntityFrameworkCore;
using Vora.Application.Requests;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Discovery;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class ReadingWatchlistRepository(VoraDbContext context) : IReadingWatchlistRepository
{
    public Task<List<UserWatchlistItem>> GetEntriesAsync(Guid profileId, CancellationToken cancellationToken = default) =>
        context.UserWatchlistItems
            .AsNoTracking()
            .Where(w => w.ProfileId == profileId && (w.Type == RequestTypes.EBook || w.Type == RequestTypes.Audiobook))
            .ToListAsync(cancellationToken);

    public Task<BookOnWatchlist?> GetBookAsync(Guid bookId, CancellationToken cancellationToken = default) =>
        context.Books
            .AsNoTracking()
            .Where(b => b.Id == bookId)
            .Select(b => new BookOnWatchlist(b.Id, b.Format, b.Title, b.Authors, b.PosterUrl, b.Isbn, b.WorkId))
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<BookOnWatchlist>> GetEditionsAsync(Guid bookId, CancellationToken cancellationToken = default) =>
        context.Books
            .AsNoTracking()
            .Where(b => b.Id == bookId || b.WorkId != null && context.Books.Any(known => known.Id == bookId && known.WorkId == b.WorkId))
            .Select(b => new BookOnWatchlist(b.Id, b.Format, b.Title, b.Authors, b.PosterUrl, b.Isbn, b.WorkId))
            .ToListAsync(cancellationToken);

    public async Task AddAsync(UserWatchlistItem entry, CancellationToken cancellationToken = default)
    {
        context.UserWatchlistItems.Add(entry);
        await context.SaveChangesAsync(cancellationToken);
    }

    public Task RemoveAsync(IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken = default) =>
        context.UserWatchlistItems.Where(w => entryIds.Contains(w.Id)).ExecuteDeleteAsync(cancellationToken);
}
