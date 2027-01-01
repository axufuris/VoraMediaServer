using System.Text.RegularExpressions;
using Vora.Application.Books.Scanning;
using static Vora.Application.Books.Scanning.BookPathPatterns;

namespace Vora.Application.Comics.Names;

public static class ComicPatternNames
{
    public static string? ProblemWith(string? pattern) => BookPathPatterns.ProblemWith(pattern, "Series");

    public static ComicFileName? Read(string relativePath, string? customPattern)
    {
        if (string.IsNullOrWhiteSpace(customPattern)) return null;

        var path = relativePath.Replace('\\', '/');
        var folders = path.LastIndexOf('/') + 1;
        path = path[..folders] + Path.GetFileNameWithoutExtension(path[folders..]);
        if (Match(Compile(customPattern.Trim()), path) is not { } match || Group(match, "Series") is not { } series) return null;

        var issue = ComicFileNames.CleanIssue(Group(match, "Issue")?.TrimStart('#'));
        var volume = Whole(match, "Volume");
        return new ComicFileName
        {
            Series = series,
            Kind = SpecialKind(Group(match, "Special")) ?? (issue != null ? ComicFileKind.Issue : volume != null ? ComicFileKind.CollectedVolume : ComicFileKind.Standalone),
            Volume = volume,
            VolumeYear = Whole(match, "VolumeYear"),
            Year = Whole(match, "Year"),
            Issue = issue,
            IssueEnd = ComicFileNames.CleanIssue(Group(match, "IssueEnd")?.TrimStart('#')),
            IssueTitle = Group(match, "IssueTitle")
        };
    }

    private static int? Whole(Match match, string group) =>
        Group(match, group) is { Length: <= 4 } text && int.TryParse(text, out var number) && number >= 0 ? number : null;

    private static ComicFileKind? SpecialKind(string? text) => text?.Replace('-', ' ').ToLowerInvariant() switch
    {
        null => null,
        "annual" => ComicFileKind.Annual,
        "one shot" or "oneshot" or "os" => ComicFileKind.OneShot,
        "tpb" or "trade paperback" => ComicFileKind.TradePaperback,
        "hc" or "hardcover" or "hard cover" => ComicFileKind.Hardcover,
        "omnibus" => ComicFileKind.Omnibus,
        "gn" or "graphic novel" => ComicFileKind.GraphicNovel,
        _ => ComicFileKind.Special
    };
}
