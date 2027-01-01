using System.Xml.Linq;

namespace Vora.Application.Books.Files;

internal static class XmlNames
{
    public static bool IsNamed(this XElement element, string name) =>
        element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase);

    public static IEnumerable<XElement> ElementsNamed(this XContainer container, string name) =>
        container.Elements().Where(element => element.IsNamed(name));

    public static IEnumerable<XElement> DescendantsNamed(this XContainer container, string name) =>
        container.Descendants().Where(element => element.IsNamed(name));

    public static string? Attr(this XElement element, string name) =>
        element.Attributes().FirstOrDefault(attribute =>
            !attribute.IsNamespaceDeclaration && attribute.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;

    public static string? Text(this XElement element)
    {
        var text = string.Join(' ', element.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length == 0 ? null : text;
    }
}
