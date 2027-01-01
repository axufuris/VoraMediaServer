using System.Collections.Frozen;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Epub;

namespace Vora.Application.Books.Reading;

internal sealed class PageCleaner
{
    public const string WebLinkAttribute = "data-vora-link";

    private static readonly FrozenSet<string> HtmlElements = Names(
        "html head title body style link meta a abbr address article aside audio b bdi bdo big blockquote br caption center cite code col colgroup data dd del details dfn div dl dt em figcaption figure font footer "
        + "h1 h2 h3 h4 h5 h6 header hgroup hr i img ins kbd li main mark nav ol p pre q rb rp rt rtc ruby s samp section small source span strike strong sub summary sup table tbody td tfoot th thead time tr tt u ul var video wbr");
    private static readonly FrozenSet<string> SvgElements = Names(
        "svg g defs symbol use path rect circle ellipse line polyline polygon text tspan textPath image a linearGradient radialGradient stop clipPath mask pattern marker filter title desc style switch foreignObject "
        + "feBlend feColorMatrix feComponentTransfer feComposite feConvolveMatrix feDiffuseLighting feDisplacementMap feDistantLight feDropShadow feFlood feFuncA feFuncB feFuncG feFuncR feGaussianBlur feImage "
        + "feMerge feMergeNode feMorphology feOffset fePointLight feSpecularLighting feSpotLight feTile feTurbulence");
    private static readonly FrozenSet<string> MathElements = Names(
        "math maligngroup malignmark menclose merror mfenced mfrac mi mlabeledtr mlongdiv mmultiscripts mn mo mover mpadded mphantom mprescripts mroot mrow ms mscarries mscarry msgroup msline mspace msqrt msrow "
        + "mstack mstyle msub msubsup msup mtable mtd mtext mtr munder munderover none semantics");
    private static readonly FrozenSet<string> DroppedWithContents = Names(
        "script iframe frame frameset template input button textarea select option optgroup datalist keygen embed param base animate animateColor animateMotion animateTransform set mpath discard handler listener annotation annotation-xml case");
    private static readonly FrozenSet<string> HtmlAttributes = Names(
        "id class style title lang dir role hidden href src alt width height colspan rowspan headers scope span abbr align valign char charoff border cellpadding cellspacing frame rules summary nowrap bgcolor color face size "
        + "start type value reversed compact noshade clear hspace vspace datetime rel media name content controls poster loop muted open text link vlink alink");
    private static readonly FrozenSet<string> Void = Names("area br col hr img link meta source wbr");
    private static readonly FrozenSet<string> HeadElements = Names("title style link meta");

    private readonly EbookAddresses _addresses;
    private readonly string _path;

    private PageCleaner(EbookAddresses addresses, string path)
    {
        _addresses = addresses;
        _path = path;
    }

    public static byte[] CleanPage(byte[] content, string path, EbookAddresses addresses, CancellationToken cancellationToken) =>
        WritePage(ReadPage(content, path, addresses, cancellationToken));

    public static byte[] WritePage(XElement page) => Write(new XDocument(new XDocumentType("html", null, null, null), page));

    public static XElement ReadPage(byte[] content, string path, EbookAddresses addresses, CancellationToken cancellationToken)
    {
        var html = Parse(content, path, cancellationToken);
        var cleaner = new PageCleaner(addresses, path);
        var source = html.DescendantsAndSelf().Where(element => element.Name.LocalName is "head" or "body" && IsHtml(element)).ToList();
        var head = new XElement(Xhtml.Name("head"), new XElement(Xhtml.Name("meta"), new XAttribute("charset", "utf-8")));
        foreach (var child in source.Where(element => element.Name.LocalName == "head").Elements().Where(child => IsHtml(child) && HeadElements.Contains(child.Name.LocalName)))
        {
            head.Add(cleaner.Clean(child));
        }
        if (!head.Elements().Any(element => element.Name.LocalName == "title")) head.Add(new XElement(Xhtml.Name("title"), "\u00A0"));

        var body = source.FirstOrDefault(element => element.Name.LocalName == "body");
        var cleanBody = new XElement(Xhtml.Name("body"));
        if (body is not null)
        {
            cleaner.CopyAttributes(body, cleanBody);
            cleanBody.Add(body.Nodes().SelectMany(cleaner.Clean));
        }
        else if (html.Name.LocalName != "html")
        {
            cleanBody.Add(cleaner.Clean(html));
        }

        var root = new XElement(Xhtml.Name("html"), new XAttribute(XNamespace.Xmlns + "epub", Xhtml.Ops), head, cleanBody);
        cleaner.CopyAttributes(html, root);
        foreach (var element in root.Descendants().Where(element => element.IsEmpty && IsHtml(element) && !Void.Contains(element.Name.LocalName))) element.Add(new XText(""));
        return root;
    }

