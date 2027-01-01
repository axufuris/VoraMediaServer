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

    public static EpubBuilder Narrated(byte[] soundOne, byte[] soundTwo)
    {
        var builder = new EpubBuilder
        {
            Manifest = """<item id="n" href="n.xhtml" media-type="application/xhtml+xml" media-overlay="s1"/><item id="m" href="m.xhtml" media-type="application/xhtml+xml" media-overlay="s2"/><item id="s1" href="smil/1.smil" media-type="application/smil+xml"/><item id="s2" href="smil/2.smil" media-type="application/smil+xml"/><item id="a1" href="a1.mp3" media-type="audio/mpeg"/><item id="a2" href="a2.mp3" media-type="audio/mpeg"/>""",
            SpineAttributes = "><itemref idref=\"n\"/><itemref idref=\"m\"/></spine><spine"
        };
        builder.Add("OPS/n.xhtml", Page("x")).Add("OPS/m.xhtml", Page("y")).Add("OPS/a1.mp3", soundOne).Add("OPS/a2.mp3", soundTwo)
            .Add("OPS/smil/1.smil", """<smil xmlns="http://www.w3.org/ns/SMIL"><body><seq><par><text src="../n.xhtml#one"/><audio src="../a1.mp3" clipBegin="0:00:00.5" clipEnd="2.25s"/></par><par><text src="../n.xhtml#two"/><audio src="../a1.mp3" clipBegin="2250ms"/></par></seq><par><text src="../n.xhtml#bad"/><audio src="../a1.mp3" clipBegin="9s" clipEnd="3s"/></par></body></smil>""")
            .Add("OPS/smil/2.smil", """<smil><body><par><text src="../m.xhtml#one"/><audio src="../a2.mp3" clipBegin="1s" clipEnd="2s"/></par></body></smil>""");
        return builder;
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
