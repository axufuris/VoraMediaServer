using System.Globalization;
using System.Text.RegularExpressions;
using Vora.Application.Books;

namespace Vora.Application.Comics.Names;

public sealed record ComicVolumeNamed(string SeriesKey, int Number);

public sealed record ComicPageNames
{
    public static ComicPageNames Silent { get; } = new();

    public bool IsAnnual { get; init; }
    public ComicVolumeNamed? Volume { get; init; }
    public string? Comic { get; init; }

    public static ComicPageNames Read(IReadOnlyList<string> pages) => ComicPageNamesReader.Read(pages);
}

internal static partial class ComicPageNamesReader
{
    private const int LongestComicName = 120;
    private const int HighestVolume = 99;

    public static ComicPageNames Read(IReadOnlyList<string> pages)
    {
        var names = pages.Select(page => page.Replace('\\', '/').Replace('_', ' ')).ToList();
        if (names.Count == 0) return ComicPageNames.Silent;

        var volume = names
            .Select(VolumeIn)
            .OfType<ComicVolumeNamed>()
            .GroupBy(named => named)
            .Where(group => IsMost(group.Count(), names.Count))
            .Select(group => group.Key)
            .FirstOrDefault();
        return new ComicPageNames
        {
            IsAnnual = IsMost(names.Count(name => AnnualWord().IsMatch(name)), names.Count),
            Volume = volume,
            Comic = ComicIn(names)
        };
    }

    private static bool IsMost(int count, int all) => count * 2 > all;

    private static ComicVolumeNamed? VolumeIn(string name)
    {
        foreach (var part in name.Split('/'))
        {
            if (VolumeWord().Match(part) is not { Success: true } match) continue;
            var number = int.Parse(match.Groups["Volume"].Value, CultureInfo.InvariantCulture);
            var series = BookNames.TitleKey(Brackets().Replace(part[..match.Index], " "));
            if (number is > 0 and <= HighestVolume && !string.IsNullOrEmpty(series)) return new ComicVolumeNamed(series, number);
        }
        return null;
    }

    private static string? ComicIn(List<string> names)
    {
        var folder = names
            .Select(name => name.Split('/'))
            .Where(parts => parts.Length > 1)
            .GroupBy(parts => parts[^2].Trim(), StringComparer.Ordinal)
            .Where(group => IsMost(group.Count(), names.Count))
            .Select(group => group.Key)
            .FirstOrDefault();
        var told = folder ?? (names.Count == 1 ? Path.GetFileNameWithoutExtension(names[0]) : SharedStart(names));
        if (ComicFileNames.Read(told.Replace('/', ' ')) is not { } read || read.Series.Count(char.IsLetter) < 3) return null;
        var comic = TrailingNumber().Replace(read.Series, string.Empty).Trim(' ', '-', '#');
        return comic.Length is > 0 and <= LongestComicName ? comic : null;
    }

    private static string SharedStart(List<string> names)
    {
        var start = Path.GetFileNameWithoutExtension(names[names.Count / 2].Split('/')[^1]);
        foreach (var name in names.Select(name => name.Split('/')[^1]))
        {
            var length = 0;
            while (length < start.Length && length < name.Length && char.ToUpperInvariant(start[length]) == char.ToUpperInvariant(name[length])) length++;
            if (length >= 3) start = start[..length];
        }
        return start;
    }

    [GeneratedRegex(@"(?<![A-Za-z])annual(?![A-Za-z])", RegexOptions.IgnoreCase)]
    private static partial Regex AnnualWord();

    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:v|vol\.?|volume)\s?(?<Volume>\d{1,2})(?!\d)", RegexOptions.IgnoreCase)]
    private static partial Regex VolumeWord();

    [GeneratedRegex(@"[\(\[][^\)\]]*[\)\]]")]
    private static partial Regex Brackets();

    [GeneratedRegex(@"[\s#-]*\d+$")]
    private static partial Regex TrailingNumber();
}