    public static byte[] CleanDrawing(byte[] content, string path, EbookAddresses addresses)
    {
        var root = BookXml.Load(content, BookArchiveLimits.Default, path).Root;
        if (root is null || root.Name.LocalName != "svg") throw NotReadable(path);
        foreach (var element in root.DescendantsAndSelf().Where(element => element.Name.Namespace == XNamespace.None).ToList()) element.Name = Xhtml.Svg + element.Name.LocalName;
        var clean = new PageCleaner(addresses, path).Clean(root).OfType<XElement>().FirstOrDefault() ?? throw NotReadable(path);
        return Write(new XDocument(clean));
    }

    public string? ResolveInStyle(string address) =>
        EbookAddresses.IsInlinePicture(address) || EbookAddresses.IsInlineFont(address)
            ? address.Trim()
            : _addresses.Local(_path, address, kind => kind is EbookKind.Style or EbookKind.Picture or EbookKind.Drawing or EbookKind.Font);

    public static string CleanStyle(string css, string path, EbookAddresses addresses) =>
        StyleCleaner.Clean(css, new PageCleaner(addresses, path).ResolveInStyle);

    private static BookFileException NotReadable(string path) => new(BookFileProblem.Damaged, $"{path} isn't a drawing.");

    private static XElement Parse(byte[] content, string path, CancellationToken cancellationToken)
    {
        XElement? root;
        try
        {
            root = BookXml.Load(content, BookArchiveLimits.Default, path).Root;
        }
        catch (BookFileException ex) when (ex.Problem == BookFileProblem.Damaged)
        {
            var pages = MarkupReader.ReadPages(BookXml.Decode(content), cancellationToken);
            root = pages.Count == 0 ? null : pages[0].Root;
            var body = root?.Element(Xhtml.Name("body"));
            foreach (var page in pages.Skip(1)) body?.Add(page.Root?.Element(Xhtml.Name("body"))?.Nodes());
        }
        root ??= new XElement(Xhtml.Name("html"));
        foreach (var element in root.DescendantsAndSelf().Where(element => element.Name.Namespace == XNamespace.None).ToList()) element.Name = Xhtml.Name(element.Name.LocalName.ToLowerInvariant());
        return root;
    }

    private IEnumerable<XNode> Clean(XNode node)
    {
        if (node is XText text) return [new XText(text.Value)];
        if (node is not XElement element) return [];

        var name = element.Name.LocalName;
        if (DroppedWithContents.Contains(name)) return [];
        var allowed = element.Name.Namespace == Xhtml.Html ? HtmlElements
            : element.Name.Namespace == Xhtml.Svg ? SvgElements
            : element.Name.Namespace == Xhtml.MathMl ? MathElements
            : FrozenSet<string>.Empty;
        if (!allowed.Contains(name) || IsHtml(element) && name is "html" or "head" or "body") return element.Nodes().SelectMany(Clean);

        var clean = new XElement(element.Name);
        if (name == "style")
        {
            if (element.Attr("type") is { Length: > 0 } type && !type.Trim().Equals("text/css", StringComparison.OrdinalIgnoreCase)) return [];
            CopyAttributes(element, clean);
            clean.Add(new XText(StyleCleaner.Clean(element.Value.Replace("<!--", "").Replace("-->", ""), ResolveInStyle)));
            return [clean];
        }
        if (IsHtml(element) && name == "meta")
        {
            return element.Attr("name") == "viewport" && element.Attr("content") is { } size
                ? [new XElement(element.Name, new XAttribute("name", "viewport"), new XAttribute("content", size))]
                : [];
        }

        CopyAttributes(element, clean);
        if (IsHtml(element) && name == "link")
        {
            var isStyle = element.Attr("rel")?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Contains("stylesheet", StringComparer.OrdinalIgnoreCase) == true;
            return isStyle && clean.Attribute("href") is not null ? [clean] : [];
        }
        clean.Add(element.Nodes().SelectMany(Clean));
        return [clean];
    }

