using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Vora.Application.Books.Files.Epub;

internal static class EpubWriter
{
    private const string Folder = "EPUB/";
    private const string CoverPage = "text/cover.xhtml";
    private const string FallbackTitle = "Untitled";

    private static readonly DateTimeOffset FixedTime = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Container = "urn:oasis:names:tc:opendocument:xmlns:container";

    public static void Write(EpubDraft draft, Stream output, CancellationToken cancellationToken)
    {
        var documents = WithCoverPage(draft);
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        Add(zip, "mimetype", "application/epub+zip"u8, CompressionLevel.NoCompression);
        Add(zip, "META-INF/container.xml", ContainerDocument());
        Add(zip, Folder + "package.opf", Package(draft, documents));
        Add(zip, Folder + "nav.xhtml", Navigation(draft, documents));
        foreach (var document in documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Add(zip, Folder + document.Path, document.Content);
        }
        foreach (var file in draft.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var isPacked = file.MediaType.StartsWith("image/", StringComparison.Ordinal) && file.MediaType is not ("image/svg+xml" or "image/bmp");
            Add(zip, Folder + file.Path, file.Read(), isPacked ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
        }
    }

    private static List<EpubDraftDocument> WithCoverPage(EpubDraft draft)
    {
        var documents = draft.Documents.ToList();
        if (draft.CoverPath is null || documents.Count > 0 && Shows(documents[0], draft.CoverPath)) return documents;

        documents.Insert(0, new EpubDraftDocument(CoverPage, Xhtml.Page("Cover",
            new XElement(Xhtml.Name("div"),
                new XAttribute("style", "text-align:center;margin:0;padding:0"),
                new XElement(Xhtml.Name("img"),
                    new XAttribute("src", "../" + draft.CoverPath),
                    new XAttribute("alt", "Cover"),
                    new XAttribute("style", "max-width:100%;max-height:100vh"))))));
        return documents;
    }

    private static bool Shows(EpubDraftDocument document, string path) =>
        document.Content.Descendants().Any(element => element.Attributes().Any(attribute => attribute.Value == "../" + path));

    private static XDocument ContainerDocument() =>
        new(new XElement(Container + "container",
            new XAttribute("version", "1.0"),
            new XElement(Container + "rootfiles",
                new XElement(Container + "rootfile",
                    new XAttribute("full-path", Folder + "package.opf"),
                    new XAttribute("media-type", "application/oebps-package+xml")))));

    private static XDocument Package(EpubDraft draft, List<EpubDraftDocument> documents)
    {
        var manifest = new XElement(Opf + "manifest", Item("nav", "nav.xhtml", "application/xhtml+xml", "nav"));
        var spine = new XElement(Opf + "spine");
        if (draft.PageProgression != EpubPageProgression.Default)
        {
            spine.Add(new XAttribute("page-progression-direction", draft.PageProgression == EpubPageProgression.RightToLeft ? "rtl" : "ltr"));
        }

        for (var index = 0; index < documents.Count; index++)
        {
            var id = $"text{index + 1}";
            var hasSvg = documents[index].Content.Descendants().Any(element => element.Name.Namespace == Xhtml.Svg);
            manifest.Add(Item(id, documents[index].Path, "application/xhtml+xml", hasSvg ? "svg" : null));
            spine.Add(new XElement(Opf + "itemref", new XAttribute("idref", id)));
        }
        for (var index = 0; index < draft.Files.Count; index++)
        {
            var file = draft.Files[index];
            manifest.Add(Item($"file{index + 1}", file.Path, file.MediaType, file.Path == draft.CoverPath ? "cover-image" : null));
        }

        return new XDocument(new XElement(Opf + "package",
            new XAttribute("version", "3.0"),
            new XAttribute("unique-identifier", "book-id"),
            Metadata(draft),
            manifest,
            spine));
    }

    private static XElement Metadata(EpubDraft draft)
    {
        var book = draft.Metadata;
        var metadata = new XElement(Opf + "metadata", new XAttribute(XNamespace.Xmlns + "dc", Dc));
        var identifiers = book.Identifiers.Select(Address).DefaultIfEmpty("vora:" + (book.Title ?? FallbackTitle)).ToList();
        metadata.Add(new XElement(Dc + "identifier", new XAttribute("id", "book-id"), identifiers[0]));
        metadata.Add(identifiers.Skip(1).Select(identifier => new XElement(Dc + "identifier", identifier)));
        metadata.Add(new XElement(Dc + "title", book.Title ?? FallbackTitle));
        metadata.Add(book.Languages.DefaultIfEmpty("und").Select(language => new XElement(Dc + "language", language)));
        AddPeople(metadata, "creator", book.Creators);
        AddPeople(metadata, "contributor", book.Contributors);
        AddText(metadata, "publisher", book.Publisher);
        AddText(metadata, "date", Date(book.Published));
        AddText(metadata, "description", book.Description);
        AddText(metadata, "rights", book.Rights);
        metadata.Add(book.Subjects.Select(subject => new XElement(Dc + "subject", subject)));
        metadata.Add(Meta("dcterms:modified", FixedTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)));
        if (draft.FixedLayout is not null) metadata.Add(Meta("rendition:layout", "pre-paginated"));
        return metadata;
    }

