using System.Net;
using System.Text.RegularExpressions;
using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Epub;

namespace Vora.Application.Books.Reading;

internal static partial class ContentsPlaces
{
    public static IReadOnlyDictionary<(string Path, string Fragment), double> Find(IReadOnlyList<EpubTocEntry> contents, Dictionary<string, EpubResource> resources, BookArchive archive)
    {
        var places = new Dictionary<(string Path, string Fragment), double>();
        foreach (var file in Flat(contents).Where(entry => entry.Path is not null).GroupBy(entry => entry.Path!, StringComparer.Ordinal))
        {
            var wanted = file.Select(entry => entry.Fragment).OfType<string>().ToHashSet(StringComparer.Ordinal);
            if (wanted.Count == 0 || file.Count() < 2 || !resources.TryGetValue(file.Key, out var resource) || EbookKinds.Of(resource.MediaType) != EbookKind.Page) continue;
            if (Read(archive, file.Key) is not { Length: > 0 } page) continue;
            foreach (Match match in Names().Matches(page))
            {
                var name = WebUtility.HtmlDecode(match.Groups["name"].Value);
                if (wanted.Remove(name)) places[(file.Key, name)] = Math.Round((double)match.Index / page.Length, 4);
                if (wanted.Count == 0) break;
            }
        }
        return places;
    }

    public static IReadOnlyDictionary<string, IReadOnlySet<string>> Fragments(IReadOnlyList<EbookLink> contents) =>
        Flat(contents).Select(link => Split(link.Href)).Where(target => target.Fragment is not null)
            .GroupBy(target => target.Page, target => target.Fragment!)
            .ToDictionary(page => page.Key, IReadOnlySet<string> (page) => page.ToHashSet(StringComparer.Ordinal));

    public static IEnumerable<EbookLink> Flat(IReadOnlyList<EbookLink> links) => links.SelectMany(link => Flat(link.Children ?? []).Prepend(link));

    public static (string Page, string? Fragment) Split(string href) =>
        href.IndexOf('#') is var at and >= 0 ? (href[..at], Uri.UnescapeDataString(href[(at + 1)..])) : (href, null);

    private static IEnumerable<EpubTocEntry> Flat(IReadOnlyList<EpubTocEntry> entries) => entries.SelectMany(entry => Flat(entry.Children).Prepend(entry));

    private static string? Read(BookArchive archive, string path)
    {
        try
        {
            return BookXml.Decode(archive.ReadBytes(path, EbookLimits.LongestResource));
        }
        catch (BookFileException)
        {
            return null;
        }
    }

    [GeneratedRegex("""\s(?:xml:)?(?:id|name)\s*=\s*(?:"(?<name>[^"]*)"|'(?<name>[^']*)')""")]
    private static partial Regex Names();
}
