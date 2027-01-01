using Vora.Plugins.Dtos;

namespace Vora.Plugins.Providers.Catalog;

internal static class ComicMatcher
{
    private static readonly string[] CollectedTypes = ["hardcover", "graphic novel", "trade paperback", "omnibus"];

    public static ComicSeriesMetadata? Pick(ComicSeriesQuery query, IEnumerable<ComicSeriesMetadata> candidates)
    {
        var key = CatalogNames.Key(query.Name);
        if (key.Length == 0) return null;

        var ranked = candidates
            .Where(series => CatalogNames.Key(series.Name) == key || series.OtherNames.Any(name => CatalogNames.Key(name) == key))
            .Where(series => YearFits(query, series))
            .Select(series => (Series: series, Score: Score(query, series, key)))
            .OrderByDescending(match => match.Score)
            .ToList();

        if (ranked.Count == 0) return null;
        return ranked.Count > 1 && ranked[0].Score == ranked[1].Score ? null : ranked[0].Series;
    }

    public static string? IssueNumber(string? number)
    {
        var trimmed = number?.Trim().TrimStart('#').Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        var start = 0;
        while (start < trimmed.Length - 1 && trimmed[start] == '0' && char.IsAsciiDigit(trimmed[start + 1])) start++;
        return trimmed[start..];
    }

    private static bool YearFits(ComicSeriesQuery query, ComicSeriesMetadata series)
    {
        if (query.YearBegan is { } year) return series.YearBegan is { } began && Math.Abs(began - year) <= 1;
        return query.Volume == null || series.Volume == null || series.Volume == query.Volume;
    }

    private static int Score(ComicSeriesQuery query, ComicSeriesMetadata series, string key)
    {
        var score = 0;
        if (query.YearBegan != null && series.YearBegan == query.YearBegan) score += 16;
        if (series.SeriesType is { } type && CollectedTypes.Contains(type.ToLowerInvariant()) == query.IsCollectedEdition) score += 8;
        if (!string.IsNullOrWhiteSpace(query.Publisher) && SamePublisher(query.Publisher, series.Publisher)) score += 4;
        if (CatalogNames.Key(series.Name) == key) score += 2;
        if (query.Volume != null && series.Volume == query.Volume) score += 1;
        return score;
    }

    private static bool SamePublisher(string wanted, string? publisher)
    {
        var (one, other) = (CatalogNames.Key(wanted), CatalogNames.Key(publisher));
        if (one.Length == 0 || other.Length == 0) return false;
        return one == other || one.StartsWith(other + " ", StringComparison.Ordinal) || other.StartsWith(one + " ", StringComparison.Ordinal);
    }
}
