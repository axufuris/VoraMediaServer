using System.Globalization;
using System.Xml.Linq;

namespace Vora.Application.Books.Files.Epub;

public static class OpfReader
{
    public static BookMetadata ReadMetadata(byte[] content, BookArchiveLimits? limits = null) =>
        ReadMetadata(BookXml.Load(content, limits ?? BookArchiveLimits.Default, "The book's metadata file"));

    internal static BookMetadata ReadMetadata(XDocument document)
    {
        var metadata = document.Root?.ElementsNamed("metadata").FirstOrDefault();
        if (metadata is null) return BookMetadata.Empty;

        var elements = metadata.Elements()
            .SelectMany(element => element.IsNamed("dc-metadata") || element.IsNamed("x-metadata") ? element.Elements() : [element])
            .ToList();
        var refinements = Refinements(elements);
        var identifiers = Identifiers(elements);
        var (title, subtitle) = Titles(elements, refinements);

        return new BookMetadata
        {
            Title = title?.Text(),
            Subtitle = subtitle?.Text(),
            SortTitle = title is null ? null : Refined(title, refinements, "file-as") ?? MetaContent(elements, "calibre:title_sort"),
            Creators = People(elements, refinements, "creator"),
            Contributors = People(elements, refinements, "contributor"),
            Languages = Values(elements, "language").Where(language => !language.Equals("und", StringComparison.OrdinalIgnoreCase)).ToList(),
            Identifiers = identifiers,
            Isbns = identifiers.Select(Isbn).OfType<string>().Distinct().ToList(),
            Asin = identifiers.Select(Asin).FirstOrDefault(asin => asin is not null),
            Publisher = Values(elements, "publisher").FirstOrDefault(),
            Published = Published(elements),
            Description = Values(elements, "description").FirstOrDefault(),
            Subjects = Values(elements, "subject"),
            Series = Series(elements, refinements),
            Rights = Values(elements, "rights").FirstOrDefault()
        };
    }

    internal static string? MetaContent(IEnumerable<XElement> elements, string name) =>
        elements.Where(element => element.IsNamed("meta") && string.Equals(element.Attr("name"), name, StringComparison.OrdinalIgnoreCase))
            .Select(element => element.Attr("content")?.Trim())
            .FirstOrDefault(content => !string.IsNullOrEmpty(content));

    internal static string? MetaProperty(IEnumerable<XElement> elements, string property) =>
        elements.Where(element => element.IsNamed("meta") && element.Attr("property") == property && element.Attr("refines") is null)
            .Select(element => element.Text())
            .FirstOrDefault(text => text is not null);

    private static ILookup<string, XElement> Refinements(IEnumerable<XElement> elements) =>
        elements.Where(element => element.IsNamed("meta") && element.Attr("refines") is not null)
            .ToLookup(element => (element.Attr("refines") ?? "").TrimStart('#'), StringComparer.Ordinal);

    private static string? Refined(XElement element, ILookup<string, XElement> refinements, string property) =>
        AllRefined(element, refinements, property).FirstOrDefault() ?? element.Attr(property)?.Trim();

    private static IEnumerable<string> AllRefined(XElement element, ILookup<string, XElement> refinements, string property)
    {
        var id = element.Attr("id");
        return id is null
            ? []
            : refinements[id].Where(meta => meta.Attr("property") == property).Select(meta => meta.Text()).OfType<string>();
    }

    private static List<string> Values(IEnumerable<XElement> elements, string name) =>
        elements.Where(element => element.IsNamed(name)).Select(element => element.Text()).OfType<string>().Distinct().ToList();

    private static (XElement? Title, XElement? Subtitle) Titles(List<XElement> elements, ILookup<string, XElement> refinements)
    {
        var titles = elements.Where(element => element.IsNamed("title") && element.Text() is not null).ToList();
        var main = titles.FirstOrDefault(title => Refined(title, refinements, "title-type") == "main") ?? titles.FirstOrDefault();
        var subtitle = titles.FirstOrDefault(title => title != main && Refined(title, refinements, "title-type") == "subtitle");
        return (main, subtitle);
    }

    private static List<BookContributor> People(List<XElement> elements, ILookup<string, XElement> refinements, string name) =>
        elements.Where(element => element.IsNamed(name) && element.Text() is not null)
            .SelectMany(element =>
            {
                var roles = AllRefined(element, refinements, "role").Append(element.Attr("role"))
                    .OfType<string>()
                    .Select(role => role.Trim().ToLowerInvariant())
                    .Where(role => role.Length > 0)
                    .Distinct()
                    .ToList();
                return BookNames.Read(element.Text() ?? "", Refined(element, refinements, "file-as"), roles);
            })
            .DistinctBy(person => (person.Name, string.Join(' ', person.Roles)))
            .ToList();

    private static List<BookIdentifier> Identifiers(IEnumerable<XElement> elements) =>
        elements.Where(element => element.IsNamed("identifier") && element.Text() is not null)
            .Select(element => new BookIdentifier(element.Attr("scheme")?.Trim(), element.Text() ?? ""))
            .Distinct()
            .ToList();

    private static string? Isbn(BookIdentifier identifier) =>
        IsScheme(identifier, "uuid") || IsScheme(identifier, "calibre") ? null : BookIdentifiers.Isbn13(identifier.Value);

    private static string? Asin(BookIdentifier identifier)
    {
        const string urn = "urn:asin:";
        var value = identifier.Value.StartsWith(urn, StringComparison.OrdinalIgnoreCase) ? identifier.Value[urn.Length..] : identifier.Value;
        return BookIdentifiers.Asin(value);
    }

    private static bool IsScheme(BookIdentifier identifier, string scheme) =>
        string.Equals(identifier.Scheme, scheme, StringComparison.OrdinalIgnoreCase);

    private static BookPublicationDate? Published(List<XElement> elements)
    {
        var dates = elements.Where(element => element.IsNamed("date") && element.Text() is not null).ToList();
        return dates.Where(date => date.Attr("event") is "original-publication" or "publication")
            .Concat(dates.Where(date => date.Attr("event") is null))
            .Select(date => BookDates.Parse(date.Text()))
            .FirstOrDefault(date => date is not null);
    }

    private static List<BookSeriesEntry> Series(List<XElement> elements, ILookup<string, XElement> refinements)
    {
        var series = elements
            .Where(element => element.IsNamed("meta") && element.Attr("property") == "belongs-to-collection" && element.Text() is not null)
            .Where(element => Refined(element, refinements, "collection-type") is null or "series")
            .Select(element => new BookSeriesEntry(element.Text() ?? "", Position(Refined(element, refinements, "group-position"))))
            .ToList();

        if (MetaContent(elements, "calibre:series") is { } calibre
            && !series.Any(entry => entry.Name.Equals(calibre, StringComparison.OrdinalIgnoreCase)))
        {
            series.Add(new BookSeriesEntry(calibre, Position(MetaContent(elements, "calibre:series_index"))));
        }
        return series;
    }

    private static decimal? Position(string? value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var position) ? position : null;
}
