namespace Vora.Application.Tests.Books.Files.Epub;

internal sealed class EpubBuilder
{
    public const string Container =
        """<container xmlns="urn:oasis:names:tc:opendocument:xmlns:container"><rootfiles><rootfile full-path="OPS/book.opf" media-type="application/oebps-package+xml"/></rootfiles></container>""";

    public string Version { get; set; } = "3.0";
    public string Metadata { get; set; } =
        """<dc:identifier id="id">urn:uuid:11111111-2222-3333-4444-555555555555</dc:identifier><dc:title>The Paper Lighthouse</dc:title>""";
    public string Manifest { get; set; } = "";
    public string SpineAttributes { get; set; } = "";
    public string Guide { get; set; } = "";
    public List<(string Name, byte[] Content)> Files { get; } = [];

    public EpubBuilder Add(string name, string content) => Add(name, System.Text.Encoding.UTF8.GetBytes(content));

    public EpubBuilder Add(string name, byte[] content)
    {
        Files.Add((name, content));
        return this;
    }

    public byte[] Build()
    {
        var package = $"""
            <package xmlns="http://www.idpf.org/2007/opf" version="{Version}" unique-identifier="id">
            <metadata xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:opf="http://www.idpf.org/2007/opf">{Metadata}</metadata>
            <manifest><item id="one" href="text/one.xhtml" media-type="application/xhtml+xml"/><item id="two" href="text/two%20b.xhtml" media-type="application/xhtml+xml"/>{Manifest}</manifest>
            <spine {SpineAttributes}><itemref idref="one"/><itemref idref="two" linear="no"/><itemref idref="missing"/></spine>{Guide}
            </package>
            """;
        return TestZip.Of(
        [
            ("mimetype", "application/epub+zip"u8.ToArray()),
            ("META-INF/container.xml", System.Text.Encoding.UTF8.GetBytes(Container)),
            ("OPS/book.opf", System.Text.Encoding.UTF8.GetBytes(package)),
            ("OPS/text/one.xhtml", Page("One")),
            ("OPS/text/two b.xhtml", Page("Two")),
            .. Files
        ]);
    }

    public static byte[] Page(string body) =>
        System.Text.Encoding.UTF8.GetBytes($"""<html xmlns="http://www.w3.org/1999/xhtml"><head><title>x</title></head><body>{body}</body></html>""");
}
