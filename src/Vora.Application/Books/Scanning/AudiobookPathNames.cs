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

    public static string? ProblemWith(string? pattern) => BookPathPatterns.ProblemWith(pattern, "Title");

    public static BookPathDetails Read(AudiobookUnit unit, bool standsAlone, string? customPattern = null)
    {
        return ReadCustom(unit, standsAlone, customPattern)
            ?? Read(unit, standsAlone, BuiltIn)
            ?? new BookPathDetails(null, Path.GetFileNameWithoutExtension(unit.Files[0]), null, null, null, null, AsinOf(unit, standsAlone), null);
    }

    public static BookPathDetails? ReadCustom(AudiobookUnit unit, bool standsAlone, string? customPattern) =>
        string.IsNullOrWhiteSpace(customPattern) ? null : Read(unit, standsAlone, [Compile(customPattern.Trim())]);

    private static BookPathDetails? Read(AudiobookUnit unit, bool standsAlone, IReadOnlyList<Regex> patterns)
    {
        var path = RelativePath(unit, standsAlone);
        var asin = AsinOf(unit, standsAlone);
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

        return null;
    }

    private static string? AsinOf(AudiobookUnit unit, bool standsAlone) =>
        BookIdentifiers.AsinIn(string.Concat(RelativePath(unit, standsAlone), "/", Path.GetFileName(unit.Files[0])));

    private static string RelativePath(AudiobookUnit unit, bool standsAlone)
    {
        var folder = Path.GetRelativePath(unit.Root, unit.Folder).Replace('\\', '/');
        var file = Path.GetFileName(unit.Files[0]);
        if (folder == ".") return file;
        return standsAlone ? $"{folder}/{Path.GetFileNameWithoutExtension(file)}/{file}" : $"{folder}/{file}";
    }
}
