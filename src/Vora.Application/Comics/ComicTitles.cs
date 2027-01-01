namespace Vora.Application.Comics;

public static class ComicTitles
{
    public static string Under(string seriesTitle, string formerSeriesTitle, string issueTitle) =>
        formerSeriesTitle.Length > 0
        && issueTitle.StartsWith(formerSeriesTitle, StringComparison.OrdinalIgnoreCase)
        && (issueTitle.Length == formerSeriesTitle.Length || !char.IsLetterOrDigit(issueTitle[formerSeriesTitle.Length]))
            ? seriesTitle + issueTitle[formerSeriesTitle.Length..]
            : issueTitle;
}
