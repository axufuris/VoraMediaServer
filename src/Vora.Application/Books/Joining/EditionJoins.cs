using Vora.Domain.Enums;

namespace Vora.Application.Books.Joining;

public sealed record JoinableEdition(Guid Id, Guid WorkId, BookFormat Format)
{
    public Guid? AuthorId { get; init; }
    public IReadOnlyCollection<string> Titles { get; init; } = [];
    public IReadOnlyCollection<string> WorkIds { get; init; } = [];
    public Guid? SeriesId { get; init; }
    public decimal? Position { get; init; }
    public bool IsSetByHand { get; init; }
}

public static class EditionJoins
{
    private sealed record Work(Guid Id, IReadOnlyList<JoinableEdition> Editions)
    {
        public IReadOnlyCollection<string> WorkIds { get; } = Editions.SelectMany(e => e.WorkIds).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static IReadOnlyList<Join> Find(IReadOnlyCollection<JoinableEdition> editions)
    {
        var works = editions.GroupBy(e => e.WorkId).Where(work => !work.Any(e => e.IsSetByHand)).Select(work => new Work(work.Key, work.ToList())).ToList();
        var joins = new List<Join>();
        for (var i = 0; i < WorkIdSources.InOrder.Count; i++)
        {
            var source = WorkIdSources.InOrder[i];
            var trusted = WorkIdSources.InOrder.Take(i).ToList();
            JoinEach(works, joins, work => WorkIdSources.From(source, work.WorkIds).Select(id => id.ToLowerInvariant()),
                (one, other) => !trusted.Any(better => WorkIdSources.Differ(better, one.WorkIds, other.WorkIds)) && (source == WorkIdSources.Goodreads || !LookLikeTwoBooks(one, other)));
        }

        var usable = UsableTitles(works);
        JoinEach(works, joins, work => usable[work.Id], AreTwoFormatsOfOneTitle);
        return joins;
    }

    private static void JoinEach(List<Work> works, List<Join> joins, Func<Work, IEnumerable<string>> keys, Func<Work, Work, bool> mayJoin)
    {
        var known = works.SelectMany(work => keys(work).Select(key => (Key: key, work.Id))).GroupBy(pair => pair.Key, pair => pair.Id).Where(ids => ids.Distinct().Count() > 1).ToList();
        foreach (var ids in known)
        {
            var open = works.Where(work => ids.Contains(work.Id)).ToList();
            while (open.Count > 1)
            {
                var kept = open[0];
                open.RemoveAt(0);
                foreach (var merged in open.ToList())
                {
                    if (!mayJoin(kept, merged)) continue;

                    joins.Add(new Join(kept.Id, merged.Id));
                    open.Remove(merged);
                    works.Remove(merged);
                    var joined = new Work(kept.Id, [.. kept.Editions, .. merged.Editions]);
                    works[works.IndexOf(kept)] = joined;
                    kept = joined;
                }
            }
        }
    }

    private static Dictionary<Guid, List<string>> UsableTitles(List<Work> works)
    {
        var titles = works.SelectMany(work => work.Editions
            .Where(e => e.AuthorId != null)
            .SelectMany(e => e.Titles.Select(title => (work.Id, e.Format, Key: $"{e.AuthorId}|{title}"))))
            .Distinct()
            .ToList();
        var shared = titles.GroupBy(title => (title.Format, title.Key)).Where(title => title.Count() > 1).Select(title => title.Key.Key).ToHashSet();
        var usable = titles.Where(title => !shared.Contains(title.Key)).ToLookup(title => title.Id, title => title.Key);
        return works.ToDictionary(work => work.Id, work => usable[work.Id].Distinct().ToList());
    }

    private static bool LookLikeTwoBooks(Work one, Work other) =>
        HaveOtherNumbers(one, other) || one.Editions.Any(e => other.Editions.Any(o => o.Format == e.Format && !o.Titles.Intersect(e.Titles).Any()));

    private static bool HaveOtherNumbers(Work one, Work other) =>
        one.Editions.Any(e => other.Editions.Any(o => o.SeriesId != null && o.SeriesId == e.SeriesId && o.Position != null && e.Position != null && o.Position != e.Position));

    private static bool AreTwoFormatsOfOneTitle(Work one, Work other) =>
        !HaveOtherNumbers(one, other)
        && !one.Editions.Any(e => other.Editions.Any(o => o.Format == e.Format))
        && !WorkIdSources.Differ(one.WorkIds, other.WorkIds);
}
