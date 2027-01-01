using Microsoft.EntityFrameworkCore;
using Vora.Application.Artwork.Drawn;
using Vora.Application.Books.Stats;
using Vora.Application.Media;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class ReadingStatsRepository(VoraDbContext context) : IReadingStatsRepository
{
    public async Task<List<FinishedRead>> GetFinishedAsync(Guid profileId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var books = await Finished(profileId)
            .Join(Openable(access).OfType<Book>(), h => h.MediaItemId, b => b.Id, (h, b) => new { Entry = h, Book = b })
            .Select(r => new FinishedRead
            {
                Id = r.Entry.Id,
                MediaItemId = r.Book.Id,
                WorkId = r.Book.WorkId,
                Kind = r.Book.Format == BookFormat.Audiobook ? ReadingKind.Audiobook : ReadingKind.EBook,
                Title = r.Book.Title,
                Authors = r.Book.Authors,
                CoverUrl = r.Book.PosterUrl ?? DrawnCoverAddress.For(r.Book.Id, r.Book.Title),
                Genres = r.Book.GenreNames,
                PageCount = r.Book.PageCount,
                LengthSeconds = r.Book.LengthSeconds,
                Progress = r.Entry.Progress,
                FinishedAt = r.Entry.FinishedAt ?? r.Entry.LastReadAt
            })
            .ToListAsync(cancellationToken);
        var comics = await Finished(profileId)
            .Join(Openable(access).OfType<ComicIssue>(), h => h.MediaItemId, i => i.Id, (h, i) => new { Entry = h, Issue = i })
            .Select(r => new FinishedRead
            {
                Id = r.Entry.Id,
                MediaItemId = r.Issue.Id,
                Kind = ReadingKind.Comic,
                Title = r.Issue.Title,
                ComicSeries = r.Issue.ComicSeries.Title,
                CoverUrl = r.Issue.PosterUrl ?? DrawnCoverAddress.For(r.Issue.Id, r.Issue.Title),
                PageCount = r.Issue.PageCount,
                Progress = r.Entry.Progress,
                FinishedAt = r.Entry.FinishedAt ?? r.Entry.LastReadAt
            })
            .ToListAsync(cancellationToken);
        return [.. books, .. comics];
    }

    public Task<int> CountFinishedWithoutDateAsync(Guid profileId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var dated = Finished(profileId);
        var openable = Openable(access);
        return context.UserReadingStates
            .Where(s => s.ProfileId == profileId && s.IsFinished && openable.Any(m => m.Id == s.MediaItemId) && !dated.Any(h => h.MediaItemId == s.MediaItemId))
            .Where(s => !context.Books.Any(b => b.Id == s.MediaItemId && b.WorkId != null && context.Books.Any(o => o.WorkId == b.WorkId && o.Id != b.Id && dated.Any(h => h.MediaItemId == o.Id))))
            .CountAsync(cancellationToken);
    }

    private IQueryable<ReadingHistoryEntry> Finished(Guid profileId) =>
        context.ReadingHistory.AsNoTracking().Where(h => h.ProfileId == profileId && h.FinishedAt != null);

    private IQueryable<MediaItem> Openable(MediaAccessFilter access) =>
        context.MediaItems.AsNoTracking().Where(MediaAccessRules.Openable(access));
}
