using System.Xml.Linq;
using Vora.Application.Books.ReadAlong;

namespace Vora.Application.Tests.Books.ReadAlong;

public class SentenceMarkerTests
{
    private static (string Body, IReadOnlyList<PageSentence> Sentences) Mark(string body)
    {
        var page = XElement.Parse($"""<html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops"><head><title>A. B.</title></head><body>{body}</body></html>""", LoadOptions.PreserveWhitespace);
        var sentences = SentenceMarker.Mark(page);
        var text = page.Elements().Last().ToString(SaveOptions.DisableFormatting);
        return (text[(text.IndexOf('>') + 1)..^"</body>".Length], sentences);
    }

    [Fact]
    public void Wraps_every_sentence_and_keeps_the_space_between_them()
    {
        var (body, sentences) = Mark("<p>It rained. She left.</p><div>Home.</div>");

        body.Should().Be("""<p><span id="vora-s0">It rained.</span> <span id="vora-s1">She left.</span></p><div><span id="vora-s2">Home.</span></div>""");
        sentences.Should().Equal(new PageSentence("vora-s0", "It rained."), new PageSentence("vora-s1", "She left."), new PageSentence("vora-s2", "Home."));
    }

    [Fact]
    public void Splits_styled_text_that_runs_over_two_sentences_and_keeps_its_id_once()
    {
        Mark("""<p>He <i id="a" class="c">ran. Then he</i> sat.</p>""").Body
            .Should().Be("""<p><span id="vora-s0">He <i id="a" class="c">ran.</i></span><i class="c"> </i><span id="vora-s1"><i class="c">Then he</i> sat.</span></p>""");
    }

    [Fact]
    public void Keeps_anchors_pictures_and_line_breaks_once()
    {
        var (body, _) = Mark("""<p><a id="page5"/>One.<br/>Two.<img src="x.png"/><a id="end"/></p>""");

        foreach (var kept in new[] { "page5", "<br", "x.png", "\"end\"" }) body.Split(kept).Should().HaveCount(2);
    }

    [Theory]
    [InlineData("<p>One.<sup>12</sup> Two.</p>", 2)]
    [InlineData("""<p>One.<a epub:type="noteref" href="#n">note</a> Two.</p>""", 2)]
    [InlineData("<nav><p>Contents here.</p></nav>", 0)]
    [InlineData("""<p hidden="hidden">Secret.</p>""", 0)]
    [InlineData("<p>* * *</p>", 0)]
    [InlineData("<table><tr><td>One</td><td>Two</td></tr></table>", 2)]
    [InlineData("<blockquote>Loose. <p>Inside.</p> After.</blockquote>", 3)]
    [InlineData("<a href=\"#x\"><div>Block link.</div></a>", 1)]
    public void Marks_only_what_is_read_aloud(string body, int expected)
    {
        var (_, sentences) = Mark(body);

        sentences.Should().HaveCount(expected);
        sentences.Should().NotContain(sentence => sentence.Text.Contains("12") || sentence.Text.Contains("note"));
    }

    [Fact]
    public void Reads_the_word_of_a_ruby_not_its_pronunciation()
    {
        var (body, sentences) = Mark("<p><ruby>猫<rt>ねこ</rt></ruby>がいる。</p>");

        sentences.Should().ContainSingle().Which.Text.Should().Be("猫がいる。");
        body.Should().Contain("<rt>ねこ</rt>");
    }

    [Fact]
    public void Changes_no_text()
    {
        const string page = "<p>A <b>b. C</b> d! <q>E?</q> f.</p>\n<ul><li>G. H</li></ul>";
        var plain = XElement.Parse($"<x>{page}</x>", LoadOptions.PreserveWhitespace).Value;

        XElement.Parse($"<x>{Mark(page).Body}</x>", LoadOptions.PreserveWhitespace).Value.Should().Be(plain);
    }
}
