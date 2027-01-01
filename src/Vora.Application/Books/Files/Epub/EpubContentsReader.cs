using System.Xml.Linq;

namespace Vora.Application.Books.Files.Epub;

internal sealed class EpubContentsReader(BookArchive archive, IReadOnlyList<EpubResource> resources)
{
    private static readonly string[] NoContents = [];

    public (IReadOnlyList<EpubTocEntry> Contents, IReadOnlyList<EpubLandmark> Landmarks) Read(string? ncxPath)
    {
        IReadOnlyList<EpubTocEntry> contents = [];
        IReadOnlyList<EpubLandmark> landmarks = [];

        if (resources.FirstOrDefault(resource => resource.Properties.Contains("nav"))?.Path is { } navPath && Load(navPath) is { } navigation)
        {
            var navs = navigation.DescendantsNamed("nav").ToList();
            var toc = navs.FirstOrDefault(nav => Types(nav).Contains("toc")) ?? navs.FirstOrDefault(nav => Types(nav).Length == 0);
            contents = toc is null ? [] : ReadList(toc.DescendantsNamed("ol").FirstOrDefault(), navPath);
            landmarks = ReadLandmarks(navs.FirstOrDefault(nav => Types(nav).Contains("landmarks")), navPath);
        }

        if (contents.Count == 0 && ncxPath is not null && Load(ncxPath) is { } ncx)
        {
            contents = ReadPoints(ncx.DescendantsNamed("navMap").FirstOrDefault(), ncxPath);
        }
        return (contents, landmarks);
    }

    private XDocument? Load(string path)
    {
        try
        {
            return EpubFile.LoadXml(archive, path);
        }
        catch (BookFileException)
        {
            return null;
        }
    }

    private List<EpubTocEntry> ReadList(XElement? list, string path) =>
        list?.ElementsNamed("li")
            .Select(item =>
            {
                var label = item.Elements().FirstOrDefault(element => !element.IsNamed("ol"));
                var link = item.Elements().Where(element => !element.IsNamed("ol"))
                    .SelectMany(element => element.DescendantsAndSelf())
                    .FirstOrDefault(element => element.IsNamed("a"));
                return Entry(link?.Text() ?? label?.Text(), link?.Attr("href"), path, ReadList(item.ElementsNamed("ol").FirstOrDefault(), path));
            })
            .OfType<EpubTocEntry>()
            .ToList() ?? [];

    private List<EpubTocEntry> ReadPoints(XElement? parent, string path) =>
        parent?.ElementsNamed("navPoint")
            .Select(point => Entry(
                point.ElementsNamed("navLabel").FirstOrDefault()?.Text(),
                point.ElementsNamed("content").FirstOrDefault()?.Attr("src"),
                path,
                ReadPoints(point, path)))
            .OfType<EpubTocEntry>()
            .ToList() ?? [];

    private EpubTocEntry? Entry(string? title, string? href, string path, IReadOnlyList<EpubTocEntry> children)
    {
        var target = Target(href, path);
        if (title is null && children.Count == 0) return null;
        return target is null && children.Count == 0
            ? null
            : new EpubTocEntry(title ?? "", target, target is null ? null : EpubPath.Fragment(href), children);
    }

    private List<EpubLandmark> ReadLandmarks(XElement? nav, string path) =>
        nav?.DescendantsNamed("a")
            .Select(link => Target(link.Attr("href"), path) is { } target
                ? new EpubLandmark(Types(link).FirstOrDefault() ?? "", link.Text(), target, EpubPath.Fragment(link.Attr("href")))
                : null)
            .OfType<EpubLandmark>()
            .ToList() ?? [];

    private string? Target(string? href, string path)
    {
        if (href is null) return null;
        return href.StartsWith('#') ? path : archive.ActualName(EpubPath.Resolve(EpubPath.Folder(path), href) ?? "");
    }

    private static string[] Types(XElement element) =>
        element.Attr("type")?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? NoContents;
}
