using System.Globalization;
using System.Text.RegularExpressions;
using Vora.Plugins.Providers.Local;

namespace Vora.Application.Books.Scanning;

public sealed record AudiobookPathDetails(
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
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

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

    public static AudiobookPathDetails Read(AudiobookUnit unit, bool standsAlone, string? customPattern = null)
    {
        var path = RelativePath(unit, standsAlone);
        var names = string.Concat(path, "/", Path.GetFileName(unit.Files[0]));
        var asin = BookIdentifiers.AsinIn(names);

        var patterns = string.IsNullOrWhiteSpace(customPattern) ? BuiltIn : [Compile(customPattern.Trim()), .. BuiltIn];
        foreach (var pattern in patterns)
        {
            var match = Match(pattern, path);
            if (match is not { Success: true } || Group(match, "Title") is not { } title) continue;

            return new AudiobookPathDetails(
                Group(match, "Author"),
                title,
                Group(match, "Series"),
                Number(Group(match, "SeriesIndex")),
                Group(match, "Narrator"),
                int.TryParse(Group(match, "Year"), out var year) ? year : null,
                asin ?? BookIdentifiers.Asin(Group(match, "Asin")),
                BookIdentifiers.Isbn13(Group(match, "Isbn")));
        }

        return new AudiobookPathDetails(null, Path.GetFileNameWithoutExtension(unit.Files[0]), null, null, null, null, asin, null);
    }

    private static string RelativePath(AudiobookUnit unit, bool standsAlone)
    {
        var folder = Path.GetRelativePath(unit.Root, unit.Folder).Replace('\\', '/');
        var file = Path.GetFileName(unit.Files[0]);
        if (folder == ".") return file;
        return standsAlone ? $"{folder}/{Path.GetFileNameWithoutExtension(file)}/{file}" : $"{folder}/{file}";
    }

    private static Regex Compile(string pattern) =>
        new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);

    private static Match? Match(Regex pattern, string path)
    {
        try
        {
            return pattern.Match(path);
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static string? Group(Match match, string name) =>
        match.Groups[name] is { Success: true } group && !string.IsNullOrWhiteSpace(group.Value) ? group.Value.Trim() : null;

    private static decimal? Number(string? text) =>
        decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ? number : null;
}
