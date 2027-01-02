using Vora.Application.Media.ViewModels;
using Vora.Application.Settings;

namespace Vora.Application.Media.Related;

public interface IRelatedTitlesManager
{
    Task<List<RelatedRowVM>> GetRowsAsync(Guid mediaItemId, Guid? profileId, MediaAccessFilter access);
    Task<List<RelatedListVM>> GetUpNextListsAsync(Guid mediaItemId, List<RelatedListVM> others, bool includeShows, MediaAccessFilter access);
}

public class RelatedTitlesManager(IRelatedTitlesRepository repository, IServerCalendar calendar) : IRelatedTitlesManager
{
    public const int MaxCollections = 3;
    public const int MaxTitles = 20;
    private const int CollectionsConsidered = 12;

    private sealed record Row(RelatedRowKind Kind, string Title, Guid? CollectionId, List<RelatedTitle> Titles, bool HasMore = false)
    {
        public List<Guid> Ids => Titles.Select(t => t.Id).ToList();
    }

    public async Task<List<RelatedRowVM>> GetRowsAsync(Guid mediaItemId, Guid? profileId, MediaAccessFilter access)
    {
        var subject = await repository.FindSubjectAsync(mediaItemId);
        if (subject == null) return [];

        var rows = await CollectionRowsAsync(subject, access, forWatching: false);
        rows.AddRange(await SimilarRowAsync(subject, rows, Shown(rows), access));

        var titles = (await repository.GetTitlesAsync(Shown(rows), profileId)).ToDictionary(t => t.Id);
        return rows
            .Select(row => new RelatedRowVM
            {
                Kind = row.Kind,
                Title = row.Title,
                CollectionId = row.CollectionId,
                HasMore = row.HasMore,
                Items = Picked(row.Ids, titles)
            })
            .Where(row => row.Items.Count > 0)
            .ToList();
    }

    public async Task<List<RelatedListVM>> GetUpNextListsAsync(Guid mediaItemId, List<RelatedListVM> others, bool includeShows, MediaAccessFilter access)
    {
        var subject = await repository.FindSubjectAsync(mediaItemId);
        var hasRows = subject != null && (subject.IsMovie || includeShows && subject.Type == RelatedSubjectType.Episode);
        if (subject == null || !hasRows) return others;

        var collections = await CollectionRowsAsync(subject, access, forWatching: true, moviesOnly: !includeShows);
        var shown = Shown(collections).Concat(others.SelectMany(list => list.Items).Select(item => item.Id)).ToHashSet();
        var similar = await SimilarRowAsync(subject, collections, shown, access);

        var items = (await repository.GetUpNextItemsAsync(Shown(collections.Concat(similar)))).ToDictionary(item => item.Id);
        return Lists(collections, items)
            .Concat(others)
            .Concat(Lists(similar, items))
            .Where(list => list.Items.Count > 0)
            .ToList();
    }

    private async Task<List<Row>> CollectionRowsAsync(RelatedSubject subject, MediaAccessFilter access, bool forWatching, bool moviesOnly = false)
    {
        var collections = await repository.GetCollectionsAsync(subject, access, await calendar.TodayAsync(), CollectionsConsidered);
        if (collections.Count == 0) return [];

        var members = (await repository.GetMembersAsync(collections.Select(c => c.Id).ToList(), access))
            .Where(m => !moviesOnly || m.IsMovie)
            .ToLookup(m => m.CollectionId);

        var rows = new List<Row>();
        var shown = new List<RelatedTitle>();
        foreach (var collection in collections)
        {
            var (titles, hasMore) = Members(subject, collection, members[collection.Id].ToList(), forWatching);
            if (titles.All(t => shown.Any(t.IsAnotherCopyOf))) continue;

            shown.AddRange(titles);
            rows.Add(new Row(RelatedRowKind.Collection, $"More in {collection.Title}", collection.Id, titles, hasMore));
            if (rows.Count == MaxCollections) break;
        }
        return rows;
    }

    private static (List<RelatedTitle> Titles, bool HasMore) Members(RelatedSubject subject, RelatedCollection collection, List<RelatedMember> members, bool forWatching)
    {
        var ordered = forWatching ? RelatedOrder.AsWatched(members, collection.Sort) : RelatedOrder.AsListed(members, collection.Sort);
        var arranged = forWatching || ordered.Count > MaxTitles + 1 ? RelatedOrder.StartingAfter(ordered, subject) : ordered;
        var others = Distinct(subject, arranged.Select(m => new RelatedTitle(m.Id, m.TmdbId, m.Title, m.ReleaseDate)), [], MaxTitles + 1);
        return (others.Take(MaxTitles).ToList(), others.Count > MaxTitles);
    }

    private async Task<List<Row>> SimilarRowAsync(RelatedSubject subject, IEnumerable<Row> above, HashSet<Guid> shown, MediaAccessFilter access)
    {
        var similar = Distinct(subject, await repository.GetSimilarAsync(subject, shown, access, MaxTitles * 2), above.SelectMany(row => row.Titles));
        return similar.Count == 0 ? [] : [new Row(RelatedRowKind.Similar, subject.IsMovie ? "Similar Movies" : "Similar Shows", null, similar)];
    }

    private static List<RelatedTitle> Distinct(RelatedSubject subject, IEnumerable<RelatedTitle> titles, IEnumerable<RelatedTitle> above, int limit = MaxTitles)
    {
        var seen = above.Append(new RelatedTitle(subject.TitleId, subject.TmdbId, subject.Title, subject.ReleaseDate)).ToList();
        var distinct = new List<RelatedTitle>();
        foreach (var title in titles)
        {
            if (seen.Any(title.IsAnotherCopyOf)) continue;
            seen.Add(title);
            distinct.Add(title);
            if (distinct.Count == limit) break;
        }
        return distinct;
    }

    private static HashSet<Guid> Shown(IEnumerable<Row> rows) => rows.SelectMany(row => row.Ids).ToHashSet();

    private static IEnumerable<RelatedListVM> Lists(IEnumerable<Row> rows, Dictionary<Guid, UpNextItemVM> items) =>
        rows.Select(row => new RelatedListVM { Title = row.Title, Items = Picked(row.Ids, items) });

    private static List<T> Picked<T>(IEnumerable<Guid> ids, Dictionary<Guid, T> found) =>
        ids.Where(found.ContainsKey).Select(id => found[id]).ToList();
}
