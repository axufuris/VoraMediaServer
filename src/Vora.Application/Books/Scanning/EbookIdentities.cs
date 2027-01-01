using System.Text.RegularExpressions;
using Vora.Application.Books.Files;

namespace Vora.Application.Books.Scanning;

public static partial class EbookIdentities
{
    private static readonly string[] UnknownTitles = ["unknown", "untitled", "unknowntitle", "notitle", "title"];

    public static BookIdentity Resolve(BookPathDetails path, BookMetadata details, string fileStem)
    {
        var fromPath = AudiobookIdentities.SplitTitle(WithoutEdition(path.Title ?? fileStem));
        var fromDetails = Usable(WithoutPathNames(details.Title, path), fileStem, path.Title) is { } title ? AudiobookIdentities.SplitTitle(WithoutEdition(title)) : null;
        var chosen = fromDetails ?? fromPath;
        var series = details.Series.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.Name));
        var named = series?.Name ?? path.Series ?? fromDetails?.Series ?? fromPath.Series;

        return new BookIdentity(
            chosen.Title,
            string.IsNullOrWhiteSpace(details.Subtitle) ? chosen.Subtitle : details.Subtitle.Trim(),
            Authors(path, details),
            [],
            AudiobookIdentities.CleanSeries(named),
            series != null ? series.Position : path.SeriesPosition ?? fromDetails?.Position ?? fromPath.Position,
            details.Published?.Year ?? path.Year ?? fromDetails?.Year ?? fromPath.Year,
            BookIdentifiers.Asin(details.Asin) ?? path.Asin,
            details.Isbns.Select(BookIdentifiers.Isbn13).FirstOrDefault(isbn => isbn != null) ?? path.Isbn,
            false);
    }

    private static IReadOnlyList<string> Authors(BookPathDetails path, BookMetadata details)
    {
        var writing = details.Creators.Where(c => c.Roles.Count == 0 || c.Roles.Contains("aut", StringComparer.OrdinalIgnoreCase)).ToList();
        var tagged = AudiobookIdentities.Known((writing.Count > 0 ? writing : details.Creators).Select(c => c.Name.Trim()).Where(name => name.Length > 0 && !IsTheTitle(name, path)))
            .DistinctBy(BookNames.Key)
            .ToList();
        return tagged.Count > 0 ? tagged : AudiobookIdentities.Known(BookNames.SplitPeople(path.Author));
    }

    private static bool IsTheTitle(string name, BookPathDetails path) =>
        path.Author != null && path.Title != null && BookNames.TitleKey(name) == BookNames.TitleKey(path.Title) && BookNames.Key(name) != BookNames.Key(path.Author);

    private static string? WithoutPathNames(string? title, BookPathDetails path)
    {
        if (title == null || path.Title == null) return title;
        var rest = EbookPathNames.WithoutAuthor(title.Trim(), path.Author);
        if (Numbered().Match(rest) is not { Success: true } numbered) return rest;

        var isOfThisSeries = path.Series != null && BookNames.TitleKey(numbered.Groups["Series"].Value) == BookNames.TitleKey(path.Series);
        var name = numbered.Groups["Title"] is { Success: true } group ? group.Value : null;
        if (name == null) return isOfThisSeries ? path.Title : rest;
        return isOfThisSeries || BookNames.TitleKey(name) == BookNames.TitleKey(path.Title) ? name : rest;
    }

    private static string? Usable(string? title, string fileStem, string? pathTitle)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var key = BookNames.Key(title);
        if (key.Length == 0 && !title.Any(char.IsPunctuation)) return null;
        if (UnknownTitles.Contains(key) || MadeByAProgram().IsMatch(title)) return null;
        return pathTitle != null && FileNameLike().IsMatch(title.Trim()) && key == BookNames.Key(fileStem) && key != BookNames.Key(pathTitle) ? null : title.Trim();
    }

    private static string WithoutEdition(string title) =>
        EditionSuffix().Replace(title, string.Empty).Trim() is { Length: > 0 } cleaned ? cleaned : title;

    [GeneratedRegex(@"^(?<Series>\p{L}.*?)\s+\d{1,3}(?:\.\d+)?(?:\s*(?:-|\u2013|:)\s+(?<Title>\S.*))?$")]
    private static partial Regex Numbered();

    [GeneratedRegex(@"^microsoft word\b|\.(?:docx?|rtf|html?|indd|qxd|pdf|txt)$", RegexOptions.IgnoreCase)]
    private static partial Regex MadeByAProgram();

    [GeneratedRegex(@"^(?=\S*(?:_|[A-Za-z]\d|\d[A-Za-z]|\d{5}))\S+$|^[a-z][a-z.-]*$")]
    private static partial Regex FileNameLike();

    [GeneratedRegex(@"\s*[\[(](?:kindle edition|e-?book|retail|e-?pub|mobi|azw3|(?:a|an|the)\s[^()\[\]]*\bnovel(?:la)?|a novel(?:la)?)[\])](?:\s*[\[(][^()\[\]]*[\])])*\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex EditionSuffix();
}
