namespace Vora.Plugins.Dtos;

public static class EpisodeRangeMetadata
{
    public const string TitleSeparator = " / ";
    public const int MaxEpisodes = 10;

    public static IEnumerable<int> Numbers(int firstEpisode, int? lastEpisode)
    {
        var last = lastEpisode is int end && end > firstEpisode ? Math.Min(end, firstEpisode + MaxEpisodes - 1) : firstEpisode;
        return Enumerable.Range(firstEpisode, last - firstEpisode + 1);
    }

    public static MetadataResult? Merge(IReadOnlyList<MetadataResult?> episodes)
    {
        if (episodes.Count == 0 || episodes[0] is not { } first) return null;

        var found = episodes.OfType<MetadataResult>().ToList();
        if (found.Count == 1) return first;

        var merged = first.Clone();
        merged.Title = Joined(found.Select(episode => episode.Title), TitleSeparator) ?? first.Title;
        merged.SortTitle = null;
        merged.OriginalTitle = Joined(found.Select(episode => episode.OriginalTitle), TitleSeparator) ?? first.OriginalTitle;
        merged.Overview = Joined(found.Select(episode => episode.Overview), "\n\n") ?? first.Overview;
        merged.RuntimeMinutes = found.All(episode => episode.RuntimeMinutes is > 0) ? found.Sum(episode => episode.RuntimeMinutes ?? 0) : null;
        merged.Rating = Average(found.Select(episode => episode.Rating));
        merged.Cast = found.SelectMany(episode => episode.Cast).DistinctBy(CastKey).ToList();
        return merged;
    }

    private static string? Joined(IEnumerable<string?> values, string separator)
    {
        var distinct = values
            .OfType<string>()
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return distinct.Count == 0 ? null : string.Join(separator, distinct);
    }

    private static decimal? Average(IEnumerable<decimal?> ratings)
    {
        var known = ratings.OfType<decimal>().Where(rating => rating > 0).ToList();
        return known.Count == 0 ? null : Math.Round(known.Average(), 1);
    }

    private static string CastKey(CastMemberResult member) =>
        member.TmdbId > 0 ? $"tmdb:{member.TmdbId}"
        : member.TvdbId > 0 ? $"tvdb:{member.TvdbId}"
        : $"name:{member.Name.Trim().ToUpperInvariant()}";
}
