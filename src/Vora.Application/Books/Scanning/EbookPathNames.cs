using System.Text.RegularExpressions;
using Vora.Plugins.Providers.Local;
using static Vora.Application.Books.Scanning.BookPathPatterns;

namespace Vora.Application.Books.Scanning;

public static partial class EbookPathNames
{
    private static readonly IReadOnlyList<Regex> BuiltIn = LocalEbookPatterns.Automatic.Select(Compile).ToList();

    public static string? ProblemWith(string? pattern) => BookPathPatterns.ProblemWith(pattern, "Title", "FileTitle");

    public static BookPathDetails Read(string root, string filePath, bool sharesFolder, string? customPattern = null)
    {
        return ReadCustom(root, filePath, sharesFolder, customPattern)
            ?? Read(root, filePath, sharesFolder, BuiltIn)
            ?? new BookPathDetails(null, Path.GetFileNameWithoutExtension(filePath), null, null, null, null, null, null);
    }

    public static BookPathDetails? ReadCustom(string root, string filePath, bool sharesFolder, string? customPattern) =>
        string.IsNullOrWhiteSpace(customPattern) ? null : Read(root, filePath, sharesFolder, [Compile(customPattern.Trim())]);

    private static BookPathDetails? Read(string root, string filePath, bool sharesFolder, IReadOnlyList<Regex> patterns)
    {
        var path = Cleaned(Path.GetRelativePath(root, filePath).Replace('\\', '/'));
        foreach (var pattern in patterns)
        {
            if (Match(pattern, path) is not { } match) continue;

            var folderTitle = Group(match, "Title");
            var fileTitle = Group(match, "FileTitle");
            if ((sharesFolder ? fileTitle ?? folderTitle : folderTitle ?? fileTitle) is not { } title) continue;

            var author = Group(match, "Author");
            var (series, position) = OneSeries(Group(match, "Series"), Number(Group(match, "SeriesIndex")));
            return new BookPathDetails(
                author,
                WithoutAuthor(CalibreId().Replace(title, string.Empty), author),
                series,
                position,
                null,
                int.TryParse(Group(match, "Year"), out var year) ? year : null,
                BookIdentifiers.Asin(Group(match, "Asin")) ?? BookIdentifiers.AsinIn(path),
                BookIdentifiers.Isbn13(Group(match, "Isbn")));
        }
        return null;
    }

    public static string Stem(string filePath) => CleanName(Path.GetFileNameWithoutExtension(filePath));

    private static string Cleaned(string path)
    {
        var slash = path.LastIndexOf('/') + 1;
        return path[..slash] + CleanName(Path.GetFileNameWithoutExtension(path[slash..]));
    }

    private static string CleanName(string name)
    {
        if (!name.Contains(' '))
        {
            name = ReleaseGroup().Replace(name, string.Empty);
            name = Dots().Replace(name, " ").Replace('_', ' ').Trim();
        }
        var cleaned = GroupPrefix().Replace(ReleaseTags().Replace(name, string.Empty), string.Empty).Trim();
        return cleaned.Length == 0 ? name : cleaned;
    }

    private static (string? Series, decimal? Position) OneSeries(string? series, decimal? position)
    {
        if (series == null) return (null, null);
        if (SeveralNumbered().Match(series) is { Success: true } several) return (several.Groups["Series"].Value, Number(several.Groups["Position"].Value));
        var named = series.Split([",", " - "], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? series;
        return Abbreviation().IsMatch(named) ? (null, null) : (named, position);
    }

    internal static string WithoutAuthor(string title, string? author)
    {
        if (author == null) return title;
        var parts = title.Split(" - ", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return title;
        if (IsAuthor(parts[0])) return string.Join(" - ", parts[1..]);
        return IsAuthor(parts[^1]) ? string.Join(" - ", parts[..^1]) : title;

        bool IsAuthor(string part) => BookNames.Key(part) == BookNames.Key(author) || BookNames.IsSamePerson(part, author);
    }

    [GeneratedRegex(@"\s+\(\d{1,6}\)$")]
    private static partial Regex CalibreId();

    [GeneratedRegex(@"[._-]RETAIL[._-]EPUB[._-]EBOOK-.*$|[._-](?:RETAIL[._-])?(?:EPUB|MOBI|AZW3)[._-]EBOOK-.*$", RegexOptions.IgnoreCase)]
    private static partial Regex ReleaseGroup();

    [GeneratedRegex(@"\.+(?!\d)|(?<!\d)\.+")]
    private static partial Regex Dots();

    [GeneratedRegex(@"(?:\s*[\[(](?:retail|e-?pub|mobi|azw3?|pdf|e-?book|v\d+(?:\.\d+)*)[\])])+\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ReleaseTags();

    [GeneratedRegex(@"^bb-(?=\S)", RegexOptions.IgnoreCase)]
    private static partial Regex GroupPrefix();

    [GeneratedRegex(@"^(?<Series>.+?)\s+(?<Position>\d+(?:\.\d+)?)\s+-\s+\S")]
    private static partial Regex SeveralNumbered();

    [GeneratedRegex(@"^[A-Z]{2,4}$")]
    private static partial Regex Abbreviation();
}
