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

    private sealed record Row(RelatedRowKind Kind, string Title, Guid? CollectionId, List<Guid> Ids);

    public async Task<List<RelatedRowVM>> GetRowsAsync(Guid mediaItemId, Guid? profileId, MediaAccessFilter access)
    {
        var subject = await repository.FindSubjectAsync(mediaItemId);
        if (subject == null) return [];

        var rows = await CollectionRowsAsync(subject, access, forWatching: false);
        rows.AddRange(await SimilarRowAsync(subject, Shown(rows), access));

        var titles = (await repository.GetTitlesAsync(Shown(rows), profileId)).ToDictionary(t => t.Id);
        return rows
            .Select(row => new RelatedRowVM
            {
                Kind = row.Kind,
                Title = row.Title,
                CollectionId = row.CollectionId,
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
        var similar = await SimilarRowAsync(subject, shown, access);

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
        var shown = new HashSet<Guid>();
        foreach (var collection in collections)
        {
            var ids = MemberIds(subject, collection, members[collection.Id].ToList(), forWatching);
            if (ids.All(shown.Contains)) continue;

            shown.UnionWith(ids);
            rows.Add(new Row(RelatedRowKind.Collection, $"More in {collection.Title}", collection.Id, ids));
            if (rows.Count == MaxCollections) break;
        }
        return rows;
    }

    private static List<Guid> MemberIds(RelatedSubject subject, RelatedCollection collection, List<RelatedMember> members, bool forWatching)
    {
        var ordered = forWatching ? RelatedOrder.AsWatched(members, collection.Sort) : RelatedOrder.AsListed(members, collection.Sort);
        var arranged = forWatching || ordered.Count > MaxTitles + 1 ? RelatedOrder.StartingAfter(ordered, subject) : ordered;
        return Distinct(subject, arranged.Select(m => new RelatedTitle(m.Id, m.TmdbId)));
    }

    private async Task<List<Row>> SimilarRowAsync(RelatedSubject subject, HashSet<Guid> shown, MediaAccessFilter access)
    {
        var similar = Distinct(subject, await repository.GetSimilarAsync(subject, shown, access, MaxTitles * 2));
        return similar.Count == 0 ? [] : [new Row(RelatedRowKind.Similar, subject.IsMovie ? "Similar Movies" : "Similar Shows", null, similar)];
    }

    private static List<Guid> Distinct(RelatedSubject subject, IEnumerable<RelatedTitle> titles) =>
        titles
            .Where(t => t.Id != subject.TitleId && (t.TmdbId == null || t.TmdbId != subject.TmdbId))
            .DistinctBy(t => t.TmdbId ?? t.Id.ToString())
            .Take(MaxTitles)
            .Select(t => t.Id)
            .ToList();

    private static HashSet<Guid> Shown(IEnumerable<Row> rows) => rows.SelectMany(row => row.Ids).ToHashSet();

    private static IEnumerable<RelatedListVM> Lists(IEnumerable<Row> rows, Dictionary<Guid, UpNextItemVM> items) =>
        rows.Select(row => new RelatedListVM { Title = row.Title, Items = Picked(row.Ids, items) });

    private static List<T> Picked<T>(IEnumerable<Guid> ids, Dictionary<Guid, T> found) =>
        ids.Where(found.ContainsKey).Select(id => found[id]).ToList();
}
