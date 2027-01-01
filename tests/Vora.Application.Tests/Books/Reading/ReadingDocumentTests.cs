using System.Text;
using System.Text.Json;
using Vora.Application.Books.Reading;
using Vora.Application.Books.Reading.Documents;
using Vora.Application.Tests.Books.Files;
using Vora.Application.Tests.Books.Files.Epub;

namespace Vora.Application.Tests.Books.Reading;

public sealed class ReadingDocumentTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vora-reading-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private ReadingDocument Read(string body, string css = "", string html = "", string path = "OPS/text/page.xhtml")
    {
        var builder = new EpubBuilder
        {
            Manifest = """<item id="p" href="text/page.xhtml" media-type="application/xhtml+xml"/><item id="i" href="art/a%20b.jpg" media-type="image/jpeg"/><item id="c" href="main.css" media-type="text/css"/><item id="d" href="d.svg" media-type="image/svg+xml"/>"""
        };
        builder.Add("OPS/text/page.xhtml", $"<html xmlns='http://www.w3.org/1999/xhtml' xmlns:svg='http://www.w3.org/2000/svg' xmlns:xlink='http://www.w3.org/1999/xlink' xmlns:epub='http://www.idpf.org/2007/ops' {html}><head><title>t</title><link rel='stylesheet' href='../main.css'/></head><body>{body}</body></html>")
            .Add("OPS/art/a b.jpg", TestPictures.Jpeg(60, 90)).Add("OPS/main.css", css).Add("OPS/d.svg", "<svg xmlns='http://www.w3.org/2000/svg'/>");
        var file = Path.Combine(_folder, Guid.NewGuid() + ".epub");
        File.WriteAllBytes(file, builder.Build());
        return Ebook.Open(file).ReadDocument(path, TestContext.Current.CancellationToken) ?? throw new InvalidOperationException("No document.");
    }

    private static string Text(IEnumerable<ReadingSentence>? sentences) => string.Concat((sentences ?? []).SelectMany(sentence => sentence.Runs).Select(run => run.Text));

    private static string Text(ReadingBlock block) => Text(block.Sentences);

    private static IEnumerable<ReadingRun> Runs(ReadingDocument document) => document.Blocks.SelectMany(block => block.Sentences ?? []).SelectMany(sentence => sentence.Runs);

    [Fact]
    public void Reads_headings_and_paragraphs_in_order_with_numbered_sentences()
    {
        var document = Read("<h2><a id='c'/>One.<br/>\n Two</h2>\n<div><p>\nIt was late,\n  very late. “Is it?” she asked. Yes!\n</p>loose <b>words</b><p> </p></div>", html: "lang='en'");

        document.Href.Should().Be("content/OPS/text/page.xhtml");
        document.Language.Should().Be("en");
        document.Blocks.Select(block => (block.Kind, block.Level, Text(block))).Should().Equal(
            (ReadingBlockKind.Heading, 2, "One.\nTwo"),
            (ReadingBlockKind.Paragraph, 0, "It was late, very late. “Is it?” she asked. Yes!"),
            (ReadingBlockKind.Paragraph, 0, "loose words"));
        document.Blocks.SelectMany(block => block.Sentences!).Select(sentence => sentence.Id).Should().Equal(0, 1, 2, 3, 4, 5);
        document.Blocks[0].At.Should().Be(0);
        document.Blocks.Select(block => block.At).Should().BeInAscendingOrder().And.OnlyContain(at => at < 1);
    }

    [Fact]
    public void Keeps_the_look_of_words_from_tags_and_from_the_styles_of_the_book()
    {
        var document = Read(
            "<p>a<i>b</i><em class='plain'>c</em><span class='calibre3'>d</span><span class='sc'>e</span><code>f</code><sup>g</sup><u>h</u><s>i</s><span style='font-weight: 700'>j</span><span class='gone'>k</span></p><div class='poem'><p>l</p></div><p>m</p>",
            "/* x */ @media print { p { display: none } } @font-face { font-family: 'a}b' } em.plain{font-style:normal} .calibre3 { font-style: italic; font-weight: bold } .sc{font-variant:small-caps} .gone{display:none} div.poem > p { text-align: center } p + p { text-align: right }");

        Text(document.Blocks[0]).Should().Be("abcdefghij");
        var runs = Runs(document).ToDictionary(run => run.Text);
        runs["b"].Italic.Should().BeTrue();
        runs["a"].Should().Be(new ReadingRun { Text = "a" });
        runs["c"].Italic.Should().BeFalse();
        runs["d"].Should().Be(new ReadingRun { Text = "d", Italic = true, Bold = true });
        runs["e"].Capitals.Should().BeTrue();
        runs["f"].Mono.Should().BeTrue();
        runs["g"].Raise.Should().Be(ReadingRaise.Superscript);
        runs["h"].Underline.Should().BeTrue();
        runs["i"].Strike.Should().BeTrue();
        runs["j"].Bold.Should().BeTrue();
        document.Blocks.Select(block => block.Align).Should().Equal(ReadingAlignment.Start, ReadingAlignment.Center, ReadingAlignment.Start);
    }

    [Fact]
    public void Reads_quotes_lists_and_what_sits_inside_them()
    {
        var document = Read("<blockquote><p>q</p></blockquote><ol start='3' type='a'><li><p>one</p><p>more</p><ul><li>deep</li></ul></li><li>two</li></ol><ul style='list-style: none'><li>bare</li></ul><dl><dt>word</dt><dd>meaning</dd></dl><hr/><pre>\n a\n  b</pre>");

        document.Blocks.Select(block => (block.Kind, Text(block), block.Quote, block.Indent, block.Marker)).Should().Equal(
            (ReadingBlockKind.Paragraph, "q", 1, 0, null),
            (ReadingBlockKind.Paragraph, "one", 0, 1, "c."),
            (ReadingBlockKind.Paragraph, "more", 0, 1, null),
            (ReadingBlockKind.Paragraph, "deep", 0, 2, "•"),
            (ReadingBlockKind.Paragraph, "two", 0, 1, "d."),
            (ReadingBlockKind.Paragraph, "bare", 0, 1, null),
            (ReadingBlockKind.Paragraph, "word", 0, 0, null),
            (ReadingBlockKind.Paragraph, "meaning", 0, 1, null),
            (ReadingBlockKind.Rule, "", 0, 0, null),
            (ReadingBlockKind.Preformatted, " a\n  b", 0, 0, null));
    }

    [Fact]
    public void Reads_a_simple_table_and_opens_one_used_for_layout()
    {
        var document = Read("<table><caption>Tides</caption><tr><th>Day</th><th colspan='2'>High. Low</th></tr><tr id='r'><td><p>Mon</p><p>Tue</p></td><td align='right'>4</td><td/></tr></table><table><tr><td><img src='../art/a%20b.jpg' alt='x'/></td><td>beside</td></tr></table>");

        document.Blocks.Select(block => block.Kind).Should().Equal(ReadingBlockKind.Paragraph, ReadingBlockKind.Table, ReadingBlockKind.Image, ReadingBlockKind.Paragraph);
        document.Blocks[0].IsCaption.Should().BeTrue();
        var rows = document.Blocks[1].Rows!;
        rows.Select(row => row.Count).Should().Equal(2, 3);
        rows[0][1].Should().BeEquivalentTo(new { IsHeader = true, Columns = 2 });
        rows[0][1].Sentences.Select(sentence => sentence.Id).Should().Equal(2, 3);
        Text(rows[1][0].Sentences).Should().Be("Mon\nTue");
        rows[1][1].Align.Should().Be(ReadingAlignment.End);
        rows[1][2].Sentences.Should().BeEmpty();
        document.Anchors.Should().Equal(new ReadingAnchor("r", 1) { Sentence = 4, LastSentence = 5 });
    }

    [Fact]
    public void Reads_pictures_on_their_own_inside_text_and_inside_drawings()
    {
        var document = Read("<figure><img src='../art/a%20b.jpg' alt='A boat'/><figcaption>Fig. 1</figcaption></figure><p>before <img src='../art/a%20b.jpg' alt=''/> after</p><svg:svg><svg:image xlink:href='../art/a%20b.jpg'/></svg:svg><img src='../d.svg'/><img src='../gone.png' alt='Lost'/><img src='../gone.png' alt=''/><img src='data:image/png;base64,AAAA' alt='Dot'/>");

        var boat = new ReadingImage { Href = "content/OPS/art/a%20b.jpg", Type = "image/jpeg", Width = 60, Height = 90 };
        document.Blocks.Where(block => block.Image is not null).Select(block => block.Image).Should().Equal(
            boat with { Alt = "A boat" }, boat, new ReadingImage { Href = "content/OPS/d.svg", Type = "image/svg+xml" }, new ReadingImage { Alt = "Lost" }, new ReadingImage { Alt = "Dot" });
        document.Blocks[1].IsCaption.Should().BeTrue();
        document.Blocks[2].Sentences!.Single().Runs.Should().Equal(new ReadingRun { Text = "before " }, new ReadingRun { Text = "", Image = boat }, new ReadingRun { Text = " after" });
    }

    [Fact]
    public void Shows_a_page_that_is_a_drawing_as_a_picture() =>
        Read("", path: "OPS/d.svg").Blocks.Single().Image.Should().Be(new ReadingImage { Href = "content/OPS/d.svg", Type = "image/svg+xml" });

    [Fact]
    public void Points_links_and_notes_at_their_places()
    {
        var document = Read("<p id='p'>First. <span id='s1'>Second one. Third</span><a epub:type='noteref' href='#n'>1</a> <a href='one.xhtml#x y'>there</a> <a href='https://example.com/a'>web</a> <a href='one.xhtml#n2'><sup>[2]</sup></a></p><aside epub:type='footnote' id='n'><p>The note.</p></aside><p>After<a id='e'/></p><div id='last'/>");

        document.Blocks.Should().HaveCount(2);
        document.Notes!.Single().Id.Should().Be("n");
        Text(document.Notes![0].Blocks.Single()).Should().Be("The note.");
        var runs = Runs(document).Where(run => run.Href is not null || run.Web is not null).ToList();
        runs.Select(run => (run.Text, run.Href, run.Web, run.IsNote)).Should().Equal(
            ("1", "content/OPS/text/page.xhtml#n", null, true),
            ("there", "content/OPS/text/one.xhtml#x%20y", null, false),
            ("web", null, "https://example.com/a", false),
            ("[2]", "content/OPS/text/one.xhtml#n2", null, true));
        document.Anchors.Should().Equal(
            new ReadingAnchor("p", 0) { Sentence = 0, LastSentence = 2 },
            new ReadingAnchor("s1", 0) { Sentence = 1, LastSentence = 2 },
            new ReadingAnchor("e", 1) { Sentence = 3 },
            new ReadingAnchor("last", 1) { Sentence = 3 });
    }

    [Fact]
    public void Shows_notes_as_text_when_the_page_holds_nothing_else()
    {
        var document = Read("<aside epub:type='endnote' id='n'><p>Only this.</p></aside>");

        document.Notes.Should().BeNull();
        Text(document.Blocks.Single()).Should().Be("Only this.");
    }

    [Fact]
    public void Marks_gaps_new_pages_and_page_numbers()
    {
        var document = Read("<p>a</p><p>&#160;</p><p>b<span epub:type='pagebreak' id='pg9'>9</span>c</p><h1 class='n'>d</h1>", ".n { page-break-before: always }");

        document.Blocks.Select(block => (Text(block), block.HasGapBefore, block.StartsPage)).Should().Equal(("a", false, false), ("bc", true, false), ("d", false, true));
        document.Anchors.Should().Equal(new ReadingAnchor("pg9", 1) { Sentence = 1 });
    }

    [Fact]
    public void Says_how_other_languages_are_written()
    {
        var document = Read("<p>שלום עולם.</p><p dir='ltr' lang='ja'><ruby>漢<rp>(</rp><rt>かん</rt><rp>)</rp>字<rt>じ</rt></ruby>です。次の文。</p><p style='text-align: left'>א</p>", html: "lang='he' dir='rtl'");

        document.IsRightToLeft.Should().BeTrue();
        document.Scripts.Should().Equal("Hani", "Hebr", "Hira");
        document.Blocks[1].Should().BeEquivalentTo(new { Language = "ja", IsRightToLeft = false });
        document.Blocks[1].Sentences!.Should().HaveCount(2);
        document.Blocks[1].Sentences![0].Runs.Should().Equal(new ReadingRun { Text = "漢", Ruby = "かん" }, new ReadingRun { Text = "字", Ruby = "じ" }, new ReadingRun { Text = "です。" });
        document.Blocks[2].Align.Should().Be(ReadingAlignment.End);
    }

    [Theory]
    [InlineData("Mr. Hale met J. K. Marsh at 4.30 p.m. by St. Anne. He left.", 2)]
    [InlineData("“Stop!” he cried. “Why?” “Because…” She paused.", 4)]
    [InlineData("Wait... what? No.", 2)]
    [InlineData("See www.example.com for more. (It is short.) Then go on.", 3)]
    [InlineData("It was I. Nobody else.", 2)]
    [InlineData("« Oui. » Il partit.", 2)]
    [InlineData("一つ。二つ！「三つ。」四つ", 4)]
    [InlineData("No end", 1)]
    public void Splits_sentences_the_way_a_reader_would(string text, int count) =>
        Read($"<p>{text}</p>").Blocks.Single().Sentences.Should().HaveCount(count);

    [Fact]
    public void Gives_nothing_for_what_is_not_a_page_and_an_empty_document_for_an_empty_one()
    {
        var path = Path.Combine(_folder, "b.epub");
        File.WriteAllBytes(path, new EpubBuilder().Build());
        var book = Ebook.Open(path);

        book.ReadDocument("OPS/book.opf", TestContext.Current.CancellationToken).Should().BeNull();
        book.ReadDocument("../secret", TestContext.Current.CancellationToken).Should().BeNull();
        Read("").Blocks.Should().BeEmpty();
    }

    [Fact]
    public void Never_lets_out_what_the_cleaning_removes() =>
        Encoding.UTF8.GetString(Read("<p onclick='evil()'>ok<script>evil()</script></p><a href='javascript:evil()'>x</a><img src='https://evil.example/a.png' alt='pic'/><iframe src='https://evil.example'/>").ToJson())
            .Should().Contain("ok").And.Contain("pic").And.NotContain("evil");

    [Fact]
    public void Writes_short_json()
    {
        using var json = JsonDocument.Parse(Read("<p>Hi “<i>you</i>”</p>").ToJson());

        json.RootElement.GetRawText().Should().Be("""{"version":1,"href":"content/OPS/text/page.xhtml","blocks":[{"kind":"paragraph","at":0,"sentences":[{"id":0,"runs":[{"text":"Hi “"},{"text":"you","italic":true},{"text":"”"}]}]}]}""");
    }
}
