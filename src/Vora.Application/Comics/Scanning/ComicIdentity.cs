using System.Globalization;
using System.Text.RegularExpressions;
using Vora.Application.Books;
using Vora.Application.Comics.Names;
using Vora.Domain.Enums;

namespace Vora.Application.Comics.Scanning;

public sealed record ComicIdentity
{
    public required string Series { get; init; }
    public required string SeriesKey { get; init; }
    public required string Title { get; init; }
    public required string IssueKey { get; init; }
    public required ComicIssueKind Kind { get; init; }
    public int? RunNumber { get; init; }
    public int? RunYear { get; init; }
    public string? Number { get; init; }
    public string? NumberEnd { get; init; }
    public int? VolumeNumber { get; init; }
    public int? VolumeNumberEnd { get; init; }
    public decimal SortNumber { get; init; }
    public string? StoryTitle { get; init; }
    public int? Year { get; init; }
}

public static partial class ComicIdentities
{
    private const int FirstYear = 1900;
    private const int LongestNumber = 32;
    private const decimal WidestRange = 100;
    private const decimal LargestSortNumber = 99_999_999;

    public static ComicIdentity Resolve(string relativePath, ComicInfo? info, string? customPattern = null) =>
        Resolve(relativePath, info, ComicPageNames.Silent, ComicVolumesOnDisk.None, customPattern);

    public static ComicIdentity Resolve(string relativePath, ComicInfo? info, ComicPageNames inside, ComicVolumesOnDisk volumes, string? customPattern = null)
    {
        var named = ResolveByName(relativePath, info, customPattern, inside.IsAnnual);
        if (info?.Volume != null || named.RunNumber == null || inside.Volume is not { } volume || volume.SeriesKey != named.SeriesKey || volume.Number == named.RunNumber) return named;
        return volumes.Has(named.SeriesKey, volume.Number, out var started) ? named with { RunNumber = volume.Number, RunYear = started } : named;
    }

    private static ComicIdentity ResolveByName(string relativePath, ComicInfo? info, string? customPattern, bool isAnnualInside)
    {
        var name = ComicPatternNames.Read(relativePath, customPattern) ?? ComicFileNames.Read(relativePath) ?? new ComicFileName { Series = Path.GetFileNameWithoutExtension(relativePath) };
        var number = Number(info?.Number) ?? Number(name.Issue);
        var kind = KindOf(name, info, number, relativePath);
        if (kind == ComicIssueKind.Issue && isAnnualInside && info?.Number == null) kind = ComicIssueKind.Annual;
        var volumeInFile = info?.Volume is { } tagged ? tagged >= FirstYear ? null : tagged : name.Volume;
        var volumeIsItsOwn = VolumeIsItsOwn(kind, number, info, name, relativePath);

        var series = (info?.Series ?? name.Series).Trim();
        var volume = volumeIsItsOwn ? volumeInFile : null;
        var volumeEnd = volume != null && name.VolumeEnd > volume ? name.VolumeEnd : null;
        var numberEnd = info?.Number == null ? RangeEnd(number, name.IssueEnd) : null;
        var story = info?.Title ?? name.IssueTitle;
        var year = info?.Year ?? name.Year;

        return new ComicIdentity
        {
            Series = series,
            SeriesKey = Or(BookNames.TitleKey(series), series.ToLowerInvariant()),
            Title = TitleOf(series, kind, number, numberEnd, volume, volumeEnd, story, year),
            IssueKey = KeyOf(kind, number, numberEnd, volume, volumeEnd, story, year),
            Kind = kind,
            RunNumber = volumeIsItsOwn ? null : volumeInFile,
            RunYear = info?.Volume is >= FirstYear and var started ? started : kind == ComicIssueKind.Volume && FolderNames(relativePath, name.Volume) ? null : name.VolumeYear,
            Number = number,
            NumberEnd = numberEnd,
            VolumeNumber = volume,
            VolumeNumberEnd = volumeEnd,
            SortNumber = Math.Clamp(ComicFileNames.OrderOf(number) ?? volume ?? (kind is ComicIssueKind.Annual or ComicIssueKind.Special ? year : null) ?? 0, -LargestSortNumber, LargestSortNumber),
            StoryTitle = story,
            Year = year
        };
    }

    private static ComicIssueKind KindOf(ComicFileName name, ComicInfo? info, string? number, string relativePath)
    {
        if (Tagged(info?.Format) is { } tagged) return tagged;
        if (name.Kind is ComicFileKind.Annual) return ComicIssueKind.Annual;
        if (name.Kind is ComicFileKind.Special) return ComicIssueKind.Special;
        if (name.Kind is ComicFileKind.OneShot) return ComicIssueKind.OneShot;
        if (name.Kind is ComicFileKind.TradePaperback) return ComicIssueKind.TradePaperback;
        if (name.Kind is ComicFileKind.Hardcover) return ComicIssueKind.Hardcover;
        if (name.Kind is ComicFileKind.Omnibus) return ComicIssueKind.Omnibus;
        if (name.Kind is ComicFileKind.GraphicNovel) return ComicIssueKind.GraphicNovel;
        if (number == null) return name.Kind == ComicFileKind.CollectedVolume || info?.Volume is < FirstYear ? ComicIssueKind.Volume : ComicIssueKind.OneShot;
        return info?.Direction == ComicReadingDirection.RightToLeft || ChapterWord().IsMatch(FileName(relativePath)) ? ComicIssueKind.Chapter : ComicIssueKind.Issue;
    }

