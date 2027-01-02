using System.Globalization;
using System.Text.RegularExpressions;

namespace Vora.Application.Books.Scanning;

public sealed record BookIdentity(
    string Title,
    string? Subtitle,
    IReadOnlyList<string> Authors,
    IReadOnlyList<string> Narrators,
    string? Series,
    decimal? SeriesPosition,
    int? Year,
    string? Asin,
    string? Isbn,
    bool IsAbridged);

public static partial class AudiobookIdentities
{
    private static readonly string[] UnknownPeople = ["unknown", "unknownauthor", "unknownartist", "various", "variousauthors", "variousartists", "audiobook", "audible", "na"];

    public static BookIdentity Resolve(AudiobookUnit unit, BookPathDetails path, AudiobookTags tags)
    {
        var fromPath = SplitTitle(path.Title ?? unit.Label);
        var tagTitle = unit.Files.Count > 1 ? tags.Album : Usable(tags.Title, path.Title) ?? tags.Album;
        var fromTags = Usable(tagTitle, path.Title) is { } usable ? SplitTitle(usable) : null;
        var chosen = Choose(fromTags, fromPath);

        var narrators = Narrators(path, tags);
        var authors = Authors(path, tags, narrators);
        var inFileName = unit.Files.Count == 1 ? SeriesIn(EbookPathNames.Stem(unit.Files[0]), chosen) : null;
        var series = CleanSeries(tags.Series) ?? CleanSeries(path.Series) ?? CleanSeries(fromTags?.Series) ?? CleanSeries(fromPath.Series) ?? CleanSeries(inFileName?.Series);

        return new BookIdentity(
            chosen,
            tags.Subtitle ?? fromTags?.Subtitle ?? fromPath.Subtitle,
            authors,
            narrators,
            series,
            Number(tags.SeriesPart) ?? path.SeriesPosition ?? fromTags?.Position ?? fromPath.Position ?? inFileName?.Position,
            path.Year ?? tags.Year ?? fromPath.Year ?? fromTags?.Year,
            tags.Asin ?? path.Asin,
            tags.Isbn ?? path.Isbn,
            new[] { tags.Title, tags.Album, path.Title, unit.Label }.Any(name => name != null && Abridged().IsMatch(name)));
    }

    private static string Choose(SplitName? tags, SplitName path)
    {
        if (tags == null) return path.Title;
        var lowercase = tags.Title == tags.Title.ToLowerInvariant();
        return lowercase || BookNames.TitleKey(tags.Title) == BookNames.TitleKey(path.Title) ? MoreReadable(tags.Title, path.Title) : tags.Title;
    }

    private static string MoreReadable(string tags, string path) =>
        path.Any(char.IsUpper) && (tags == tags.ToLowerInvariant() || tags == tags.ToUpperInvariant()) ? path : tags;

    private static IReadOnlyList<string> Narrators(BookPathDetails path, AudiobookTags tags)
    {
        if (Known(tags.Narrators) is { Count: > 0 } tagged) return tagged;
        if (Known(BookNames.SplitPeople(path.Narrator)) is { Count: > 0 } named) return named;
        var authors = tags.Authors.Select(BookNames.Key).ToHashSet();
        return Known(tags.Composers).Where(name => !authors.Contains(BookNames.Key(name))).ToList();
    }

    private static IReadOnlyList<string> Authors(BookPathDetails path, AudiobookTags tags, IReadOnlyList<string> narrators)
    {
        var reading = narrators.Select(BookNames.Key).ToHashSet();
        var tagged = Known(tags.Authors);
        var writing = tagged.Where(name => !reading.Contains(BookNames.Key(name))).ToList();
        var named = Known(BookNames.SplitPeople(path.Author));
        if (writing.Count > 0) return writing.Select(name => named.FirstOrDefault(other => BookNames.Key(other) == BookNames.Key(name)) is { } other ? MoreReadable(name, other) : name).ToList();
        return named.Count > 0 ? named : tagged;
    }

    internal static List<string> Known(IEnumerable<string> people) =>
        people.Where(name => !UnknownPeople.Contains(BookNames.Key(name))).ToList();

    private static string? Usable(string? title, string? pathTitle)
    {
        if (string.IsNullOrWhiteSpace(title) || TrackName().IsMatch(title)) return null;
        if (!CutShort().IsMatch(title)) return title;
        return string.IsNullOrWhiteSpace(pathTitle) ? title : null;
    }

    internal sealed record SplitName(string Title, string? Series, decimal? Position, int? Year = null, string? Subtitle = null);

