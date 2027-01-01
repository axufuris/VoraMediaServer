using System.Xml.Linq;
using Vora.Application.Books.ReadAlong;

namespace Vora.Application.Tests.Books.ReadAlong;

public class SentenceAnchorTests
{
    [Fact]
    public void A_contents_entry_starts_at_the_sentence_after_or_around_its_anchor()
    {
        var page = XElement.Parse("""
            <html xmlns="http://www.w3.org/1999/xhtml"><body>
            <h2 id="one">Chapter one</h2><p>It rained. It stopped.</p>
            <h2><a name="two">Chapter two</a></h2><p>The sun came.</p><a id="end"/><p id="other">Night fell.</p>
            </body></html>
            """);
        SentenceMarker.Mark(page).Should().HaveCount(6);

        SentenceMarker.Anchors(page, new HashSet<string> { "one", "two", "end", "gone" })
            .Should().BeEquivalentTo(new Dictionary<string, int> { ["one"] = 0, ["two"] = 3, ["end"] = 5 });
    }
}
