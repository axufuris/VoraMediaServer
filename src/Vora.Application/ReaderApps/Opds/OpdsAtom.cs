using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Vora.Application.ReaderApps.Opds;

public static class OpdsAtom
{
    public const string Navigation = "application/atom+xml;profile=opds-catalog;kind=navigation";
    public const string Acquisition = "application/atom+xml;profile=opds-catalog;kind=acquisition";
    public const string SearchType = "application/opensearchdescription+xml";

    private static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";
    private static readonly XNamespace Terms = "http://purl.org/dc/terms/";
    private static readonly XNamespace OpenSearch = "http://a9.com/-/spec/opensearch/1.1/";
    private static readonly XNamespace Threads = "http://purl.org/syndication/thread/1.0";
    private static readonly XNamespace Pages = "http://vaemendis.net/opds-pse/ns";

    public static string TypeOf(OpdsFeed feed) => feed.Publications.Count == 0 && feed.Doors.Count > 0 ? Navigation : Acquisition;

    public static byte[] Write(OpdsFeed feed, OpdsAddresses addresses)
    {
        var type = TypeOf(feed);
        return Write(new XElement(Atom + "feed",
            new XAttribute("xmlns", Atom.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "dcterms", Terms),
            new XAttribute(XNamespace.Xmlns + "opensearch", OpenSearch),
            new XAttribute(XNamespace.Xmlns + "thr", Threads),
            new XAttribute(XNamespace.Xmlns + "pse", Pages),
            new XElement(Atom + "id", "urn:vora:" + feed.Id),
            new XElement(Atom + "title", Clean(feed.Title)),
            new XElement(Atom + "updated", Time(feed.Updated)),
            new XElement(Atom + "author", new XElement(Atom + "name", "Vora")),
            Link("self", addresses.Feed(feed.Path, feed.Page), type),
            Link("start", addresses.Feed(string.Empty), Navigation),
            Link("search", addresses.Feed("search.xml"), SearchType),
            feed.HasMore ? Link("next", addresses.Feed(feed.Path, feed.Page + 1), type) : null,
            feed.Page > 1 ? Link("previous", addresses.Feed(feed.Path, feed.Page - 1), type) : null,
            feed.Total is { } total ? new XElement(OpenSearch + "totalResults", total) : null,
            feed.Total is not null ? new XElement(OpenSearch + "itemsPerPage", OpdsCatalog.PageSize) : null,
            feed.Doors.Select(door => Describe(door, feed, addresses)),
            feed.Publications.Select(publication => Describe(publication, addresses))));
    }

    public static byte[] WriteSearch(OpdsAddresses addresses) => Write(new XElement(OpenSearch + "OpenSearchDescription",
        new XAttribute("xmlns", OpenSearch.NamespaceName),
        new XElement(OpenSearch + "ShortName", "Vora"),
        new XElement(OpenSearch + "Description", "Search the books and comics in Vora"),
        new XElement(OpenSearch + "InputEncoding", "UTF-8"),
        new XElement(OpenSearch + "OutputEncoding", "UTF-8"),
        new XElement(OpenSearch + "Url",
            new XAttribute("type", Acquisition),
            new XAttribute("template", addresses.Feed("search") + "?q={searchTerms}"))));

    private static XElement Describe(OpdsDoor door, OpdsFeed feed, OpdsAddresses addresses) => new(Atom + "entry",
        new XElement(Atom + "id", "urn:vora:" + door.Path),
        new XElement(Atom + "title", Clean(door.Title)),
        new XElement(Atom + "updated", Time(feed.Updated)),
        new XElement(Atom + "content", new XAttribute("type", "text"), Clean(door.Summary ?? door.Title)),
        Link("subsection", addresses.Feed(door.Path), door.LeadsToBooks ? Acquisition : Navigation, door.Count is { } count ? new XAttribute(Threads + "count", count) : null),
        Cover(door.CoverUrl, addresses));

    private static XElement Describe(OpdsPublication publication, OpdsAddresses addresses) => new(Atom + "entry",
        new XElement(Atom + "id", "urn:uuid:" + publication.Id),
        new XElement(Atom + "title", Clean(publication.Title)),
        new XElement(Atom + "updated", Time(publication.Updated)),
        publication.Authors.Select(author => new XElement(Atom + "author", new XElement(Atom + "name", Clean(author)))),
        publication.Language is { } language ? new XElement(Terms + "language", Clean(language)) : null,
        publication.Publisher is { } publisher ? new XElement(Terms + "publisher", Clean(publisher)) : null,
        publication.Issued is { } issued ? new XElement(Terms + "issued", issued) : null,
        publication.Summary is { Length: > 0 } summary ? new XElement(Atom + "summary", new XAttribute("type", "text"), Clean(summary)) : null,
        Cover(publication.CoverUrl, addresses),
        publication.Files.Select(file => Link(OpdsRelations.Acquisition, addresses.Shared(file.Path), file.MediaType,
            new XAttribute("title", file.Title), file.SizeBytes > 0 ? new XAttribute("length", file.SizeBytes) : null)),
        publication.Stream is { } stream
            ? Link(OpdsRelations.Stream, addresses.Shared(stream.Path), "image/jpeg",
                new XAttribute(Pages + "count", stream.Pages),
                stream.LastRead is { } page ? new XAttribute(Pages + "lastRead", page) : null)
            : null);

    private static XElement[] Cover(string? url, OpdsAddresses addresses) => url is null
        ? []
        : [Link(OpdsRelations.Image, addresses.Picture(url, 780), "image/jpeg"), Link(OpdsRelations.Thumbnail, addresses.Picture(url, 200), "image/jpeg")];

    private static XElement Link(string relation, string address, string type, params XAttribute?[] more) =>
        new(Atom + "link", new XAttribute("rel", relation), new XAttribute("href", address), new XAttribute("type", type), more);

    private static string Time(DateTime time) => DateTime.SpecifyKind(time, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string Clean(string text) => string.Concat(text.EnumerateRunes().Where(rune => rune.Value > char.MaxValue || XmlConvert.IsXmlChar((char)rune.Value)));

    private static byte[] Write(XElement root)
    {
        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false) })) root.Save(writer);
        return output.ToArray();
    }
}
