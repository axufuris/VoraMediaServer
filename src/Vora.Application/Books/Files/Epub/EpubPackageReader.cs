using System.Xml.Linq;

namespace Vora.Application.Books.Files.Epub;

internal sealed class EpubPackageReader(BookArchive archive, string packagePath, XDocument package)
{
    private static readonly string[] DocumentTypes = ["application/xhtml+xml", "text/html", "application/x-dtbook+xml", "text/x-oeb1-document"];

    private readonly string _folder = EpubPath.Folder(packagePath);
    private readonly Dictionary<string, EpubResource> _byId = new(StringComparer.Ordinal);

    public EpubBook Read()
    {
        if (package.Root is null || !package.Root.IsNamed("package"))
        {
            throw new BookFileException(BookFileProblem.NotABook, "The EPUB's package file doesn't describe a book.");
        }

        var resources = ReadManifest();
        var spineElement = package.Root.ElementsNamed("spine").FirstOrDefault();
        var spine = ReadSpine(spineElement);
        if (spine.Count == 0)
        {
            throw new BookFileException(BookFileProblem.Damaged, "The EPUB has no readable chapters.");
        }

        var metadataElements = package.Root.ElementsNamed("metadata").Elements().ToList();
        var (contents, landmarks) = new EpubContentsReader(archive, resources).Read(NcxOf(spineElement, resources));
        if (landmarks.Count == 0) landmarks = ReadGuide();

        return new EpubBook(
            package.Root.Attr("version")?.Trim() ?? "2.0",
            OpfReader.ReadMetadata(package),
            packagePath,
            resources,
            spine,
            contents,
            landmarks,
            Progression(spineElement),
            OpfReader.MetaProperty(metadataElements, "rendition:layout") == "pre-paginated"
                || string.Equals(OpfReader.MetaContent(metadataElements, "fixed-layout"), "true", StringComparison.OrdinalIgnoreCase),
            resources.Any(resource => resource.MediaOverlayPath is not null),
            FindCover(resources, spine, landmarks, metadataElements));
    }

    private List<EpubResource> ReadManifest()
    {
        var items = package.Root?.ElementsNamed("manifest").SelectMany(manifest => manifest.ElementsNamed("item")).ToList() ?? [];
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item.Attr("id") is { } id && EpubPath.Resolve(_folder, item.Attr("href")) is { } path && archive.ActualName(path) is { } name)
            {
                paths.TryAdd(id, name);
            }
        }

        var resources = new List<EpubResource>();
        foreach (var item in items)
        {
            if (item.Attr("id") is not { } id || !paths.TryGetValue(id, out var path) || _byId.ContainsKey(id)) continue;
            var resource = new EpubResource(
                path,
                item.Attr("media-type")?.Trim().ToLowerInvariant() ?? "application/octet-stream",
                Words(item.Attr("properties")),
                item.Attr("media-overlay") is { } overlay ? paths.GetValueOrDefault(overlay) : null);
            _byId[id] = resource;
            resources.Add(resource);
        }
        return resources;
    }

    private List<EpubSpineItem> ReadSpine(XElement? spine) =>
        spine?.ElementsNamed("itemref")
            .Select(reference => _byId.GetValueOrDefault(reference.Attr("idref") ?? "") is { } resource
                ? new EpubSpineItem(resource, !string.Equals(reference.Attr("linear"), "no", StringComparison.OrdinalIgnoreCase), Words(reference.Attr("properties")))
                : null)
            .OfType<EpubSpineItem>()
            .ToList() ?? [];

    private string? NcxOf(XElement? spine, List<EpubResource> resources) =>
        _byId.GetValueOrDefault(spine?.Attr("toc") ?? "")?.Path
        ?? resources.FirstOrDefault(resource => resource.MediaType == "application/x-dtbncx+xml")?.Path;

    private List<EpubLandmark> ReadGuide() =>
        package.Root?.ElementsNamed("guide").SelectMany(guide => guide.ElementsNamed("reference"))
            .Select(reference => EpubPath.Resolve(_folder, reference.Attr("href")) is { } path && archive.ActualName(path) is { } name
                ? new EpubLandmark(reference.Attr("type")?.Trim().ToLowerInvariant() ?? "", reference.Attr("title"), name, EpubPath.Fragment(reference.Attr("href")))
                : null)
            .OfType<EpubLandmark>()
            .ToList() ?? [];

    private static EpubPageProgression Progression(XElement? spine) =>
        spine?.Attr("page-progression-direction")?.Trim().ToLowerInvariant() switch
        {
            "rtl" => EpubPageProgression.RightToLeft,
            "ltr" => EpubPageProgression.LeftToRight,
            _ => EpubPageProgression.Default
        };

    private string? FindCover(
        List<EpubResource> resources,
        List<EpubSpineItem> spine,
        IReadOnlyList<EpubLandmark> landmarks,
        List<XElement> metadataElements)
    {
        if (resources.FirstOrDefault(resource => resource.Properties.Contains("cover-image")) is { } marked && IsPicture(marked)) return marked.Path;

        if (OpfReader.MetaContent(metadataElements, "cover") is { } cover)
        {
            var named = _byId.GetValueOrDefault(cover)
                ?? resources.FirstOrDefault(resource => resource.Path == archive.ActualName(EpubPath.Resolve(_folder, cover) ?? ""));
            if (named is not null && PictureOf(named, resources) is { } path) return path;
        }

        if (landmarks.FirstOrDefault(landmark => landmark.Type is "cover" or "other.ms-coverimage-standard") is { } guide
            && resources.FirstOrDefault(resource => resource.Path == guide.Path) is { } page
            && PictureOf(page, resources) is { } fromPage)
        {
            return fromPage;
        }

        var byName = resources.FirstOrDefault(resource => IsPicture(resource)
            && Path.GetFileNameWithoutExtension(resource.Path).Contains("cover", StringComparison.OrdinalIgnoreCase));
        return byName?.Path ?? PictureOf(spine[0].Resource, resources);
    }

    private string? PictureOf(EpubResource resource, List<EpubResource> resources)
    {
        if (IsPicture(resource)) return resource.Path;
        if (!DocumentTypes.Contains(resource.MediaType)) return null;
        try
        {
            var folder = EpubPath.Folder(resource.Path);
            return EpubFile.LoadXml(archive, resource.Path).Descendants()
                .Where(element => element.IsNamed("img") || element.IsNamed("image"))
                .Select(element => EpubPath.Resolve(folder, element.Attr("src") ?? element.Attr("href")))
                .Select(path => resources.FirstOrDefault(candidate => path is not null && candidate.Path == archive.ActualName(path)))
                .FirstOrDefault(candidate => candidate is not null && IsPicture(candidate))?.Path;
        }
        catch (BookFileException)
        {
            return null;
        }
    }

    private static bool IsPicture(EpubResource resource) =>
        resource.MediaType.StartsWith("image/", StringComparison.Ordinal) && resource.MediaType != "image/svg+xml";

    private static IReadOnlyList<string> Words(string? value) =>
        value?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];
}
