using System.Xml.Linq;
using Vora.Application.Books.Files.Epub;

namespace Vora.Application.Books.Files.Kindle;

internal static class KindlePages
{
    private static readonly string[] OpenSchemes = ["http:", "https:", "mailto:"];

    public static void Finish(XDocument page, string title, IEnumerable<string> stylesheets, (int Width, int Height)? viewport)
    {
        if (page.Root is not { } html) return;
        foreach (var node in page.DescendantNodes().Where(node => node is XComment or XProcessingInstruction).ToList()) node.Remove();
        foreach (var element in html.DescendantsAndSelf().Where(element => element.Name.Namespace == XNamespace.None)) element.Name = Xhtml.Name(element.Name.LocalName);

        var head = html.Element(Xhtml.Name("head"));
        if (head is null)
        {
            head = new XElement(Xhtml.Name("head"));
            html.AddFirst(head);
        }
        if (html.Element(Xhtml.Name("body")) is null) html.Add(new XElement(Xhtml.Name("body")));

        html.DescendantsNamed("script").ToList().ForEach(script => script.Remove());
        head.Elements().Where(element => element.IsNamed("base") || element.IsNamed("meta") && element.Attr("name") is null).ToList().ForEach(element => element.Remove());
        head.AddFirst(new XElement(Xhtml.Name("meta"), new XAttribute("charset", "utf-8")));
        if (head.ElementsNamed("title").FirstOrDefault()?.Text() is null)
        {
            head.ElementsNamed("title").ToList().ForEach(element => element.Remove());
            head.Add(new XElement(Xhtml.Name("title"), title));
        }
        head.ElementsNamed("link").Where(link => link.Attr("href")?.StartsWith("../", StringComparison.Ordinal) != true).ToList().ForEach(link => link.Remove());
        foreach (var stylesheet in stylesheets)
        {
            head.Add(new XElement(Xhtml.Name("link"), new XAttribute("rel", "stylesheet"), new XAttribute("type", "text/css"), new XAttribute("href", "../" + stylesheet)));
        }
        if (viewport is { } size && !head.ElementsNamed("meta").Any(meta => meta.Attr("name") == "viewport"))
        {
            head.Add(new XElement(Xhtml.Name("meta"), new XAttribute("name", "viewport"), new XAttribute("content", $"width={size.Width}, height={size.Height}")));
        }

        foreach (var element in html.DescendantsAndSelf()) CleanAttributes(element);
        foreach (var picture in html.DescendantsNamed("img").ToList())
        {
            var source = picture.Attr("src");
            if (source is null || EpubPath.IsRemote(source)) picture.Remove();
            else if (picture.Attribute("alt") is null) picture.SetAttributeValue("alt", "");
        }
        RemoveRepeatedIds(html);

        page.DocumentType?.Remove();
        page.AddFirst(new XDocumentType("html", null, null, null));
    }

    private static void CleanAttributes(XElement element)
    {
        foreach (var attribute in element.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration).ToList())
        {
            var name = attribute.Name.LocalName;
            var isLink = name is "href" or "src";
            if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("data-Amzn", StringComparison.OrdinalIgnoreCase)
                || isLink && EpubPath.IsRemote(attribute.Value.Trim()) && !OpenSchemes.Any(scheme => attribute.Value.Trim().StartsWith(scheme, StringComparison.OrdinalIgnoreCase)))
            {
                attribute.Remove();
            }
        }
    }

    private static void RemoveRepeatedIds(XElement html)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in html.DescendantsAndSelf())
        {
            if (element.Attribute("id") is { } id && !ids.Add(id.Value)) id.Remove();
        }
    }
}
