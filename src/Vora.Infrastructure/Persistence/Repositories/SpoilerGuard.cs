using Microsoft.EntityFrameworkCore;
using Vora.Application.Books;
using Vora.Application.Books.ViewModels;
using Vora.Application.Comics.ViewModels;
using Vora.Domain.Entities.Users;

namespace Vora.Infrastructure.Persistence.Repositories;

public sealed class SpoilerGuard(VoraDbContext context) : ISpoilerGuard
{
    private sealed record Shelf(Guid SeriesId, bool IsCollected);

    private sealed record Place(Guid ItemId, Shelf Shelf, decimal Position);

    private sealed record Reached(Shelf Shelf, decimal Position, bool IsFinished);

    public async Task<HashSet<Guid>> FindHiddenAsync(Guid? profileId, IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken = default)
    {
        if (profileId is not { } reader || itemIds.Count == 0) return [];
        if (!await context.UserProfiles.AnyAsync(p => p.Id == reader && p.SpoilerGuard, cancellationToken)) return [];

        var hidden = await FindHiddenBooksAsync(reader, itemIds, cancellationToken);
        hidden.UnionWith(await FindHiddenIssuesAsync(reader, itemIds, cancellationToken));
        return hidden;
    }

    public async Task HideAsync(Guid? profileId, IReadOnlyCollection<BookListItemVM> books, CancellationToken cancellationToken)
    {
        var hidden = await FindHiddenAsync(profileId, books.Where(b => b is { SeriesId: not null, IsFinished: false }).Select(b => b.Id).ToList(), cancellationToken);
        foreach (var book in books.Where(b => hidden.Contains(b.Id)))
        {
            book.HidesSpoilers = true;
            book.CoverUrl = null;
            if (book is BookDetailsVM details) details.Overview = null;
        }
    }

    public async Task HideAsync(Guid? profileId, IReadOnlyCollection<BookEditionVM> editions, CancellationToken cancellationToken)
    {
        var hidden = await FindHiddenAsync(profileId, editions.Select(e => e.Id).ToList(), cancellationToken);
        foreach (var edition in editions.Where(e => hidden.Contains(e.Id))) edition.CoverUrl = null;
    }

    public async Task HideAsync(Guid? profileId, IReadOnlyCollection<ComicIssueListItemVM> issues, CancellationToken cancellationToken)
    {
        var hidden = await FindHiddenAsync(profileId, issues.Where(i => !i.IsFinished).Select(i => i.Id).ToList(), cancellationToken);
        foreach (var issue in issues.Where(i => hidden.Contains(i.Id)))
        {
            issue.HidesSpoilers = true;
            issue.CoverUrl = null;
            if (issue is ComicIssueDetailsVM details) details.Overview = null;
        }
    }

    private async Task<HashSet<Guid>> FindHiddenBooksAsync(Guid profileId, IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken)
    {
        var wanted = await context.Books
            .AsNoTracking()
            .Where(b => itemIds.Contains(b.Id) && b.SeriesId != null && b.SeriesPosition != null)
            .Select(b => new { b.Id, SeriesId = b.SeriesId ?? Guid.Empty, Position = b.SeriesPosition ?? 0 })
            .ToListAsync(cancellationToken);
        if (wanted.Count == 0) return [];

        var seriesIds = wanted.Select(b => b.SeriesId).Distinct().ToList();
        var reached = await Started(profileId)
            .Join(context.Books.Where(b => b.SeriesId != null && b.SeriesPosition != null && seriesIds.Contains(b.SeriesId.Value)), s => s.MediaItemId, b => b.Id,
                (s, b) => new { SeriesId = b.SeriesId ?? Guid.Empty, Position = b.SeriesPosition ?? 0, IsFinished = s.IsFinished || s.TimesFinished > 0 })
            .ToListAsync(cancellationToken);
        return await HiddenAsync(
            wanted.ConvertAll(b => new Place(b.Id, new Shelf(b.SeriesId, false), b.Position)),
            reached.ConvertAll(r => new Reached(new Shelf(r.SeriesId, false), r.Position, r.IsFinished)),
            async finished => (await context.Books
                .Where(b => b.MissingSince == null && b.SeriesId != null && b.SeriesPosition != null && finished.Contains(b.SeriesId.Value))
                .Select(b => new { SeriesId = b.SeriesId ?? Guid.Empty, Position = b.SeriesPosition ?? 0 })
                .Distinct()
                .ToListAsync(cancellationToken)).ConvertAll(b => (new Shelf(b.SeriesId, false), b.Position)));
    }

    private async Task<HashSet<Guid>> FindHiddenIssuesAsync(Guid profileId, IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken)
    {
        var wanted = await context.ComicIssues
            .AsNoTracking()
            .Where(i => itemIds.Contains(i.Id))
            .Select(i => new { i.Id, i.ComicSeriesId, i.IsCollected, i.ReadingOrder })
            .ToListAsync(cancellationToken);
        if (wanted.Count == 0) return [];

        var seriesIds = wanted.Select(i => i.ComicSeriesId).Distinct().ToList();
        var reached = await Started(profileId)
            .Join(context.ComicIssues.Where(i => seriesIds.Contains(i.ComicSeriesId)), s => s.MediaItemId, i => i.Id,
                (s, i) => new { i.ComicSeriesId, i.IsCollected, i.ReadingOrder, IsFinished = s.IsFinished || s.TimesFinished > 0 })
            .ToListAsync(cancellationToken);
        return await HiddenAsync(
            wanted.ConvertAll(i => new Place(i.Id, new Shelf(i.ComicSeriesId, i.IsCollected), i.ReadingOrder)),
            reached.ConvertAll(r => new Reached(new Shelf(r.ComicSeriesId, r.IsCollected), r.ReadingOrder, r.IsFinished)),
            async finished => (await context.ComicIssues
                .Where(i => i.MissingSince == null && finished.Contains(i.ComicSeriesId))
                .Select(i => new { i.ComicSeriesId, i.IsCollected, i.ReadingOrder })
                .Distinct()
                .ToListAsync(cancellationToken)).ConvertAll(i => (new Shelf(i.ComicSeriesId, i.IsCollected), (decimal)i.ReadingOrder)));
    }

    private IQueryable<UserReadingState> Started(Guid profileId) =>
        context.UserReadingStates
            .AsNoTracking()
            .Where(s => s.ProfileId == profileId && (s.IsFinished || s.TimesFinished > 0 || s.Progress > 0 || s.PositionSeconds > 0 || s.PageIndex > 0));

    private static async Task<HashSet<Guid>> HiddenAsync(List<Place> wanted, List<Reached> reached, Func<List<Guid>, Task<List<(Shelf Shelf, decimal Position)>>> findPositions)
    {
        var furthest = reached.GroupBy(r => r.Shelf).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.Position).ThenByDescending(r => r.IsFinished).First());
        var later = wanted.Where(w => furthest.TryGetValue(w.Shelf, out var last) && w.Position > last.Position).ToList();
        if (later.Count == 0) return [];

        var finished = later.Where(w => furthest[w.Shelf].IsFinished).Select(w => w.Shelf.SeriesId).Distinct().ToList();
        var next = finished.Count == 0
            ? []
            : (await findPositions(finished))
                .Where(p => furthest.TryGetValue(p.Shelf, out var last) && last.IsFinished && p.Position > last.Position)
                .GroupBy(p => p.Shelf)
                .ToDictionary(g => g.Key, g => g.Min(p => p.Position));
        return later.Where(w => !(next.TryGetValue(w.Shelf, out var open) && w.Position <= open)).Select(w => w.ItemId).ToHashSet();
    }
}