    internal static SplitName SplitTitle(string raw)
    {
        var title = Noise().Replace(raw, " ");
        title = Spaces().Replace(title, " ").Trim(' ', '-', ',', ':');
        if (title.Length == 0) return new SplitName(raw.Trim(), null, null);

        int? year = null;
        if (YearSuffix().Match(title) is { Success: true } dated)
        {
            year = int.Parse(dated.Groups["Year"].ValueSpan, CultureInfo.InvariantCulture);
            title = dated.Groups["Title"].Value;
        }

        string? subtitle = null;
        if (NovelSubtitle().Match(title) is { Success: true } called)
        {
            subtitle = called.Groups["Subtitle"].Value;
            title = called.Groups["Title"].Value;
        }

        var match = new[] { SeriesSuffix(), SeriesInBrackets(), SeriesPrefix(), SeriesInBracketsFirst() }.Select(pattern => pattern.Match(title)).FirstOrDefault(m => m.Success);
        if (match == null) return new SplitName(title, null, null, year, subtitle);

        var series = match.Groups["Series"] is { Success: true } group ? group.Value.Trim() : null;
        return new SplitName(match.Groups["Title"].Value.Trim(' ', '-', ',', ':'), series, Number(match.Groups["Position"].Value), year, subtitle);
    }

    private static SplitName? SeriesIn(string fileName, string title)
    {
        var match = NumberedFileName().Match(fileName);
        return match.Success && BookNames.TitleKey(match.Groups["Title"].Value).StartsWith(BookNames.TitleKey(title), StringComparison.Ordinal)
            ? new SplitName(title, match.Groups["Series"].Value, Number(match.Groups["Position"].Value))
            : null;
    }

    internal static string? CleanSeries(string? series)
    {
        if (string.IsNullOrWhiteSpace(series)) return null;
        var cleaned = SeriesWord().Replace(series.Trim(), string.Empty).Trim(' ', ',', '-', ':');
        return cleaned.Length == 0 ? null : cleaned;
    }

    private static decimal? Number(string? text)
    {
        var match = FirstNumber().Match(text ?? string.Empty);
        return match.Success && decimal.TryParse(match.Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) && number < 100000 ? number : null;
    }

    [GeneratedRegex(@"^\s*(?:(?:track|chapter|part|dis[ck]|cd|ch)[\s._-]*\d+|\d{1,3})\s*$|^\s*(?:opening|end) credits\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex TrackName();

    [GeneratedRegex(@"(?:\.{2,}|…)\s*$")]
    private static partial Regex CutShort();

    [GeneratedRegex(@"\s*[\[(](?:(?:un)?abridged|audio\s*book|audible(?:\s+audio)?|(?:un)?abridged\s+audio\s*book|m4b|mp3|\d{2,3}\s*kbps|B0[0-9A-Z]{8})[\])]\s*|\s+-\s+(?:un)?abridged\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Noise();

    [GeneratedRegex(@"^(?<Title>.+?)\s*[\[(](?<Year>1[5-9]\d{2}|20\d{2})[\])]$")]
    private static partial Regex YearSuffix();

    [GeneratedRegex(@"(?<!un)abridged", RegexOptions.IgnoreCase)]
    private static partial Regex Abridged();

    [GeneratedRegex(@"^(?<Title>.+?)(?:\s*[(:]\s*(?<Series>[^():]+?)|\s+-\s+(?<Series>[^():]+?))?\s*,?\s*(?:\(\s*)?(?:\b(?:Book|Bk|Volume|Vol)\b\.?\s*#?|#)\s*(?<Position>\d{1,4}(?:\.\d+)?)\s*\)?$", RegexOptions.IgnoreCase)]
    private static partial Regex SeriesSuffix();

    [GeneratedRegex(@"^(?<Title>.+?)\s*[\[(](?!(?:part|dis[ck]|cd|season|year|chapter|section|edition|issue|no|nr|v|vol|volume|book|tome|top)\b)(?<Series>\p{L}[^()\[\]]*?)\s+(?<Position>\d{1,3}(?:\.\d+)?)[\])]$", RegexOptions.IgnoreCase)]
    private static partial Regex SeriesInBrackets();

    [GeneratedRegex(@"^(?<Series>\p{L}[^:#]*?),?\s+#(?<Position>\d{1,4}(?:\.\d+)?)\s*(?::|\s[-\u2013])\s*(?<Title>\S.*)$")]
    private static partial Regex SeriesPrefix();

    [GeneratedRegex(@"^[\[(](?<Series>\p{L}[^()\[\]#]*?)\s*,?\s+(?:(?:Book|Bk|Volume|Vol)\b\.?\s*#?|#)\s*(?<Position>\d{1,4}(?:\.\d+)?)[\])]\s*(?:[:\u2013-]\s*)?(?<Title>\S.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex SeriesInBracketsFirst();

    [GeneratedRegex(@"^(?<Title>.+?)\s*:\s+(?<Subtitle>(?:an?|the)\s+(?:[^:]*\s)?(?:novel|novella|memoir))$", RegexOptions.IgnoreCase)]
    private static partial Regex NovelSubtitle();

    [GeneratedRegex(@"^[^/]+?\s+-\s+(?<Series>\p{L}[^/]*?)(?:\s+\([^()]*\))?\s+(?<Position>\d{1,3}(?:\.\d+)?)\s+-\s+(?<Title>.+)$")]
    private static partial Regex NumberedFileName();

    [GeneratedRegex(@"\s+series\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex SeriesWord();

    [GeneratedRegex(@"\d+(?:\.\d+)?")]
    private static partial Regex FirstNumber();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();
}
