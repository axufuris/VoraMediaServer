using System.Security.Cryptography;
using System.Text;
using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Epub;

namespace Vora.Application.Tests.Books.Files.Epub;

public class EpubFileTests
{
    private const string Uuid = "urn:uuid:11111111-2222-3333-4444-555555555555";
    private static readonly byte[] Font = [0, 1, 0, 0, .. Enumerable.Range(0, 3000).Select(number => (byte)number)];

    private static EpubFile Open(EpubBuilder builder) => EpubFile.Open(new MemoryStream(builder.Build()));

    private static string Encryption(params (string Algorithm, string Uri)[] items) =>
        $"""<encryption xmlns="urn:oasis:names:tc:opendocument:xmlns:container" xmlns:enc="http://www.w3.org/2001/04/xmlenc#">{string.Concat(items.Select(item =>
            $"""<enc:EncryptedData><enc:EncryptionMethod Algorithm="{item.Algorithm}"/><enc:CipherData><enc:CipherReference URI="{item.Uri}"/></enc:CipherData></enc:EncryptedData>"""))}</encryption>""";

    private static byte[] Scramble(byte[] font, byte[] key, int length) =>
        font.Select((value, index) => index < length ? (byte)(value ^ key[index % key.Length]) : value).ToArray();

    [Fact]
    public void Reads_the_spine_and_the_navigation_page()
    {
        using var epub = Open(new EpubBuilder
        {
            Manifest = """<item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>""",
            SpineAttributes = """page-progression-direction="rtl" """
        }.Add("OPS/nav.xhtml", EpubBuilder.Page("""
            <nav xmlns:epub="http://www.idpf.org/2007/ops" epub:type="landmarks"><ol><li><a epub:type="bodymatter" href="text/one.xhtml">Start</a></li></ol></nav>
            <nav xmlns:epub="http://www.idpf.org/2007/ops" epub:type="toc"><ol>
            <li><a href="text/one.xhtml#top">Chapter <i>One</i></a><ol><li><a href="text/two%20b.xhtml">Inside</a></li></ol></li>
            <li><a href="text/gone.xhtml">Gone</a></li></ol></nav>
            """)));

        epub.Protection.Should().Be(BookProtection.None);
        epub.Book.Spine.Select(item => (item.Resource.Path, item.IsLinear)).Should().Equal(("OPS/text/one.xhtml", true), ("OPS/text/two b.xhtml", false));
        epub.Book.PageProgression.Should().Be(EpubPageProgression.RightToLeft);
        var chapter = epub.Book.Contents.Should().ContainSingle().Subject;
        (chapter.Title, chapter.Path, chapter.Fragment).Should().Be(("Chapter One", "OPS/text/one.xhtml", "top"));
        chapter.Children.Should().ContainSingle().Which.Path.Should().Be("OPS/text/two b.xhtml");
        epub.Book.Landmarks.Should().Equal(new EpubLandmark("bodymatter", "Start", "OPS/text/one.xhtml", null));
        Encoding.UTF8.GetString(epub.ReadResource("OPS/text/one.xhtml")).Should().Contain("One");
    }

    [Fact]
    public void Reads_an_epub_2_contents_file_cover_and_guide()
    {
        using var epub = Open(new EpubBuilder
        {
            Version = "2.0",
            Metadata = """<dc:title>The Paper Lighthouse</dc:title><meta name="cover" content="pic"/>""",
            Manifest = """<item id="ncx" href="toc.ncx" media-type="application/x-dtbncx+xml"/><item id="pic" href="art.jpg" media-type="image/jpeg"/>""",
            SpineAttributes = """toc="ncx" """,
            Guide = """<guide><reference type="text" title="Begin" href="text/two%20b.xhtml#x"/></guide>"""
        }.Add("OPS/art.jpg", TestPictures.Jpeg(30, 40)).Add("OPS/toc.ncx", """
            <!DOCTYPE ncx PUBLIC "-//NISO//DTD ncx 2005-1//EN" "http://www.daisy.org/z3986/2005/ncx-2005-1.dtd">
            <ncx xmlns="http://www.daisy.org/z3986/2005/ncx/"><navMap><navPoint><navLabel><text>First</text></navLabel><content src="text/one.xhtml"/>
            <navPoint><navLabel><text>Second</text></navLabel><content src="text/two%20b.xhtml#s"/></navPoint></navPoint></navMap></ncx>
            """));

        epub.Book.Contents.Should().ContainSingle().Which.Children.Should().ContainSingle().Which.Fragment.Should().Be("s");
        epub.Book.Landmarks.Should().Equal(new EpubLandmark("text", "Begin", "OPS/text/two b.xhtml", "x"));
        epub.Book.CoverPath.Should().Be("OPS/art.jpg");
        epub.ReadCover()?.Width.Should().Be(30);
    }

    [Fact]
    public void Prefers_the_marked_cover_and_survives_a_broken_one()
    {
        using var epub = Open(new EpubBuilder
        {
            Manifest = """<item id="a" href="cover.jpg" media-type="image/jpeg"/><item id="b" href="front.jpg" media-type="image/jpeg" properties="cover-image"/>"""
        }.Add("OPS/cover.jpg", TestPictures.Jpeg()).Add("OPS/front.jpg", "not a picture"));

        epub.Book.CoverPath.Should().Be("OPS/front.jpg");
        epub.ReadCover().Should().BeNull();
    }

