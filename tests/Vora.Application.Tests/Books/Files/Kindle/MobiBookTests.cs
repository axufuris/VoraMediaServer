using System.Text;
using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Epub;
using Vora.Application.Books.Files.Kindle;

namespace Vora.Application.Tests.Books.Files.Kindle;

public class MobiBookTests
{
    private static string WithPositions(string markup, params string[] targets)
    {
        foreach (var target in targets) markup = markup.Replace("{" + target + "}", "{0000000000:" + target + "}");
        var plain = markup;
        foreach (var target in targets) plain = plain.Replace("{0000000000:" + target + "}", "0000000000");
        foreach (var target in targets)
        {
            markup = markup.Replace("{0000000000:" + target + "}", Encoding.UTF8.GetByteCount(plain[..plain.IndexOf(target, StringComparison.Ordinal)]).ToString("0000000000"));
        }
        return markup;
    }

    private static KindleBuilder Novel() => new KindleBuilder
    {
        Text = WithPositions(
            "<html><head><guide><reference type=\"toc\" title=\"Contents\" filepos={<h1>Contents} /></guide></head><body>"
            + "<p align=\"center\"><img recindex=\"00002\"></p><mbp:pagebreak/><h2>Öne</h2><p height=\"1em\" width=\"0pt\">It was dark &amp; cold.<p>Then light.<mbp:pagebreak/>"
            + "<h2>Two</h2><p><font size=\"5\" onclick=\"x()\">Big</font> <a href=\"https://example.com\">site</a></p><mbp:pagebreak/>"
            + "<h1>Contents</h1><p><a filepos={<h2>Öne}>Chapter One</a></p><p><a filepos={<h2>Two}>Chapter Two</a></p><mbp:pagebreak/></body></html>",
            "<h1>Contents", "<h2>Öne", "<h2>Two"),
        Resources = { TestPictures.Jpeg(40, 50), TestPictures.Jpeg(10, 10), "FLIS"u8.ToArray() }
    }.With(100, "Writer, Wanda").With(104, "9780306406157").With(106, "2020-01-02").With(103, "A <b>tall</b> tale.").With(201, 0);

    [Fact]
    public void Converts_pages_links_pictures_and_contents()
    {
        using var epub = ConvertedBook.Of(Novel());

        epub.Book.Version.Should().Be("3.0");
        epub.Book.Spine.Select(item => Path.GetFileName(item.Resource.Path)).Should().Equal("cover.xhtml", "part0001.xhtml", "part0002.xhtml", "part0003.xhtml", "part0004.xhtml");
        epub.Book.Contents.Select(entry => (entry.Title, entry.Path)).Should().Equal(("Chapter One", "EPUB/text/part0002.xhtml"), ("Chapter Two", "EPUB/text/part0003.xhtml"));
        epub.Book.Landmarks.Should().ContainSingle(landmark => landmark.Type == "toc").Which.Path.Should().Be("EPUB/text/part0004.xhtml");
        epub.DeadLinks().Should().BeEmpty();
        epub.ReadCover()?.Width.Should().Be(40);
        epub.Page("text/part0001.xhtml").Should().Contain("../images/image0002.jpg").And.Contain("text-align:center");
        epub.Page("text/part0002.xhtml").Should().Contain("Öne").And.Contain("margin-top:1em;text-indent:0pt").And.Contain("dark &amp; cold.</p><p>Then light.</p>");
        epub.Page("text/part0003.xhtml").Should().Contain("font-size:1.5em").And.Contain("https://example.com").And.NotContain("onclick");
    }

    [Fact]
    public void Carries_the_metadata_over()
    {
        using var file = KindleFile.Open(new MemoryStream(Novel().Build()));
        using var epub = ConvertedBook.Of(Novel());

        file.Format.Should().Be(BookFileFormat.Mobi);
        file.ReadCover()?.Height.Should().Be(50);
        foreach (var book in new[] { file.Metadata, epub.Book.Metadata })
        {
            book.Title.Should().Be("The Paper Lighthouse");
            book.Creators.Should().ContainSingle().Which.Should().BeEquivalentTo(new BookContributor("Wanda Writer", "Writer, Wanda", ["aut"]));
            book.Isbns.Should().Equal("9780306406157");
            book.Languages.Should().Equal("en");
            book.Published.Should().Be(new BookPublicationDate(2020, 1, 2));
            book.Description.Should().Be("A <b>tall</b> tale.");
        }
    }

    [Fact]
    public void Writes_the_same_bytes_every_time() => ConvertedBook.Bytes(Novel().Build()).Should().Equal(ConvertedBook.Bytes(Novel().Build()));

    [Fact]
    public void Uses_the_contents_index_including_an_entry_at_the_very_start()
    {
        string[] labels = ["Start", "Later", "Inner"];
        const string text = "<html><body><p>One</p><mbp:pagebreak/><p>Two</p></body></html>";
        var later = text.IndexOf("<p>Two", StringComparison.Ordinal);
        using var epub = ConvertedBook.Of(new KindleBuilder
        {
            Text = text,
            ContentsIndex = KindleBuilder.Index([(1, 1), (3, 1), (4, 1), (22, 1), (23, 1)],
            [
                ("0", new() { [1] = [0], [3] = [KindleBuilder.LabelOffset(labels, 0)], [4] = [0] }),
                ("1", new() { [1] = [later], [3] = [KindleBuilder.LabelOffset(labels, 1)], [4] = [0], [22] = [2], [23] = [2] }),
                ("2", new() { [1] = [later], [3] = [KindleBuilder.LabelOffset(labels, 2)], [4] = [1] })
            ], labels)
        });

        epub.Book.Contents.Select(entry => (entry.Title, entry.Path)).Should().Equal(("Start", "EPUB/text/part0001.xhtml"), ("Later", "EPUB/text/part0002.xhtml"));
        epub.Book.Contents[1].Children.Should().ContainSingle().Which.Title.Should().Be("Inner");
    }

    [Fact]
    public void Index_entries_that_share_children_do_not_multiply()
    {
        string[] labels = ["X"];
        var entries = Enumerable.Range(0, 300).Select(number =>
            (number.ToString(), new Dictionary<int, int[]> { [1] = [0], [3] = [0], [4] = [number / 20], [22] = [(number / 20 + 1) * 20], [23] = [(number / 20 + 2) * 20 - 1] }));
        using var epub = ConvertedBook.Of(new KindleBuilder
        {
            Text = "<p>x</p>",
            ContentsIndex = KindleBuilder.Index([(1, 1), (3, 1), (4, 1), (22, 1), (23, 1)], entries, labels)
        });

        Count(epub.Book.Contents).Should().BeLessThanOrEqualTo(300);

        static int Count(IReadOnlyList<EpubTocEntry> level) => level.Sum(entry => 1 + Count(entry.Children));
    }

    [Fact]
    public void Falls_back_to_headings_for_the_contents()
    {
        using var epub = ConvertedBook.Of(new KindleBuilder { Text = "<h1>First</h1><p>a</p><mbp:pagebreak/><h2>Second</h2><p>b</p>" });

        epub.Book.Contents.Select(entry => entry.Title).Should().Equal("First", "Second");
    }

    [Fact]
    public void Refuses_a_book_without_text() =>
        ConvertedBook.ProblemOf(() => ConvertedBook.Bytes(new KindleBuilder { Text = "<html></html>" }.Build())).Should().Be(BookFileProblem.Damaged);
}
