namespace Vora.Application.Books.Joining;

public sealed record Join(Guid KeptId, Guid MergedId);

public sealed record JoinableAuthor(Guid Id, string Name)
{
    public IReadOnlySet<string> CatalogIds { get; init; } = new HashSet<string>();
    public IReadOnlySet<string> Folders { get; init; } = new HashSet<string>();
    public bool IsInFilms { get; init; }
    public bool IsSetByHand { get; init; }
    public int Books { get; init; }
}

public static class AuthorJoins
{
    public static IReadOnlyList<Join> Find(IReadOnlyCollection<JoinableAuthor> authors, Func<JoinableAuthor, JoinableAuthor, bool> areKeptApart)
    {
        var sharing = authors.SelectMany(author => author.CatalogIds.Select(id => (Id: id, Author: author))).ToLookup(known => known.Id, known => known.Author);
        var sameFolder = authors.SelectMany(author => author.Folders.Select(folder => (Folder: folder, Author: author))).ToLookup(known => known.Folder, known => known.Author);
        var settled = new HashSet<Guid>();
        var joins = new List<Join>();
        foreach (var author in authors.OrderBy(a => a.Id).Where(a => a.CatalogIds.Count + a.Folders.Count > 0))
        {
            if (!settled.Add(author.Id)) continue;

            var group = new List<JoinableAuthor> { author };
            for (var i = 0; i < group.Count; i++)
            {
                var one = group[i];
                var inSameFolder = one.Folders.SelectMany(folder => sameFolder[folder]).Where(other => !HaveOtherIds(one, other));
                group.AddRange(one.CatalogIds.SelectMany(id => sharing[id]).Concat(inSameFolder).Where(other => BookNames.NamesFitTogether(one.Name, other.Name) && settled.Add(other.Id)).ToList());
            }
            if (group.Count == 1 || group.Count(a => a.IsSetByHand) > 1 || !EveryPair(group, (one, other) => BookNames.NamesFitTogether(one.Name, other.Name) && !areKeptApart(one, other) && (!HaveOtherIds(one, other) || SharingIds(group, one).Contains(other)))) continue;

            var kept = group.OrderByDescending(a => a.IsSetByHand).ThenByDescending(a => a.IsInFilms).ThenByDescending(a => a.Books).ThenByDescending(a => a.Name.Length).ThenBy(a => a.Id).First();
            joins.AddRange(group.Where(a => a != kept).Select(a => new Join(kept.Id, a.Id)));
        }
        return joins;
    }

    private static List<JoinableAuthor> SharingIds(List<JoinableAuthor> group, JoinableAuthor author)
    {
        var reached = new List<JoinableAuthor> { author };
        for (var i = 0; i < reached.Count; i++) reached.AddRange(group.Where(other => !reached.Contains(other) && other.CatalogIds.Overlaps(reached[i].CatalogIds)).ToList());
        return reached;
    }

    private static bool HaveOtherIds(JoinableAuthor one, JoinableAuthor other) =>
        !one.CatalogIds.Overlaps(other.CatalogIds) && one.CatalogIds.Select(SourceOf).Intersect(other.CatalogIds.Select(SourceOf)).Any();

    private static string SourceOf(string catalogId) => catalogId.Split('|', 2)[0];

    private static bool EveryPair(List<JoinableAuthor> group, Func<JoinableAuthor, JoinableAuthor, bool> holds) =>
        group.Select((one, i) => group.Skip(i + 1).All(other => holds(one, other))).All(pairs => pairs);
}
