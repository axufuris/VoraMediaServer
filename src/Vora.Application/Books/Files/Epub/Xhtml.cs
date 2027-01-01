using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Vora.Application.Books.Files.Epub;

internal static class Xhtml
{
    public static readonly XNamespace Html = "http://www.w3.org/1999/xhtml";
    public static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    public static readonly XNamespace MathMl = "http://www.w3.org/1998/Math/MathML";
    public static readonly XNamespace Ops = "http://www.idpf.org/2007/ops";
    public static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";

    public static XName Name(string name) => Html + name;

    public static XDocument Page(string title, params object[] body) =>
        new(new XDocumentType("html", null, null, null),
            new XElement(Name("html"),
                new XAttribute(XNamespace.Xmlns + "epub", Ops),
                new XElement(Name("head"),
                    new XElement(Name("meta"), new XAttribute("charset", "utf-8")),
                    new XElement(Name("title"), title)),
                new XElement(Name("body"), body)));

    public static string Clean(string text)
    {
        var start = 0;
        while (start < text.Length && IsAllowed(text, ref start)) start++;
        if (start >= text.Length) return text;

        var clean = new StringBuilder(text, 0, start, text.Length);
        for (var index = start; index < text.Length; index++)
        {
            var from = index;
            if (IsAllowed(text, ref index)) clean.Append(text, from, index - from + 1);
        }
        return clean.ToString();
    }

    private static bool IsAllowed(string text, ref int index)
    {
        if (XmlConvert.IsXmlChar(text[index])) return true;
        if (index + 1 >= text.Length || !XmlConvert.IsXmlSurrogatePair(text[index + 1], text[index])) return false;
        index++;
        return true;
    }
}