    private void CopyAttributes(XElement from, XElement to)
    {
        foreach (var attribute in from.Attributes())
        {
            if (attribute.IsNamespaceDeclaration) continue;
            var name = attribute.Name.LocalName;
            if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase)) continue;
            if (name is "href" or "src" or "poster")
            {
                if (attribute.Name.Namespace == XNamespace.None || attribute.Name.Namespace == Xhtml.XLink) CopyAddress(attribute, from, to);
                continue;
            }

            if (!IsAllowed(attribute, from)) continue;
            var value = attribute.Value;
            if (name == "style" || value.Contains('(') || value.Contains('\\')) value = StyleCleaner.Clean(value, ResolveInStyle);
            to.SetAttributeValue(attribute.Name, value);
        }
    }

    private static bool IsAllowed(XAttribute attribute, XElement element)
    {
        var name = attribute.Name.LocalName;
        if (attribute.Name.Namespace == XNamespace.Xml) return name is "lang" or "space";
        if (attribute.Name.Namespace == Xhtml.Ops) return name == "type";
        if (attribute.Name.Namespace != XNamespace.None) return false;
        if (name.StartsWith("aria-", StringComparison.OrdinalIgnoreCase)) return true;
        if (IsHtml(element)) return HtmlAttributes.Contains(name);
        return !name.StartsWith("data-", StringComparison.OrdinalIgnoreCase)
            && name.ToLowerInvariant() is not ("action" or "formaction" or "actiontype" or "definitionurl" or "altimg" or "cdgroup" or "encoding" or "ping" or "target" or "base" or "autofocus" or "tabindex" or "srcdoc" or "srcset");
    }

    private void CopyAddress(XAttribute attribute, XElement from, XElement to)
    {
        var name = from.Name.LocalName;
        var isHref = attribute.Name.LocalName == "href";
        var isWebLink = isHref && name == "a";
        if (isWebLink && EbookAddresses.WebAddress(attribute.Value) is { } web)
        {
            to.SetAttributeValue(WebLinkAttribute, web);
            return;
        }

        var address = (isHref, name) switch
        {
            (true, "a") => _addresses.Local(_path, attribute.Value, kind => kind == EbookKind.Page),
            (true, "link") when IsHtml(from) => _addresses.Local(_path, attribute.Value, kind => kind == EbookKind.Style),
            (true, "image" or "feImage" or "use") => Picture(attribute.Value),
            (true, "linearGradient" or "radialGradient" or "pattern" or "filter" or "textPath") when attribute.Value.Trim().StartsWith('#') => _addresses.Local(_path, attribute.Value, _ => false),
            (false, "img") => Picture(attribute.Value),
            (false, "audio" or "video" or "source") => _addresses.Local(_path, attribute.Value,
                kind => attribute.Name.LocalName == "poster" ? kind == EbookKind.Picture : kind is EbookKind.Sound or EbookKind.Film),
            _ => null
        };
        if (address is not null) to.SetAttributeValue(attribute.Name, address);
    }

    private string? Picture(string address) =>
        EbookAddresses.IsInlinePicture(address) ? address.Trim() : _addresses.Local(_path, address, kind => kind is EbookKind.Picture or EbookKind.Drawing);

    private static bool IsHtml(XElement element) => element.Name.Namespace == Xhtml.Html;

    private static byte[] Write(XDocument document)
    {
        using var content = new MemoryStream();
        var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.None };
        using (var writer = XmlWriter.Create(content, settings)) document.Save(writer);
        return content.ToArray();
    }

    private static FrozenSet<string> Names(string names) => names.Split(' ').ToFrozenSet(StringComparer.Ordinal);
}
