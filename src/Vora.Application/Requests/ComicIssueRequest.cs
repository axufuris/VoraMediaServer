using Vora.Application.Comics.Names;

namespace Vora.Application.Requests;

public sealed record ComicIssueNumbers(string? Number, string? NumberEnd)
{
    public bool Holds(string number)
    {
        if (Number == null) return false;
        if (ComicIssueRequest.Clean(Number) == number) return true;
        return NumberEnd != null
            && ComicFileNames.OrderOf(number) is { } wanted && ComicFileNames.OrderOf(Number) is { } first && ComicFileNames.OrderOf(NumberEnd) is { } last
            && wanted >= first && wanted <= last;
    }
}

public static class ComicIssueRequest
{
    private const char Mark = '#';
    private const int LongestNumber = 16;

    public static string? Clean(string? number) =>
        ComicFileNames.CleanIssue(number?.Trim().TrimStart(Mark).Trim()) is { Length: <= LongestNumber } clean && !clean.Contains(Mark) ? clean : null;

    public static string IdOf(string runId, string number) => $"{runId}{Mark}{number}";

    public static string TitleOf(string series, string number) => $"{series} {Mark}{number}";

    public static (string RunId, string? Number) Read(string externalId)
    {
        var at = externalId.IndexOf(Mark);
        return at < 0 ? (externalId, null) : (externalId[..at], Clean(externalId[at..]));
    }

    public static string SeriesOf(string title, string? number)
    {
        if (number == null) return title;
        var at = title.LastIndexOf($" {Mark}", StringComparison.Ordinal);
        return at > 0 ? title[..at] : title;
    }
}
