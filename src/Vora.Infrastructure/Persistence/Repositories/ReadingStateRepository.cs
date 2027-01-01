using Microsoft.EntityFrameworkCore;
using Vora.Application.Books;
using Vora.Application.Books.ViewModels;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class ReadingStateRepository(VoraDbContext context) : IReadingStateRepository
{
    public Task<UserReadingState?> GetStateAsync(Guid profileId, Guid bookId, CancellationToken cancellationToken = default) =>
        context.UserReadingStates.FirstOrDefaultAsync(s => s.ProfileId == profileId && s.MediaItemId == bookId, cancellationToken);

    public Task<List<UserReadingState>> GetStatesAsync(Guid profileId, IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken = default) =>
        context.UserReadingStates.Where(s => s.ProfileId == profileId && itemIds.Contains(s.MediaItemId)).ToListAsync(cancellationToken);

    public Task<List<UserReadingState>> GetEditionStatesAsync(Guid profileId, BookFacts book, CancellationToken cancellationToken = default) =>
        context.UserReadingStates
            .Where(s => s.ProfileId == profileId && context.Books.Any(b => b.Id == s.MediaItemId && b.WorkId == book.WorkId))
            .ToListAsync(cancellationToken);

    public Task<bool> SharesMarksAsync(Guid profileId, CancellationToken cancellationToken = default) =>
        context.UserProfiles.AnyAsync(p => p.Id == profileId && p.LinkedEditionsShareMarks, cancellationToken);

    public Task<List<Guid>> GetOtherEditionIdsAsync(BookFacts book, CancellationToken cancellationToken = default) =>
        context.Books.Where(b => b.WorkId == book.WorkId && b.Id != book.Id).Select(b => b.Id).ToListAsync(cancellationToken);

    public Task<ReadingHistoryEntry?> GetOpenHistoryAsync(Guid profileId, Guid bookId, CancellationToken cancellationToken = default) =>
        context.ReadingHistory
            .Where(h => h.ProfileId == profileId && h.MediaItemId == bookId && !h.IsClosed)
            .OrderByDescending(h => h.LastReadAt)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task CloseHistoryAsync(Guid profileId, IReadOnlyCollection<Guid> itemIds, DateTime finishedAt, CancellationToken cancellationToken = default)
    {
        var open = await context.ReadingHistory.Where(h => h.ProfileId == profileId && itemIds.Contains(h.MediaItemId) && !h.IsClosed).ToListAsync(cancellationToken);
        foreach (var entry in open)
        {
            entry.FinishedAt = finishedAt;
            entry.IsClosed = true;
        }
    }

    public Task<int> CountReadersSinceAsync(DateTime sinceUtc, CancellationToken cancellationToken = default) =>
        context.UserReadingStates.Where(s => s.LastReadAt >= sinceUtc).Select(s => s.ProfileId).Distinct().CountAsync(cancellationToken);

    public void Add(UserReadingState state) => context.UserReadingStates.Add(state);

    public void Add(ReadingHistoryEntry entry) => context.ReadingHistory.Add(entry);

    public void Discard() => context.ChangeTracker.Clear();

    public async Task<bool> TrySaveAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            return false;
        }
    }

    public Task<int> RemoveHistoryAsync(Guid profileId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default) =>
        context.ReadingHistory.Where(h => h.ProfileId == profileId && ids.Contains(h.Id)).ExecuteDeleteAsync(cancellationToken);

    public Task<List<BookmarkVM>> GetBookmarksAsync(Guid profileId, Guid bookId, CancellationToken cancellationToken = default) =>
        Bookmarks(profileId, bookId)
            .AsNoTracking()
            .OrderBy(a => a.PositionSeconds)
            .ThenBy(a => a.CreatedAt)
            .Select(a => new BookmarkVM
            {
                Id = a.Id,
                PositionSeconds = a.PositionSeconds ?? 0,
                Note = a.Note,
                CreatedAt = a.CreatedAt,
                ChapterTitle = context.MediaChapters
                    .Where(c => c.MediaItemId == bookId && c.StartSeconds <= a.PositionSeconds)
                    .OrderByDescending(c => c.Position)
                    .Select(c => c.Title)
                    .FirstOrDefault()
            })
            .ToListAsync(cancellationToken);

    public async Task<Guid> AddBookmarkAsync(Guid profileId, Guid bookId, double positionSeconds, string? note, CancellationToken cancellationToken = default)
    {
        var bookmark = new UserAnnotation { ProfileId = profileId, MediaItemId = bookId, Kind = AnnotationKind.Bookmark, PositionSeconds = positionSeconds, Note = note };
        context.UserAnnotations.Add(bookmark);
        await context.SaveChangesAsync(cancellationToken);
        return bookmark.Id;
    }

    public async Task<bool> UpdateBookmarkAsync(Guid profileId, Guid bookId, Guid bookmarkId, string? note, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        return await Bookmarks(profileId, bookId)
            .Where(a => a.Id == bookmarkId)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Note, note).SetProperty(a => a.UpdatedAt, now), cancellationToken) > 0;
    }

    public async Task<bool> RemoveBookmarkAsync(Guid profileId, Guid bookId, Guid bookmarkId, CancellationToken cancellationToken = default) =>
        await Bookmarks(profileId, bookId).Where(a => a.Id == bookmarkId).ExecuteDeleteAsync(cancellationToken) > 0;

    private IQueryable<UserAnnotation> Bookmarks(Guid profileId, Guid bookId) =>
        context.UserAnnotations.Where(a => a.ProfileId == profileId && a.MediaItemId == bookId && a.Kind == AnnotationKind.Bookmark && a.PositionSeconds != null);
}
