namespace Vora.Application.Books.Joining;

public static class WorkIdSources
{
    public const string Goodreads = "gr";
    public const string Hardcover = "hc";
    public const string Wikidata = "wd";
    public const string OpenLibrary = "ol";
    public const string WikidataPlugin = "wikidata_series";

    public static IReadOnlyList<string> InOrder { get; } = [Goodreads, Hardcover, Wikidata, OpenLibrary];

    public static IEnumerable<string> From(string source, IEnumerable<string> ids) => ids.Where(id => id.StartsWith(source + ":", StringComparison.OrdinalIgnoreCase));

    public static bool Differ(IReadOnlyCollection<string> ids, IReadOnlyCollection<string> others) => InOrder.Any(source => Differ(source, ids, others));

    public static bool Differ(string source, IReadOnlyCollection<string> ids, IReadOnlyCollection<string> others)
    {
        var (one, other) = (From(source, ids).ToList(), From(source, others).ToList());
        return one.Count > 0 && other.Count > 0 && !one.Intersect(other, StringComparer.OrdinalIgnoreCase).Any();
    }
}