    private static string Address(BookIdentifier identifier) => identifier.Scheme switch
    {
        "ISBN" => "urn:isbn:" + identifier.Value,
        "ASIN" => "urn:asin:" + identifier.Value,
        _ => identifier.Value
    };

    private static void AddPeople(XElement metadata, string name, IReadOnlyList<BookContributor> people)
    {
        for (var index = 0; index < people.Count; index++)
        {
            var id = $"{name}{index + 1}";
            metadata.Add(new XElement(Dc + name, new XAttribute("id", id), people[index].Name));
            if (people[index].SortName is { } sortName) metadata.Add(Meta("file-as", sortName, id));
            metadata.Add(people[index].Roles.Select(role => Meta("role", role, id)));
        }
    }

    private static void AddText(XElement metadata, string name, string? text)
    {
        if (text is not null) metadata.Add(new XElement(Dc + name, Xhtml.Clean(text)));
    }

    private static XElement Meta(string property, string text, string? refines = null) =>
        new(Opf + "meta", new XAttribute("property", property), refines is null ? null : new XAttribute("refines", "#" + refines), text);

    private static XElement Item(string id, string path, string mediaType, string? properties) =>
        new(Opf + "item",
            new XAttribute("id", id),
            new XAttribute("href", path),
            new XAttribute("media-type", mediaType),
            properties is null ? null : new XAttribute("properties", properties));

    private static string? Date(BookPublicationDate? date) => date switch
    {
        null => null,
        { Month: null } => $"{date.Year:0000}",
        { Day: null } => $"{date.Year:0000}-{date.Month:00}",
        _ => $"{date.Year:0000}-{date.Month:00}-{date.Day:00}"
    };

    private static XDocument Navigation(EpubDraft draft, List<EpubDraftDocument> documents)
    {
        IReadOnlyList<EpubTocEntry> contents = draft.Contents.Count > 0
            ? draft.Contents
            : [new EpubTocEntry(draft.Metadata.Title ?? FallbackTitle, documents[0].Path, null, [])];
        var page = Xhtml.Page("Contents",
            new XElement(Xhtml.Name("nav"), new XAttribute(Xhtml.Ops + "type", "toc"), new XElement(Xhtml.Name("h1"), "Contents"), List(contents)));

        if (draft.Landmarks.Count > 0)
        {
            page.Root?.Element(Xhtml.Name("body"))?.Add(
                new XElement(Xhtml.Name("nav"),
                    new XAttribute(Xhtml.Ops + "type", "landmarks"),
                    new XAttribute("hidden", "hidden"),
                    new XElement(Xhtml.Name("ol"), draft.Landmarks.Select(landmark =>
                        new XElement(Xhtml.Name("li"),
                            new XElement(Xhtml.Name("a"),
                                new XAttribute(Xhtml.Ops + "type", landmark.Type),
                                new XAttribute("href", Href(landmark.Path, landmark.Fragment)),
                                landmark.Title ?? landmark.Type))))));
        }
        return page;
    }

    private static XElement List(IReadOnlyList<EpubTocEntry> entries) =>
        new(Xhtml.Name("ol"), entries.Select(entry =>
            new XElement(Xhtml.Name("li"),
                entry.Path is null
                    ? new XElement(Xhtml.Name("span"), entry.Title)
                    : new XElement(Xhtml.Name("a"), new XAttribute("href", Href(entry.Path, entry.Fragment)), entry.Title),
                entry.Children.Count == 0 ? null : List(entry.Children))));

    private static string Href(string path, string? fragment) => fragment is null ? path : $"{path}#{Uri.EscapeDataString(fragment)}";

    private static void Add(ZipArchive zip, string path, XDocument document)
    {
        using var content = new MemoryStream();
        var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), CheckCharacters = true, NewLineHandling = NewLineHandling.None };
        using (var writer = XmlWriter.Create(content, settings)) document.Save(writer);
        Add(zip, path, content.GetBuffer().AsSpan(0, (int)content.Length), CompressionLevel.Optimal);
    }

    private static void Add(ZipArchive zip, string path, ReadOnlySpan<byte> content, CompressionLevel level)
    {
        var entry = zip.CreateEntry(path, level);
        entry.LastWriteTime = FixedTime;
        using var stream = entry.Open();
        stream.Write(content);
    }
}
