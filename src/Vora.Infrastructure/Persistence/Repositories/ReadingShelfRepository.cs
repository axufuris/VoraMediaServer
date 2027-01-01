using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vora.Application.Media;
using Vora.Application.SmartLists;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class ReadingShelfRepository(VoraDbContext context) : IReadingShelfRepository
{
    private const int SmallestPool = 100;
    private const int RecentlyReadBooks = 500;
    private static readonly TimeSpan AddedTogether = TimeSpan.FromDays(2);

    public async Task<List<ReadingShelfPick>> PickAsync(ReadingShelfQuery query, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (query.Kinds.Count == 0) return [];
        if (profileId == null && (query.Scope != ReadingShelfScope.Everything || query.Sort == SmartListSortBy.MostWatched)) return [];

        var limit = Math.Clamp(query.Limit, 1, ReadingShelfQuery.LargestRow);
        var shelf = Shelf(query, profileId, access);

        if (query.Scope == ReadingShelfScope.Favorites)
        {
            return (await Rows(SortedFavorites(shelf, query.Sort, profileId)).Take(limit).ToListAsync(cancellationToken)).Select(Pick).ToList();
        }

        var picks = new List<ReadingShelfPick>();
        var seen = new List<Guid>();
        if (query.Sort == SmartListSortBy.Popular) await AddMostReadAsync(shelf, limit, picks, seen, cancellationToken);
        await FillAsync(Sorted(shelf, query.Sort, profileId), query.Sort == SmartListSortBy.DateAddedDesc, limit, picks, seen, cancellationToken);
        return picks;
    }

    public async Task<List<ReadingShelfPick>> NextBooksAsync(ReadingShelfQuery query, Guid profileId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var books = Shelf(query, profileId, access).OfType<Book>().Where(b => b.SeriesId != null && b.SeriesPosition != null);
        var states = context.UserReadingStates.AsNoTracking().Where(s => s.ProfileId == profileId);
        var recent = await states
            .Where(s => s.LastReadAt != null && (s.IsFinished || s.Progress > 0))
            .Join(context.Books.Where(b => b.SeriesId != null && b.SeriesPosition != null), s => s.MediaItemId, b => b.Id, (s, b) => new { b.SeriesId, b.SeriesPosition, b.Format, s.IsFinished, s.LastReadAt })
            .OrderByDescending(r => r.LastReadAt)
            .Take(RecentlyReadBooks)
            .ToListAsync(cancellationToken);

        var finishedWorks = states.Where(s => s.IsFinished).Join(context.Books.Where(b => b.WorkId != null), s => s.MediaItemId, b => b.Id, (s, b) => b.WorkId);
        var limit = Math.Clamp(query.Limit, 1, ReadingShelfQuery.LargestRow);
        var picks = new List<ReadingShelfPick>();
        foreach (var last in recent.DistinctBy(r => r.SeriesId).Where(r => r.IsFinished))
        {
            if (picks.Count == limit) break;
            var next = await books
                .Where(b => b.SeriesId == last.SeriesId && b.SeriesPosition > last.SeriesPosition)
                .Where(b => !states.Any(s => s.MediaItemId == b.Id && s.IsFinished) && (b.WorkId == null || !finishedWorks.Contains(b.WorkId)))
                .OrderBy(b => b.SeriesPosition)
                .ThenBy(b => b.Format == last.Format ? 0 : 1)
                .ThenBy(b => b.AddedAt)
                .ThenBy(b => b.Id)
                .Select(b => new { b.Id, b.Format })
                .FirstOrDefaultAsync(cancellationToken);
            if (next != null) picks.Add(new ReadingShelfPick(next.Id, next.Format == BookFormat.Audiobook ? ReadingShelfKind.Audiobook : ReadingShelfKind.Book));
        }
        return picks;
    }

    private IQueryable<MediaItem> Shelf(ReadingShelfQuery query, Guid? profileId, MediaAccessFilter access)
    {
        var ebooks = query.Kinds.Contains(ReadingShelfKind.Book);
        var audiobooks = query.Kinds.Contains(ReadingShelfKind.Audiobook);
        var series = query.Kinds.Contains(ReadingShelfKind.ComicSeries);
        var issues = query.Kinds.Contains(ReadingShelfKind.ComicIssue);
        var shelf = context.MediaItems.AsNoTracking()
            .Where(MediaAccessRules.Openable(access))
            .Where(m => (m is Book && ((((Book)m).Format == BookFormat.EBook && ebooks) || (((Book)m).Format == BookFormat.Audiobook && audiobooks)))
                || (issues && m is ComicIssue)
                || (series && m is ComicSeries && context.ComicIssues.Any(i => i.ComicSeriesId == m.Id && i.MissingSince == null)));

        if (query.LibraryIds.Count > 0)
        {
            var wanted = query.LibraryIds.ToList();
            shelf = shelf.Where(m => wanted.Contains(m.LibraryId));
        }
        if (query.ExcludedLibraryIds.Count > 0)
        {
            var left = query.ExcludedLibraryIds.ToList();
            shelf = shelf.Where(m => !left.Contains(m.LibraryId));
        }
        if (query.Decade is { } decade)
        {
            var from = new DateOnly(decade, 1, 1);
            var until = from.AddYears(10);
            shelf = shelf.Where(m => m.ReleaseDate >= from && m.ReleaseDate < until);
        }
        if (query.AddedSince is { } since) shelf = shelf.Where(m => m.AddedAt >= since);
        if (query.UnreadOnly)
        {
            var finished = context.UserReadingStates.Where(s => s.ProfileId == profileId && s.IsFinished);
            shelf = shelf.Where(m => m is ComicSeries
                ? context.ComicIssues.Any(i => i.ComicSeriesId == m.Id && i.MissingSince == null && !finished.Any(s => s.MediaItemId == i.Id))
                : !finished.Any(s => s.MediaItemId == m.Id));
        }

        var favorites = context.ProfileFavorites.Where(f => f.ProfileId == profileId);
        return query.Scope switch
        {
            ReadingShelfScope.Favorites => shelf.Where(m => favorites.Any(f => f.MediaItemId == m.Id)),
            ReadingShelfScope.FromFavorites => shelf.Where(m =>
                (m is Book && favorites.Any(f => f.BookSeriesId != null && f.BookSeriesId == ((Book)m).SeriesId))
                || (m is ComicIssue && favorites.Any(f => f.MediaItemId == ((ComicIssue)m).ComicSeriesId))
                || m.Cast.Any(c => favorites.Any(f => f.ActorId == c.ActorId))),
            _ => shelf
        };
    }

    private IQueryable<MediaItem> SortedFavorites(IQueryable<MediaItem> shelf, SmartListSortBy sort, Guid? profileId) => sort switch
    {
        SmartListSortBy.DateAddedDesc => shelf
            .OrderByDescending(m => context.ProfileFavorites.Where(f => f.ProfileId == profileId && f.MediaItemId == m.Id).Select(f => f.AddedAt).FirstOrDefault())
            .ThenBy(m => m.Id),
        _ => Sorted(shelf, sort, profileId)
    };

    private IQueryable<MediaItem> Sorted(IQueryable<MediaItem> shelf, SmartListSortBy sort, Guid? profileId)
    {
        var states = context.UserReadingStates.Where(s => s.ProfileId == profileId && s.LastReadAt != null);
        return sort switch
        {
            SmartListSortBy.ReleaseDateDesc => shelf.OrderByDescending(m => m.ReleaseDate.HasValue).ThenByDescending(m => m.ReleaseDate).ThenBy(m => m.Id),
            SmartListSortBy.ReleaseDateAsc => shelf.OrderByDescending(m => m.ReleaseDate.HasValue).ThenBy(m => m.ReleaseDate).ThenBy(m => m.Id),
            SmartListSortBy.TitleAsc => shelf.OrderBy(m => m.SortTitle ?? m.Title).ThenBy(m => m.Id),
            SmartListSortBy.Random => shelf.OrderBy(m => EF.Functions.Random()),
            SmartListSortBy.TopRated or SmartListSortBy.Popular => shelf
                .OrderByDescending(m => m.ThirdPartyRating1.HasValue)
                .ThenByDescending(m => m.ThirdPartyRating1)
                .ThenBy(m => m.Id),
            SmartListSortBy.MostWatched => shelf
                .Where(m => states.Any(s => s.MediaItemId == m.Id))
                .OrderByDescending(m => states.Where(s => s.MediaItemId == m.Id).Select(s => s.TimesFinished).FirstOrDefault())
                .ThenByDescending(m => states.Where(s => s.MediaItemId == m.Id).Select(s => s.LastReadAt).FirstOrDefault())
                .ThenBy(m => m.Id),
            _ => shelf.OrderByDescending(m => m.LastContentAddedAt ?? m.AddedAt).ThenBy(m => m.Id)
        };
    }

    private async Task AddMostReadAsync(IQueryable<MediaItem> shelf, int limit, List<ReadingShelfPick> picks, List<Guid> seen, CancellationToken cancellationToken)
    {
        var readers = await context.UserReadingStates
            .AsNoTracking()
            .Where(s => s.LastReadAt != null)
            .Join(Rows(context.MediaItems), s => s.MediaItemId, r => r.Id, (s, r) => new { r.GroupId, s.ProfileId })
            .Distinct()
            .GroupBy(r => r.GroupId)
            .Select(g => new { GroupId = g.Key, Readers = g.Count() })
            .ToDictionaryAsync(g => g.GroupId, g => g.Readers, cancellationToken);
        if (readers.Count == 0) return;

        var groups = readers.Keys.ToList();
        var read = await Rows(shelf).Where(r => groups.Contains(r.GroupId)).ToListAsync(cancellationToken);
        foreach (var group in read
            .GroupBy(r => r.GroupId)
            .OrderByDescending(g => readers[g.Key])
            .ThenByDescending(g => g.Max(r => r.Rating) ?? -1)
            .ThenBy(g => g.Key)
            .Take(limit))
        {
            picks.Add(OneTile(group.OrderBy(r => r.Order).ThenBy(r => r.AddedAt).ThenBy(r => r.Id).ToList(), newest: false));
            seen.Add(group.Key);
        }
    }

    private static async Task FillAsync(IQueryable<MediaItem> sorted, bool newest, int limit, List<ReadingShelfPick> picks, List<Guid> seen, CancellationToken cancellationToken)
    {
        var poolSize = Math.Max(limit * 5, SmallestPool);
        while (picks.Count < limit)
        {
            var left = seen.ToList();
            var pool = await Rows(sorted).Where(r => !left.Contains(r.GroupId)).Take(poolSize).ToListAsync(cancellationToken);
            foreach (var group in pool.GroupBy(r => r.GroupId).Take(limit - picks.Count))
            {
                picks.Add(OneTile(group.ToList(), newest));
                seen.Add(group.Key);
            }
            if (pool.Count < poolSize) break;
        }
    }

    private static ReadingShelfPick OneTile(List<ShelfRow> group, bool newest)
    {
        if (group.Find(r => r.IsSeries) is { } series) return Pick(series);
        var first = group[0];
        var cameTogether = newest && first.IsIssue && group.Count(r => first.AddedAt - r.AddedAt <= AddedTogether) > 1;
        return cameTogether ? new ReadingShelfPick(first.GroupId, ReadingShelfKind.ComicSeries) : Pick(first);
    }

    private static ReadingShelfPick Pick(ShelfRow row) => new(row.Id, row switch
    {
        { IsSeries: true } => ReadingShelfKind.ComicSeries,
        { IsIssue: true } => ReadingShelfKind.ComicIssue,
        { IsAudiobook: true } => ReadingShelfKind.Audiobook,
        _ => ReadingShelfKind.Book
    });

    private static IQueryable<ShelfRow> Rows(IQueryable<MediaItem> items) => items.Select(AsRow);

    private static readonly Expression<Func<MediaItem, ShelfRow>> AsRow = m => new ShelfRow
    {
        Id = m.Id,
        GroupId = m is Book ? ((Book)m).WorkId ?? m.Id : m is ComicIssue ? ((ComicIssue)m).ComicSeriesId : m.Id,
        IsAudiobook = m is Book && ((Book)m).Format == BookFormat.Audiobook,
        IsSeries = m is ComicSeries,
        IsIssue = m is ComicIssue,
        Order = m is ComicIssue ? ((ComicIssue)m).ReadingOrder : 0,
        AddedAt = m.AddedAt,
        Rating = m.ThirdPartyRating1
    };

    private sealed class ShelfRow
    {
        public Guid Id { get; init; }
        public Guid GroupId { get; init; }
        public bool IsAudiobook { get; init; }
        public bool IsSeries { get; init; }
        public bool IsIssue { get; init; }
        public int Order { get; init; }
        public DateTime AddedAt { get; init; }
        public decimal? Rating { get; init; }
    }
}
