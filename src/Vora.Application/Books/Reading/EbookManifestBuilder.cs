using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Epub;

namespace Vora.Application.Books.Reading;

internal static class EbookManifestBuilder
{
    public static EbookManifest Build(EpubBook book, List<EpubSpineItem> order, Dictionary<string, EpubResource> resources, EbookAddresses addresses, BookArchive archive)
    {
        var read = order.Select(item => item.Resource.Path).ToHashSet(StringComparer.Ordinal);
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        var toc = Toc(book.Contents, resources, titles, ContentsPlaces.Find(book.Contents, resources, archive));
        return new EbookManifest(
            "https://readium.org/webpub-manifest/context.jsonld",
            Metadata(book),
            [
                new EbookLink { Href = "manifest.json", Type = EbookManifest.MediaType, Rel = "self" },
                new EbookLink { Href = "positions.json", Type = EbookPositions.MediaType }
            ],
            order.Select(item => new EbookLink
            {
                Href = EbookAddresses.Href(item.Resource.Path),
                Type = ServedType(item.Resource),
                Title = titles.GetValueOrDefault(item.Resource.Path),
                Properties = Side(item.Properties) is { } side ? new EbookLinkProperties { Page = side } : null
            }).ToList(),
            resources.Values.Where(resource => !read.Contains(resource.Path) && EbookKinds.Of(resource.MediaType) != EbookKind.Other)
                .Select(resource => new EbookLink
                {
                    Href = EbookAddresses.Href(resource.Path),
                    Type = ServedType(resource),
                    Rel = book.CoverPath is { } cover && addresses.Find(cover) == resource.Path ? "cover" : null
                }).ToList(),
            toc);
    }

    public static EbookPositions Positions(EpubBook book, List<EpubSpineItem> order, BookArchive archive)
    {
        var lengths = archive.Entries.ToDictionary(entry => entry.Name, entry => entry.Length, StringComparer.Ordinal);
        var counts = order.Select(item => book.IsFixedLayout
            ? 1
            : (int)Math.Clamp((lengths.GetValueOrDefault(item.Resource.Path) + EbookLimits.BytesPerPosition - 1) / EbookLimits.BytesPerPosition, 1, BookArchiveLimits.Default.MaxXmlBytes / EbookLimits.BytesPerPosition)).ToList();
        var total = counts.Sum();
        var positions = new List<EbookPosition>(total);
        for (var index = 0; index < order.Count; index++)
        {
            var href = EbookAddresses.Href(order[index].Resource.Path);
            var type = ServedType(order[index].Resource);
            for (var place = 0; place < counts[index]; place++)
            {
                positions.Add(new EbookPosition(href, type, new EbookLocations(positions.Count + 1, (double)place / counts[index], (double)positions.Count / total)));
            }
        }
        return new EbookPositions(total, positions);
    }

    private static EbookManifestMetadata Metadata(EpubBook book)
    {
        var metadata = book.Metadata;
        return new EbookManifestMetadata
        {
            Title = metadata.Title ?? "Untitled",
            Subtitle = metadata.Subtitle,
            Identifier = metadata.Isbns.Count > 0 ? "urn:isbn:" + metadata.Isbns[0] : metadata.Identifiers.Select(identifier => identifier.Value).FirstOrDefault(value => value.StartsWith("urn:", StringComparison.OrdinalIgnoreCase)),
            Authors = metadata.Creators.Count == 0 ? null : metadata.Creators.Select(person => new EbookPerson(person.Name, person.SortName)).ToList(),
            Publisher = metadata.Publisher,
            Languages = metadata.Languages.Count == 0 ? null : metadata.Languages,
            ReadingProgression = book.PageProgression switch
            {
                EpubPageProgression.RightToLeft => "rtl",
                EpubPageProgression.LeftToRight => "ltr",
                _ => null
            },
            Layout = book.IsFixedLayout ? "fixed" : null
        };
    }

    private static List<EbookLink> Toc(IReadOnlyList<EpubTocEntry> entries, Dictionary<string, EpubResource> resources, Dictionary<string, string> titles, IReadOnlyDictionary<(string Path, string Fragment), double> places)
    {
        var links = new List<EbookLink>();
        foreach (var entry in entries)
        {
            var path = entry.Path is { } known && resources.TryGetValue(known, out var resource) && EbookKinds.Of(resource.MediaType) is EbookKind.Page or EbookKind.Drawing ? known : null;
            if (path is not null) titles.TryAdd(path, entry.Title);
            var children = Toc(entry.Children, resources, titles, places);
            var href = path is not null ? EbookAddresses.Href(path, entry.Fragment) : children.FirstOrDefault()?.Href;
            if (href is null) continue;
            links.Add(new EbookLink
            {
                Href = href,
                Title = entry.Title,
                Properties = path is null ? children[0].Properties : entry.Fragment is { } fragment && places.TryGetValue((path, fragment), out var place) ? new EbookLinkProperties { Progression = place } : null,
                Children = children.Count == 0 ? null : children
            });
        }
        return links;
    }

    private static string ServedType(EpubResource resource) => EbookKinds.ServedType(EbookKinds.Of(resource.MediaType), resource.MediaType);

    private static string? Side(IReadOnlyList<string> properties)
    {
        foreach (var property in properties)
        {
            switch (property)
            {
                case "page-spread-left" or "rendition:page-spread-left":
                    return "left";
                case "page-spread-right" or "rendition:page-spread-right":
                    return "right";
                case "page-spread-center" or "rendition:page-spread-center":
                    return "center";
            }
        }
        return null;
    }
}
