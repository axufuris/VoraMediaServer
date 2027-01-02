using Vora.Plugins.Providers.Catalog;

namespace Vora.Application.Books.Joining;

public sealed record PlacedBook(Guid? WorkId, decimal? Position);

public sealed record NumberedBook(Guid Id, Guid? WorkId, decimal? Position);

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
    private const int BooksThatProveASeries = 3;
    private const int BooksThatProveAName = 2;
    private static readonly HashSet<string> SeriesWords = ["series", "books", "novels"];
    private static readonly HashSet<string> SeriesKinds = ["cycle", "saga", "chronicle", "sequence"];
    private static readonly HashSet<string> EditionWords = ["edition", "cast", "dramatized", "dramatised", "graphicaudio", "illustrated", "abridged"];

    public static IReadOnlyList<Join> Find(IReadOnlyCollection<JoinableSeries> series, Func<JoinableSeries, JoinableSeries, bool> areKeptApart)
    {
        var joins = new List<Join>();
        foreach (var family in ByAuthor(series.Where(s => s.AuthorIds.Count > 0)))
        {
            var open = family.OrderByDescending(s => s.IsSetByHand).ThenByDescending(s => s.HasOtherNames).ThenByDescending(s => s.Books.Where(b => b.Position != null).Select(b => b.WorkId).Distinct().Count()).ThenByDescending(s => s.Books.Count).ThenBy(s => s.Name.Length).ThenBy(s => s.Id).ToList();
            for (var i = 0; i < open.Count; i++)
            {
                var members = new List<JoinableSeries> { open[i] };
                for (var j = i + 1; j < open.Count; j++)
                {
                    var (kept, merged) = (open[i], open[j]);
                    if (kept.IsSetByHand && merged.IsSetByHand || !AreOne(kept, merged) || members.Any(member => areKeptApart(member, merged))) continue;

                    members.Add(merged);
                    if (!kept.IsSetByHand && NumbersMoreOfTheSharedBooks(merged, kept)) (kept, merged) = (merged, kept);
                    joins.Add(new Join(kept.Id, merged.Id));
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
        if (!one.AuthorIds.Overlaps(other.AuthorIds)) return false;

        var (first, second) = (Words(one.Name), Words(other.Name));
        if (!EditionWords.Intersect(first).ToHashSet().SetEquals(EditionWords.Intersect(second))) return false;
        if (WithoutKind(first).SequenceEqual(WithoutKind(second)) && HoldMostlyTheSame(one.Books, other.Books)) return true;
        if (SharedBooks(one.Books, other.Books) is not { } shared) return false;

        var (shorter, longer) = first.Count <= second.Count ? (first, second) : (second, first);
        if (shorter.Count == 0) return false;
        if (shared >= BooksThatProveASeries && first.Intersect(second).Any() && HoldOnlyShared(one.Books, shared) && HoldOnlyShared(other.Books, shared)) return true;
        if (!EndsWith(longer, shorter)) return false;
        return shared > 0 || one.Folders.Overlaps(other.Folders) || longer.Count == shorter.Count && shorter.Count > 1 && one.Books.Concat(other.Books).All(b => b.Position != null);
    }

    public static IReadOnlyDictionary<Guid, decimal?> Renumber(IReadOnlyCollection<NumberedBook> kept, IReadOnlyCollection<NumberedBook> merged)
    {
        var numbers = kept.Where(b => b.WorkId != null && b.Position != null).GroupBy(b => b.WorkId.GetValueOrDefault()).ToDictionary(work => work.Key, work => work.First().Position);
        var taken = kept.Where(b => b.Position != null).Select(b => b.Position).ToHashSet();
        return merged
            .Select(book => (Book: book, Number: book.WorkId is { } work && numbers.TryGetValue(work, out var known) ? known : taken.Contains(book.Position) ? null : book.Position))
            .Where(book => book.Number != book.Book.Position)
            .ToDictionary(book => book.Book.Id, book => book.Number);
    }

    public static string? FolderKey(string folder, string series)
    {
        var (first, second) = (Words(folder), Words(series));
        return EndsWith(first, second) || EndsWith(second, first) ? string.Join(' ', first) : null;
    }

    private static bool EndsWith(List<string> longer, List<string> shorter) => shorter.Count > 0 && longer.TakeLast(shorter.Count).SequenceEqual(shorter);

    private static IEnumerable<List<JoinableSeries>> ByAuthor(IEnumerable<JoinableSeries> series)
    {
        var groups = new List<(HashSet<Guid> Authors, List<JoinableSeries> Series)>();
        foreach (var one in series)
        {
            var near = groups.Where(group => group.Authors.Overlaps(one.AuthorIds)).ToList();
            groups.RemoveAll(near.Contains);
            groups.Add((near.SelectMany(group => group.Authors).Concat(one.AuthorIds).ToHashSet(), [.. near.SelectMany(group => group.Series), one]));
        }
        return groups.Select(group => group.Series);
    }

    private static bool HoldMostlyTheSame(IReadOnlyList<PlacedBook> one, IReadOnlyList<PlacedBook> other)
    {
        var (first, second) = (WorksOf(one), WorksOf(other));
        var shared = first.Intersect(second).Count();
        return shared >= BooksThatProveAName && shared * 2 > Math.Min(first.Count, second.Count);
    }

    private static bool NumbersMoreOfTheSharedBooks(JoinableSeries one, JoinableSeries other)
    {
        var shared = WorksOf(one.Books).Intersect(WorksOf(other.Books)).ToHashSet();
        return Numbered(one) > Numbered(other);

        int Numbered(JoinableSeries series) => WorksOf(series.Books.Where(b => b.Position != null)).Count(shared.Contains);
    }

    private static HashSet<Guid> WorksOf(IEnumerable<PlacedBook> books) => books.Select(b => b.WorkId).OfType<Guid>().ToHashSet();

    private static List<string> WithoutKind(List<string> words)
    {
        var name = words.ToList();
        if (name.Count > 2 && name[0] == "chronicle" && name[1] == "of") name.RemoveRange(0, 2);
        if (name.Count > 1 && name[0] == "the") name.RemoveAt(0);
        if (name.Count > 1 && SeriesKinds.Contains(name[^1])) name.RemoveAt(name.Count - 1);
        return name;
    }

    private static bool HoldOnlyShared(IReadOnlyList<PlacedBook> books, int shared) =>
        books.All(b => b.WorkId != null && b.Position != null) && books.Select(b => b.WorkId).Distinct().Count() == shared;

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
