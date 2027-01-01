using System.Text;
using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Epub;

namespace Vora.Application.Tests.Books.Files.Epub;

public class OpfReaderTests
{
    private static BookMetadata Read(string metadata) => OpfReader.ReadMetadata(Encoding.UTF8.GetBytes(
        $"""<package xmlns="http://www.idpf.org/2007/opf"><metadata xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:opf="http://www.idpf.org/2007/opf">{metadata}</metadata></package>"""));

    [Fact]
    public void Reads_epub_3_metadata_with_refinements()
    {
        var book = Read("""
            <dc:title id="t2">A Keeper's Tale</dc:title><meta refines="#t2" property="title-type">subtitle</meta>
            <dc:title id="t1">The Paper Lighthouse</dc:title><meta refines="#t1" property="title-type">main</meta><meta refines="#t1" property="file-as">Paper Lighthouse, The</meta>
            <dc:creator id="c">Wanda Writer</dc:creator><meta refines="#c" property="role">aut</meta><meta refines="#c" property="file-as">Writer, Wanda</meta>
            <dc:contributor id="n">Nora Narrator</dc:contributor><meta refines="#n" property="role">nrt</meta>
            <dc:identifier>urn:isbn:9780306406157</dc:identifier><dc:language>en</dc:language><dc:language>und</dc:language>
            <meta property="belongs-to-collection" id="s">Paper Coast</meta><meta refines="#s" property="collection-type">series</meta><meta refines="#s" property="group-position">2.5</meta>
            <dc:date>2021-03</dc:date><dc:description>&lt;p&gt;A &lt;b&gt;tall&lt;/b&gt; tale.&lt;/p&gt;</dc:description>
            """);

        (book.Title, book.Subtitle, book.SortTitle).Should().Be(("The Paper Lighthouse", "A Keeper's Tale", "Paper Lighthouse, The"));
        book.Creators.Should().ContainSingle().Which.Should().BeEquivalentTo(new BookContributor("Wanda Writer", "Writer, Wanda", ["aut"]));
        book.Contributors.Should().ContainSingle().Which.Roles.Should().Equal("nrt");
        book.Isbns.Should().Equal("9780306406157");
        book.Languages.Should().Equal("en");
        book.Series.Should().Equal(new BookSeriesEntry("Paper Coast", 2.5m));
        book.Published.Should().Be(new BookPublicationDate(2021, 3, null));
        book.Description.Should().Be("<p>A <b>tall</b> tale.</p>");
    }

    [Fact]
    public void Reads_epub_2_and_calibre_metadata()
    {
        var book = Read("""
            <dc:title>The Paper Lighthouse</dc:title><dc:creator opf:role="aut" opf:file-as="Writer, Wanda">Wanda Writer</dc:creator>
            <dc:identifier opf:scheme="ISBN">0306406152</dc:identifier><dc:identifier opf:scheme="MOBI-ASIN">B00ABCD123</dc:identifier>
            <dc:date opf:event="modification">2024-01-01</dc:date><dc:date opf:event="publication">1999-05-06</dc:date>
            <meta name="calibre:series" content="Paper Coast"/><meta name="calibre:series_index" content="3.0"/><meta name="calibre:title_sort" content="Paper Lighthouse, The"/>
            """);

        book.Creators.Should().ContainSingle().Which.SortName.Should().Be("Writer, Wanda");
        book.Isbns.Should().Equal("9780306406157");
        book.Asin.Should().Be("B00ABCD123");
        book.Published.Should().Be(new BookPublicationDate(1999, 5, 6));
        book.Series.Should().Equal(new BookSeriesEntry("Paper Coast", 3m));
        book.SortTitle.Should().Be("Paper Lighthouse, The");
    }

    [Fact]
    public void Returns_nothing_for_a_file_without_metadata() =>
        OpfReader.ReadMetadata("<package/>"u8.ToArray()).Should().BeSameAs(BookMetadata.Empty);
}