    private static ComicIssueKind? Tagged(string? format) => format?.Trim().ToLowerInvariant() switch
    {
        "annual" => ComicIssueKind.Annual,
        "special" => ComicIssueKind.Special,
        "one-shot" or "one shot" or "1 shot" or "1-shot" => ComicIssueKind.OneShot,
        "tpb" or "trade paper back" or "trade paperback" => ComicIssueKind.TradePaperback,
        "hc" or "hard cover" or "hardcover" or "hard-cover" => ComicIssueKind.Hardcover,
        "omnibus" => ComicIssueKind.Omnibus,
        "gn" or "graphic novel" => ComicIssueKind.GraphicNovel,
        _ => null
    };

    private static bool VolumeIsItsOwn(ComicIssueKind kind, string? number, ComicInfo? info, ComicFileName name, string relativePath) => kind switch
    {
        ComicIssueKind.Volume or ComicIssueKind.Chapter => true,
        ComicIssueKind.TradePaperback or ComicIssueKind.Hardcover or ComicIssueKind.Omnibus or ComicIssueKind.GraphicNovel =>
            number == null && (info?.Volume != null || !FolderNames(relativePath, name.Volume)),
        _ => false
    };

    private static bool FolderNames(string relativePath, int? volume) =>
        volume is { } wanted && relativePath.Replace('\\', '/').Split('/')[..^1].Any(folder =>
            VolumeFolder().Match(folder) is { Success: true } match && int.Parse(match.Groups["Volume"].Value, CultureInfo.InvariantCulture) == wanted);

    private static string? Number(string? text) =>
        ComicFileNames.CleanIssue(text?.Trim().TrimStart('#')) is { Length: > 0 and <= LongestNumber } number ? number : null;

    private static string? RangeEnd(string? start, string? end) =>
        ComicFileNames.OrderOf(start) is { } first && ComicFileNames.OrderOf(end) is { } last && decimal.IsInteger(last) && last > first && last - first <= WidestRange ? Number(end) : null;

    private static string KeyOf(ComicIssueKind kind, string? number, string? numberEnd, int? volume, int? volumeEnd, string? story, int? year)
    {
        var prefix = kind == ComicIssueKind.Chapter ? "issue" : kind.ToString().ToLowerInvariant();
        if (number != null) return $"{prefix}|{number}{(numberEnd == null ? string.Empty : $"-{numberEnd}")}";
        if (volume != null) return $"{prefix}|v{volume}{(volumeEnd == null ? string.Empty : $"-{volumeEnd}")}";
        return kind is ComicIssueKind.Annual or ComicIssueKind.Special && year != null
            ? $"{prefix}|y{year}|{BookNames.TitleKey(story)}"
            : $"{prefix}|{BookNames.TitleKey(story)}";
    }

    private static string TitleOf(string series, ComicIssueKind kind, string? number, string? numberEnd, int? volume, int? volumeEnd, string? story, int? year)
    {
        var numbers = number == null ? null : $"{number}{(numberEnd == null ? string.Empty : $"–{numberEnd}")}";
        var volumes = volume == null ? null : $"{volume}{(volumeEnd == null ? string.Empty : $"–{volumeEnd}")}";
        var label = WordFor(kind);
        return (numbers, volumes) switch
        {
            ({ } n, _) when kind == ComicIssueKind.Chapter => $"{series} Chapter {n}",
            ({ } n, _) => label == null ? $"{series} #{n}" : $"{series} {label} #{n}",
            (_, { } v) => $"{series} Vol. {v}",
            _ when kind == ComicIssueKind.Annual && year != null => $"{series} Annual {year}",
            _ when story != null => $"{series}: {story}",
            _ => label == null ? series : $"{series} {label}"
        };
    }

    private static string? WordFor(ComicIssueKind kind) => kind switch
    {
        ComicIssueKind.Annual => "Annual",
        ComicIssueKind.Special => "Special",
        ComicIssueKind.TradePaperback => "TPB",
        ComicIssueKind.Hardcover => "HC",
        ComicIssueKind.Omnibus => "Omnibus",
        _ => null
    };

    private static string Or(string text, string fallback) => text.Length > 0 ? text : fallback;

    private static string FileName(string relativePath) => relativePath.Replace('\\', '/').Split('/')[^1];

    [GeneratedRegex(@"(?<!\w)(?:chapter|ch\.?|c(?=\d))\s*#?\s*\d", RegexOptions.IgnoreCase)]
    private static partial Regex ChapterWord();

    [GeneratedRegex(@"^\s*(?:v|vol\.?|volume)\s*(?<Volume>\d{1,4})(?!\d)", RegexOptions.IgnoreCase)]
    private static partial Regex VolumeFolder();
}
