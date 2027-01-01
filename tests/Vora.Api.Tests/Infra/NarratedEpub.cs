using System.IO.Compression;
using System.Text;

namespace Vora.Api.Tests.Infra;

internal static class NarratedEpub
{
    private const string Sound = " media-overlay=\"s\"";
    private const string Package = """<package xmlns="http://www.idpf.org/2007/opf" version="3.0"><metadata xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:title>Lamps</dc:title></metadata><manifest><item id="p" href="p.xhtml" media-type="application/xhtml+xml" media-overlay="s"/><item id="s" href="p.smil" media-type="application/smil+xml"/><item id="a" href="a.mp3" media-type="audio/mpeg"/></manifest><spine><itemref idref="p"/></spine></package>""";

    public static byte[] Build(bool withSound = true)
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "mimetype", "application/epub+zip");
            Add(zip, "META-INF/container.xml", """<container xmlns="urn:oasis:names:tc:opendocument:xmlns:container" version="1.0"><rootfiles><rootfile full-path="book.opf" media-type="application/oebps-package+xml"/></rootfiles></container>""");
            Add(zip, "book.opf", Package.Replace(Sound, withSound ? Sound : ""));
            Add(zip, "p.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><head><title>x</title></head><body><p id="s1">One.</p></body></html>""");
            Add(zip, "p.smil", """<smil xmlns="http://www.w3.org/ns/SMIL"><body><par><text src="p.xhtml#s1"/><audio src="a.mp3" clipBegin="1s" clipEnd="2s"/></par></body></smil>""");
            Add(zip, "a.mp3", "sound");
        }
        return bytes.ToArray();
    }

    private static void Add(ZipArchive zip, string name, string content)
    {
        using var entry = zip.CreateEntry(name).Open();
        entry.Write(Encoding.UTF8.GetBytes(content));
    }
}
