using System.Text.RegularExpressions;
using Vora.Plugins.Providers.Local;
using static Vora.Application.Books.Scanning.BookPathPatterns;

namespace Vora.Application.Books.Scanning;

public sealed record BookPathDetails(
    string? Author,
    string? Title,
    string? Series,
    decimal? SeriesPosition,
    string? Narrator,
    int? Year,
    string? Asin,
    string? Isbn);

public static class AudiobookPathNames
{
    private static readonly IReadOnlyList<Regex> BuiltIn =
        LocalAudiobookPatterns.Automatic.Select(Compile).ToList();

    public static string? ProblemWith(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return null;
        try
        {
            return Compile(pattern.Trim()).GetGroupNames().Contains("Title")
                ? null
                : "The pattern needs a group named Title, such as (?<Title>.+).";
        }
        catch (ArgumentException ex)
        {
            return $"The pattern isn't a valid regular expression: {ex.Message}";
        }
    }

    public static BookPathDetails Read(AudiobookUnit unit, bool standsAlone, string? customPattern = null)
    {
        var path = RelativePath(unit, standsAlone);
        var names = string.Concat(path, "/", Path.GetFileName(unit.Files[0]));
        var asin = BookIdentifiers.AsinIn(names);

        var patterns = string.IsNullOrWhiteSpace(customPattern) ? BuiltIn : [Compile(customPattern.Trim()), .. BuiltIn];
        foreach (var pattern in patterns)
        {
            var match = Match(pattern, path);
            if (match is null || Group(match, "Title") is not { } title) continue;

            return new BookPathDetails(
                Group(match, "Author"),
                title,
                Group(match, "Series"),
                Number(Group(match, "SeriesIndex")),
                Group(match, "Narrator"),
                int.TryParse(Group(match, "Year"), out var year) ? year : null,
                asin ?? BookIdentifiers.Asin(Group(match, "Asin")),
                BookIdentifiers.Isbn13(Group(match, "Isbn")));
        }

        return new BookPathDetails(null, Path.GetFileNameWithoutExtension(unit.Files[0]), null, null, null, null, asin, null);
    }

    private static string RelativePath(AudiobookUnit unit, bool standsAlone)
    {
        var folder = Path.GetRelativePath(unit.Root, unit.Folder).Replace('\\', '/');
        var file = Path.GetFileName(unit.Files[0]);
        if (folder == ".") return file;
        return standsAlone ? $"{folder}/{Path.GetFileNameWithoutExtension(file)}/{file}" : $"{folder}/{file}";
    }
}