    [Fact]
    public void Restores_fonts_obfuscated_the_idpf_way_without_calling_the_book_protected()
    {
        var key = SHA1.HashData(Encoding.UTF8.GetBytes(Uuid));
        using var epub = Open(new EpubBuilder().Add("OPS/a.otf", Scramble(Font, key, 1040))
            .Add("META-INF/encryption.xml", Encryption(("http://www.idpf.org/2008/embedding", "OPS/a.otf"))));

        epub.Protection.Should().Be(BookProtection.None);
        epub.ReadResource("OPS/a.otf").Should().Equal(Font);
        using var stream = epub.OpenResource("ops/A.otf");
        stream.Length.Should().Be(Font.Length);
    }

    [Fact]
    public void Restores_fonts_obfuscated_the_adobe_way()
    {
        var key = Convert.FromHexString("11111111222233334444555555555555");
        using var epub = Open(new EpubBuilder().Add("OPS/a.ttf", Scramble(Font, key, 1024))
            .Add("META-INF/encryption.xml", Encryption(("http://ns.adobe.com/pdf/enc#RC", "OPS/a.ttf"))));

        epub.Protection.Should().Be(BookProtection.None);
        epub.ReadResource("OPS/a.ttf").Should().Equal(Font);
    }

    [Theory]
    [InlineData("META-INF/license.lcpl", "{}", BookProtection.ReadiumLcp)]
    [InlineData("META-INF/sinf.xml", "<sinf/>", BookProtection.AppleFairPlay)]
    [InlineData("META-INF/rights.xml", "<rights xmlns='http://ns.adobe.com/adept'/>", BookProtection.AdobeAdept)]
    [InlineData("META-INF/other.xml", "<x/>", BookProtection.Unknown)]
    public void Names_the_protection_and_refuses_to_read_the_pages(string file, string content, BookProtection expected)
    {
        using var epub = Open(new EpubBuilder().Add(file, content).Add("META-INF/encryption.xml", Encryption(
            ("http://www.idpf.org/2008/embedding", "OPS/a.otf"),
            ("http://www.w3.org/2001/04/xmlenc#aes128-cbc", "OPS/text/one.xhtml"))));

        epub.Protection.Should().Be(expected);
        epub.Book.Metadata.Title.Should().Be("The Paper Lighthouse");
        epub.ReadCover().Should().BeNull();
        var read = () => epub.ReadResource("OPS/text/one.xhtml");
        read.Should().Throw<BookFileException>().Which.Problem.Should().Be(BookFileProblem.Protected);
    }

    [Fact]
    public void A_rights_file_alone_is_not_protection()
    {
        using var epub = Open(new EpubBuilder().Add("META-INF/rights.xml", "<rights xmlns='http://ns.adobe.com/adept'/>"));

        epub.Protection.Should().Be(BookProtection.None);
    }

    [Fact]
    public void Treats_an_unreadable_encryption_file_as_protection()
    {
        using var epub = Open(new EpubBuilder().Add("META-INF/encryption.xml", "<broken"));

        epub.Protection.Should().Be(BookProtection.Unknown);
    }

    [Fact]
    public void Refuses_archives_that_are_not_books()
    {
        var noPackage = () => EpubFile.Open(new MemoryStream(TestZip.Of(("a.txt", "a"))));
        var noChapters = () => EpubFile.Open(new MemoryStream(TestZip.Of(("a.opf", "<package><manifest/><spine/></package>"))));

        noPackage.Should().Throw<BookFileException>().Which.Problem.Should().Be(BookFileProblem.NotABook);
        noChapters.Should().Throw<BookFileException>().Which.Problem.Should().Be(BookFileProblem.Damaged);
    }

    [Fact]
    public void A_damaged_file_only_ever_fails_as_a_damaged_book()
    {
        var book = new EpubBuilder { Manifest = """<item id="a" href="cover.jpg" media-type="image/jpeg" properties="cover-image"/>""" }
            .Add("OPS/cover.jpg", TestPictures.Jpeg(8, 8)).Build();

        foreach (var damaged in DamagedFiles.Of(book, 1500))
        {
            try
            {
                using var epub = EpubFile.Open(new MemoryStream(damaged));
                epub.ReadCover();
                foreach (var resource in epub.Book.Resources) epub.ReadResource(resource.Path);
            }
            catch (BookFileException)
            {
            }
        }
    }

    [Theory]
    [InlineData("OPS/text", "../a%20b.jpg#x", "OPS/a b.jpg")]
    [InlineData("OPS", "/root.css", "root.css")]
    [InlineData("OPS", "../../out.css", null)]
    [InlineData("OPS", "https://example.com/a.css", null)]
    [InlineData("OPS", "#top", null)]
    public void Resolves_paths_inside_the_book_only(string folder, string href, string? expected) =>
        EpubPath.Resolve(folder, href).Should().Be(expected);
}
