using System.Xml.Linq;
using Vora.Application.Books.Files;

namespace Vora.Application.Tests.Books.Files;

public class MarkupReaderTests
{
    private static string[] Pages(string markup) =>
        MarkupReader.ReadPages(markup, TestContext.Current.CancellationToken)
            .Select(page => string.Concat(page.Descendants().First(element => element.Name.LocalName == "body").Nodes().Select(node => node.ToString(SaveOptions.DisableFormatting)))
                .Replace(" xmlns=\"http://www.w3.org/1999/xhtml\"", ""))
            .ToArray();

    [Theory]
    [InlineData("<p>One<p>Two", "<p>One</p><p>Two</p>")]
    [InlineData("<p>a<br>b</p>", "<p>a<br />b</p>")]
    [InlineData("<b>a<i>b</b>c</i>", "<b>a<i>b</i></b><i>c</i>")]
    [InlineData("<ul><li>a<li>b</ul>", "<ul><li>a</li><li>b</li></ul>")]
    [InlineData("<p align=center>x</p>", "<p align=\"center\">x</p>")]
    [InlineData("1 < 2 &amp; 3 > 2", "1 &lt; 2 &amp; 3 &gt; 2")]
    [InlineData("caf&eacute; &bogus;", "café &amp;bogus;")]
    public void Turns_loose_markup_into_xml(string markup, string expected) => Pages(markup).Should().Equal(expected);

    [Fact]
    public void Drops_scripts_and_event_handlers() =>
        Pages("<p onclick='steal()'>a</p><script>alert('</p>')</script><iframe src='x'></iframe>b").Should().Equal("<p>a</p>b");

    [Fact]
    public void Starts_a_page_at_each_page_break_and_keeps_the_formatting_open() =>
        Pages("<div>one</div><mbp:pagebreak/><mbp:pagebreak/><div><b>two<mbp:pagebreak/>three</b></div>")
            .Should().Equal("<div>one</div>", "<div><b>two</b></div>", "<div><b>three</b></div>");

    [Fact]
    public void Survives_endless_nesting_and_broken_tags()
    {
        var deep = string.Concat(Enumerable.Repeat("<div>", 50_000)) + "x";

        Pages(deep).Should().ContainSingle().Which.Should().Contain("x");
        Pages("<p title=\"never closed>text").Should().ContainSingle();
        Pages("<").Should().Equal("&lt;");
        Pages("<a<b>x</b>").Should().ContainSingle().Which.Should().Contain("x");
    }
}
