namespace Vora.Application.Requests.Approval;

public sealed record ApprovalChoice<T>(T Value, string Label, bool RecommendedManual, string? Reason = null);

public static class RequestApprovalCatalog
{
    public const string UnknownSeriesType = "Unknown";

    public static readonly IReadOnlyList<ApprovalChoice<string>> SeriesTypes =
    [
        new("Scripted", "Scripted", false),
        new("Miniseries", "Miniseries", false),
        new("Documentary", "Documentary", false),
        new("Reality", "Reality", false),
        new("News", "News", true, "News is broadcast daily and is rarely wanted from the start."),
        new("Talk Show", "Talk Show", true, "Talk shows run to hundreds of episodes a year."),
        new("Video", "Video", true, "Video entries are often web clips or compilations rather than a series."),
        new(UnknownSeriesType, "Unknown", true, "TMDB didn't say what kind of show it is, so someone should look first.")
    ];

    public static readonly IReadOnlyList<ApprovalChoice<int>> Genres =
    [
        new(10759, "Action & Adventure", false),
        new(16, "Animation", false),
        new(35, "Comedy", false),
        new(80, "Crime", false),
        new(99, "Documentary", false),
        new(18, "Drama", false),
        new(10751, "Family", false),
        new(10762, "Kids", false),
        new(9648, "Mystery", false),
        new(10763, "News", true, "News shows air every day and fill a library quickly."),
        new(10764, "Reality", false),
        new(10765, "Sci-Fi & Fantasy", false),
        new(10766, "Soap", true, "Soaps run for thousands of episodes."),
        new(10767, "Talk", true, "Talk shows run to hundreds of episodes a year."),
        new(10768, "War & Politics", false),
        new(37, "Western", false)
    ];

    public static readonly IReadOnlyList<ApprovalChoice<string>> Statuses =
    [
        new("Returning Series", "Returning Series", false),
        new("In Production", "In Production", false),
        new("Planned", "Planned", false),
        new("Pilot", "Pilot", false),
        new("Ended", "Ended", false),
        new("Canceled", "Canceled", false)
    ];

    public static List<string> RecommendedManualSeriesTypes() =>
        SeriesTypes.Where(c => c.RecommendedManual).Select(c => c.Value).ToList();

    public static List<int> RecommendedManualGenreIds() =>
        Genres.Where(c => c.RecommendedManual).Select(c => c.Value).ToList();

    public static List<string> RecommendedManualStatuses() =>
        Statuses.Where(c => c.RecommendedManual).Select(c => c.Value).ToList();

    public static string SeriesTypeKey(string? seriesType)
    {
        if (string.IsNullOrWhiteSpace(seriesType)) return UnknownSeriesType;
        var match = SeriesTypes.FirstOrDefault(c => c.Value.Equals(seriesType.Trim(), StringComparison.OrdinalIgnoreCase));
        return match?.Value ?? UnknownSeriesType;
    }

    public static string? StatusKey(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return null;
        return Statuses.FirstOrDefault(c => c.Value.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase))?.Value;
    }

    public static List<string> KnownSeriesTypes(IEnumerable<string> values) =>
        SeriesTypes.Where(c => values.Any(v => c.Value.Equals(v, StringComparison.OrdinalIgnoreCase))).Select(c => c.Value).ToList();

    public static List<int> KnownGenreIds(IEnumerable<int> values) =>
        Genres.Where(c => values.Contains(c.Value)).Select(c => c.Value).ToList();

    public static List<string> KnownStatuses(IEnumerable<string> values) =>
        Statuses.Where(c => values.Any(v => c.Value.Equals(v, StringComparison.OrdinalIgnoreCase))).Select(c => c.Value).ToList();
}
