using Vora.Plugins.Providers.Catalog;

namespace Vora.Application.Books.Joining;

public sealed record PlacedBook(Guid? WorkId, decimal? Position);

public sealed record JoinableSeries(Guid Id, string Name)
{
    public IReadOnlySet<Guid> AuthorIds { get; init; } = new HashSet<Guid>();
    public IReadOnlySet<string> Folders { get; init; } = new HashSet<string>();
    public IReadOnlyList<PlacedBook> Books { get; init; } = [];
    public bool IsSetByHand { get; init; }
    public bool HasOtherNames { get; init; }
}

public static class SeriesJoins
{
    private static readonly HashSet<string> SeriesWords = ["series", "books", "novels"];

    public static IReadOnlyList<Join> Find(IReadOnlyCollection<JoinableSeries> series, Func<JoinableSeries, JoinableSeries, bool> areKeptApart)
    {
        var joins = new List<Join>();
        foreach (var family in series.Where(s => s.AuthorIds.Count > 0).GroupBy(s => Words(s.Name).LastOrDefault() ?? string.Empty).Where(f => f.Key.Length > 0))
        {
            var open = family.OrderByDescending(s => s.IsSetByHand).ThenByDescending(s => s.HasOtherNames).ThenByDescending(s => s.Books.Count).ThenBy(s => s.Name.Length).ThenBy(s => s.Id).ToList();
            for (var i = 0; i < open.Count; i++)
            {
                var members = new List<JoinableSeries> { open[i] };
                for (var j = i + 1; j < open.Count; j++)
                {
                    var (kept, merged) = (open[i], open[j]);
                    if (kept.IsSetByHand && merged.IsSetByHand || members.Any(member => areKeptApart(member, merged)) || !AreOne(kept, merged)) continue;

                    joins.Add(new Join(kept.Id, merged.Id));
                    members.Add(merged);
                    open[i] = kept with { Books = [.. kept.Books, .. merged.Books], AuthorIds = kept.AuthorIds.Union(merged.AuthorIds).ToHashSet(), Folders = kept.Folders.Union(merged.Folders).ToHashSet() };
                    open.RemoveAt(j);
                    j = i;
                }
            }
        }
        return joins;
    }

    public static bool AreOne(JoinableSeries one, JoinableSeries other)
    {
        if (!one.AuthorIds.Overlaps(other.AuthorIds) || SharedBooks(one.Books, other.Books) is not { } shared) return false;

        var (first, second) = (Words(one.Name), Words(other.Name));
        var (shorter, longer) = first.Count <= second.Count ? (first, second) : (second, first);
        if (!EndsWith(longer, shorter)) return false;
        return shared > 0 || one.Folders.Overlaps(other.Folders) || longer.Count == shorter.Count && shorter.Count > 1 && one.Books.Concat(other.Books).All(b => b.Position != null);
    }

    public static string? FolderKey(string folder, string series)
    {
        var (first, second) = (Words(folder), Words(series));
        return EndsWith(first, second) || EndsWith(second, first) ? string.Join(' ', first) : null;
    }

    private static bool EndsWith(List<string> longer, List<string> shorter) => shorter.Count > 0 && longer.TakeLast(shorter.Count).SequenceEqual(shorter);

    private static int? SharedBooks(IReadOnlyList<PlacedBook> one, IReadOnlyList<PlacedBook> other)
    {
        var shared = new HashSet<Guid>();
        foreach (var (book, twin) in one.SelectMany(book => other.Select(twin => (book, twin))).Where(pair => pair.book.Position != null && pair.twin.Position != null))
        {
            var isSameBook = book.WorkId != null && book.WorkId == twin.WorkId;
            if (isSameBook != (book.Position == twin.Position)) return null;
            if (isSameBook && book.WorkId is { } work) shared.Add(work);
        }
        return shared.Count;
    }

    private static List<string> Words(string name)
    {
        var words = CatalogNames.Key(name).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count > 1 && SeriesWords.Contains(words[^1])) words.RemoveAt(words.Count - 1);
        return words.Select(Singular).ToList();
    }

    private static string Singular(string word) => word.Length > 3 && word[^1] == 's' && word[^2] != 's' ? word[..^1] : word;
}
