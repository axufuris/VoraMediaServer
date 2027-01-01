using System.Text;
using System.Text.Json;
using Vora.Application.Books.Files;
using Vora.Application.Books.Reading;
using Vora.Application.Tests.Books.Files;
using Vora.Application.Tests.Books.Files.Epub;

namespace Vora.Application.Tests.Books.Reading;

public sealed class EbookTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vora-ebook-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Ebook Open(EpubBuilder builder)
    {
        var path = Path.Combine(_folder, Guid.NewGuid() + ".epub");
        File.WriteAllBytes(path, builder.Build());
        return Ebook.Open(path);
    }

    private string Page(string body, string head = "", string more = "")
    {
        var builder = new EpubBuilder
        {
            Manifest = """<item id="p" href="text/page.xhtml" media-type="application/xhtml+xml"/><item id="i" href="art/a%20b.jpg" media-type="image/jpeg"/><item id="c" href="main.css" media-type="text/css"/>""" + more
        };
        builder.Add("OPS/text/page.xhtml", $"<html xmlns='http://www.w3.org/1999/xhtml' xmlns:svg='http://www.w3.org/2000/svg' xmlns:xlink='http://www.w3.org/1999/xlink' xmlns:epub='http://www.idpf.org/2007/ops'><head><title>t</title>{head}</head><body>{body}</body></html>")
            .Add("OPS/art/a b.jpg", TestPictures.Jpeg()).Add("OPS/main.css", "p{}");
        var content = Open(builder).Read("OPS/text/page.xhtml", TestContext.Current.CancellationToken);
        content?.ContentType.Should().Be("application/xhtml+xml");
        return Encoding.UTF8.GetString(content?.Content ?? []);
    }

    [Theory]
    [InlineData("<script>evil()</script>")]
    [InlineData("<svg:svg><svg:script>evil()</svg:script></svg:svg>")]
    [InlineData("<script xmlns='http://www.w3.org/2000/svg' xlink:href='https://evil.example'/>")]
    [InlineData("<script xmlns=''>evil()</script>")]
    [InlineData("<p onclick='evil()' ONMOUSEOVER='evil()'>x</p>")]
    [InlineData("<svg:svg onload='evil()'><svg:animate attributeName='href' to='javascript:evil()'/><svg:set to='javascript:evil()'/></svg:svg>")]
    [InlineData("<a href='javascript:evil()'>x</a>")]
    [InlineData("<a href=' java&#10;script:evil()'>x</a>")]
    [InlineData("<svg:svg><svg:a xlink:href='javascript:evil()'><svg:text>x</svg:text></svg:a></svg:svg>")]
    [InlineData("<a href='data:text/html,evil'>x</a>")]
    [InlineData("<img src='data:image/svg+xml,evil' alt=''/>")]
    [InlineData("<iframe src='https://evil.example' srcdoc='evil()'/>")]
    [InlineData("<object data='evil.swf'/><embed src='evil.swf'/>")]
    [InlineData("<form action='https://evil.example'><input name='evil'/><button formaction='evil'>x</button></form>")]
    [InlineData("<img src='https://evil.example/a.png' srcset='https://evil.example/b.png 2x' alt=''/>")]
    [InlineData("<img src='//evil.example/a.png' alt=''/>")]
    [InlineData("<img src='\\\\evil.example\\a.png' alt=''/>")]
    [InlineData("<p style='background:url(https://evil.example)'>x</p>")]
    [InlineData("<svg:svg><svg:rect fill='url(https://evil.example#a)'/></svg:svg>")]
    [InlineData("<svg:svg><svg:use xlink:href='https://evil.example#a'/><svg:image href='https://evil.example'/></svg:svg>")]
    [InlineData("<math xmlns='http://www.w3.org/1998/Math/MathML' href='javascript:evil()'><mi href='https://evil.example'>x</mi></math>")]
    [InlineData("<a href='../../../../../api/evil'>x</a><img src='/api/evil' alt=''/>")]
    [InlineData("<video poster='https://evil.example' src='https://evil.example'/><audio><source src='https://evil.example'/></audio>")]
    [InlineData("<!-- evil --><?evil evil?>")]
    public void Removes_everything_dangerous_from_a_page(string body) => Page(body).ToLowerInvariant().Should().NotContain("evil");

    [Fact]
    public void Removes_dangerous_things_from_the_head() =>
        Page("x", """<base href="https://evil.example"/><meta http-equiv="refresh" content="0;url=https://evil.example"/><link rel="stylesheet" href="https://evil.example"/><link rel="prefetch" href="../evil"/><style>@import "https://evil.example";</style><script>evil()</script>""")
            .Should().NotContain("evil");

    [Fact]
    public void Cleans_a_page_that_is_not_well_formed() =>
        Page("<p>One<br><img src='../art/a b.jpg'><script>evil()</script><p onclick=evil()>Two").Should().Contain("One").And.Contain("Two").And.Contain("../art/a%20b.jpg").And.NotContain("evil");

    [Fact]
    public void Keeps_what_a_book_needs()
    {
        var page = Page(
            """<section epub:type="chapter" id="s" class="c" lang="fr"><h1>Un</h1><p style="text-indent: 1em" aria-label="l">a <a href="one.xhtml#x">link</a> <a href="#s">here</a> <a href="https://example.com/a?b=c">web</a></p><img src="../ART/a%20b.jpg" alt="pic"/><svg:svg viewBox="0 0 1 1"><svg:linearGradient id="g"/><svg:rect fill="url(#g)"/><svg:image xlink:href="../art/a%20b.jpg"/></svg:svg><p></p></section>""",
            """<link rel="stylesheet" type="text/css" href="../main.css"/><style>p { color: red }</style><meta name="viewport" content="width=800, height=1200"/>""");

        page.Should().ContainAll("epub:type=\"chapter\"", "id=\"s\"", "class=\"c\"", "lang=\"fr\"", "text-indent: 1em", "aria-label=\"l\"", "href=\"one.xhtml#x\"", "href=\"#s\"",
            "data-vora-link=\"https://example.com/a?b=c\"", "src=\"../art/a%20b.jpg\"", "alt=\"pic\"", "viewBox=\"0 0 1 1\"", "url(&quot;#g&quot;)", "href=\"../main.css\"", "p { color: red }",
            "width=800, height=1200", "<p></p>");
        page.Should().NotContain("href=\"https:");
    }

    [Fact]
    public void Cleans_drawings_and_styles_and_serves_only_what_the_book_lists()
    {
        var book = Open(new EpubBuilder
        {
            Manifest = """<item id="d" href="d.svg" media-type="image/svg+xml"/><item id="c" href="c.css" media-type="text/css"/><item id="f" href="fake.png" media-type="image/png"/><item id="j" href="x.js" media-type="text/javascript"/><item id="g" href="art.jpg" media-type="image/jpeg"/>"""
        }.Add("OPS/d.svg", "<svg xmlns='http://www.w3.org/2000/svg' onload='evil()'><script>evil()</script><foreignObject><iframe xmlns='http://www.w3.org/1999/xhtml' src='evil'/></foreignObject><path d='M0 0'/></svg>")
            .Add("OPS/c.css", "@charset \"utf-8\"; p{background:url(https://evil.example)} q{background:url(art.jpg)}")
            .Add("OPS/fake.png", "<html>evil</html>").Add("OPS/x.js", "evil()").Add("OPS/art.jpg", TestPictures.Jpeg()));

        Encoding.UTF8.GetString(book.Read("OPS/d.svg", TestContext.Current.CancellationToken)?.Content ?? []).Should().Contain("M0 0").And.NotContain("evil");
        Encoding.UTF8.GetString(book.Read("OPS/c.css", TestContext.Current.CancellationToken)?.Content ?? []).Should().Contain("url(\"art.jpg\")").And.NotContain("evil");
        book.Read("OPS/art.jpg", TestContext.Current.CancellationToken)?.ContentType.Should().Be("image/jpeg");
        foreach (var refused in new[] { "OPS/fake.png", "OPS/x.js", "OPS/book.opf", "META-INF/container.xml", "../book.opf", "OPS/../OPS/c.css", "" })
        {
            book.Read(refused, TestContext.Current.CancellationToken).Should().BeNull();
        }
    }

    [Fact]
    public void Describes_the_book_as_a_readium_manifest()
    {
        var book = Open(new EpubBuilder
        {
            SpineAttributes = """page-progression-direction="rtl" toc="ncx" """,
            Metadata = """<dc:title>The Paper Lighthouse</dc:title><dc:creator>Wanda Writer</dc:creator><dc:language>en</dc:language><meta property="rendition:layout">pre-paginated</meta>""",
            Manifest = """<item id="ncx" href="toc.ncx" media-type="application/x-dtbncx+xml"/><item id="g" href="my art.jpg" media-type="image/jpeg" properties="cover-image"/>"""
        }.Add("OPS/my art.jpg", TestPictures.Jpeg())
            .Add("OPS/toc.ncx", """<ncx><navMap><navPoint><navLabel><text>Part</text></navLabel><navPoint><navLabel><text>One</text></navLabel><content src="text/one.xhtml#a"/></navPoint></navPoint></navMap></ncx>"""));
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(book.Manifest));
        var root = json.RootElement;

        root.GetProperty("@context").GetString().Should().Be("https://readium.org/webpub-manifest/context.jsonld");
        var metadata = root.GetProperty("metadata");
        metadata.GetProperty("title").GetString().Should().Be("The Paper Lighthouse");
        metadata.GetProperty("author")[0].GetProperty("name").GetString().Should().Be("Wanda Writer");
        metadata.GetProperty("layout").GetString().Should().Be("fixed");
        metadata.GetProperty("readingProgression").GetString().Should().Be("rtl");
        metadata.TryGetProperty("publisher", out _).Should().BeFalse();
        var order = root.GetProperty("readingOrder");
        order.GetArrayLength().Should().Be(1);
        order[0].GetProperty("href").GetString().Should().Be("content/OPS/text/one.xhtml");
        order[0].GetProperty("type").GetString().Should().Be("application/xhtml+xml");
        root.GetProperty("resources").EnumerateArray().Select(link => link.GetProperty("href").GetString()).Should().BeEquivalentTo("content/OPS/text/two%20b.xhtml", "content/OPS/my%20art.jpg");
        root.GetProperty("toc")[0].GetProperty("children")[0].GetProperty("href").GetString().Should().Be("content/OPS/text/one.xhtml#a");
        root.GetProperty("toc")[0].GetProperty("href").GetString().Should().Be("content/OPS/text/one.xhtml#a");
        book.Positions.Total.Should().Be(1);
    }

    [Fact]
    public void Says_how_far_into_a_shared_file_each_chapter_starts()
    {
        var builder = new EpubBuilder
        {
            SpineAttributes = "toc=\"ncx\" ",
            Manifest = """<item id="ncx" href="toc.ncx" media-type="application/x-dtbncx+xml"/><item id="many" href="text/many.xhtml" media-type="application/xhtml+xml"/>"""
        };
        var page = EpubBuilder.Page($"<h2 id='a'>A</h2><p>{new string('x', 1000)}</p><p><a name=\"b&amp;c\"/>B</p><p>{new string('x', 1000)}</p>");
        builder.Add("OPS/text/many.xhtml", page).Add("OPS/toc.ncx", """
            <ncx><navMap><navPoint><navLabel><text>Part</text></navLabel><navPoint><navLabel><text>A</text></navLabel><content src="text/many.xhtml#a"/></navPoint></navPoint>
            <navPoint><navLabel><text>B</text></navLabel><content src="text/many.xhtml#b%26c"/></navPoint><navPoint><navLabel><text>Gone</text></navLabel><content src="text/many.xhtml#gone"/></navPoint></navMap></ncx>
            """);

        var toc = Open(builder).Manifest.Toc;

        toc[0].Properties!.Progression.Should().Be(toc[0].Children![0].Properties!.Progression).And.BeInRange(0.01, 0.2);
        toc[1].Properties!.Progression.Should().BeInRange(0.45, 0.6);
        toc[2].Properties.Should().BeNull();
    }

    [Fact]
    public void Counts_a_position_for_every_1024_bytes()
    {
        var builder = new EpubBuilder { Manifest = """<item id="long" href="long.xhtml" media-type="application/xhtml+xml"/>""" };
        builder.Add("OPS/long.xhtml", EpubBuilder.Page(new string('x', 3000)));
        builder.SpineAttributes = "><itemref idref=\"long\"/></spine><spine";
        var positions = Open(builder).Positions;

        positions.Total.Should().Be(4);
        positions.Positions.Select(position => position.Locations.Position).Should().Equal(1, 2, 3, 4);
        positions.Positions.Should().OnlyContain(position => position.Href == "content/OPS/long.xhtml");
        positions.Positions[2].Locations.Should().Be(new EbookLocations(3, 0.5, 0.5));
    }

    [Fact]
    public void Puts_the_narration_on_one_timeline()
    {
        var builder = new EpubBuilder
        {
            Manifest = """<item id="n" href="n.xhtml" media-type="application/xhtml+xml" media-overlay="s1"/><item id="m" href="m.xhtml" media-type="application/xhtml+xml" media-overlay="s2"/><item id="s1" href="smil/1.smil" media-type="application/smil+xml"/><item id="s2" href="smil/2.smil" media-type="application/smil+xml"/><item id="a1" href="a1.mp3" media-type="audio/mpeg"/><item id="a2" href="a2.mp3" media-type="audio/mpeg"/>""",
            SpineAttributes = "><itemref idref=\"n\"/><itemref idref=\"m\"/></spine><spine"
        };
        builder.Add("OPS/n.xhtml", EpubBuilder.Page("x")).Add("OPS/m.xhtml", EpubBuilder.Page("y")).Add("OPS/a1.mp3", "sound one").Add("OPS/a2.mp3", "sound two")
            .Add("OPS/smil/1.smil", """<smil xmlns="http://www.w3.org/ns/SMIL"><body><seq><par><text src="../n.xhtml#one"/><audio src="../a1.mp3" clipBegin="0:00:00.5" clipEnd="2.25s"/></par><par><text src="../n.xhtml#two"/><audio src="../a1.mp3" clipBegin="2250ms"/></par></seq><par><text src="../n.xhtml#bad"/><audio src="../a1.mp3" clipBegin="9s" clipEnd="3s"/></par></body></smil>""")
            .Add("OPS/smil/2.smil", """<smil><body><par><text src="../m.xhtml#one"/><audio src="../a2.mp3" clipBegin="1s" clipEnd="2s"/></par></body></smil>""");
        var book = Open(builder);

        book.NarrationAudio.Should().Equal("OPS/a1.mp3", "OPS/a2.mp3");
        var parts = book.Narration(new Dictionary<string, double> { ["OPS/a1.mp3"] = 10, ["OPS/a2.mp3"] = 5 });
        parts.Should().BeEquivalentTo(
        [
            new EbookNarrationPart("content/OPS/n.xhtml", "content/OPS/a1.mp3", [new("one", 0.5, 2.25), new("two", 2.25, 10)]),
            new EbookNarrationPart("content/OPS/m.xhtml", "content/OPS/a2.mp3", [new("one", 11, 12)])
        ], options => options.WithStrictOrdering());
        using var sound = new StreamReader(book.OpenNarrationAudio("OPS/a2.mp3"));
        sound.ReadToEnd().Should().Be("sound two");
        var missing = () => book.Narration(new Dictionary<string, double>());
        missing.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Has_no_narration_without_overlays() => Open(new EpubBuilder()).Narration(new Dictionary<string, double>()).Should().BeNull();

    [Theory]
    [InlineData("1:02:03.5", 3723.5)]
    [InlineData("02:03", 123d)]
    [InlineData("npt=4.5", 4.5)]
    [InlineData("2min", 120d)]
    [InlineData("1.5h", 5400d)]
    [InlineData("250ms", 0.25)]
    [InlineData("soon", null)]
    [InlineData("-3s", null)]
    public void Reads_clock_values(string clock, double? seconds) => NarrationReader.Seconds(clock).Should().Be(seconds);

    [Fact]
    public void Refuses_a_protected_book()
    {
        var open = () => Open(new EpubBuilder().Add("META-INF/encryption.xml", "<broken"));

        open.Should().Throw<BookFileException>().Which.Problem.Should().Be(BookFileProblem.Protected);
    }
}
