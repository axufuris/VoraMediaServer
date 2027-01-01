using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Vora.Application.ReaderApps;
using Vora.Application.ReaderApps.Opds;

namespace Vora.Application.Tests.ReaderApps;

public sealed class ReaderAppFormatTests : IDisposable
{
    private static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";
    private static readonly XNamespace Pages = "http://vaemendis.net/opds-pse/ns";

    private readonly string _folder = Directory.CreateTempSubdirectory("vora-reader-app-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static readonly OpdsPublication Book = new()
    {
        Id = Guid.NewGuid(),
        Title = "Salt & <Stone>\u0001 📚",
        Authors = ["Ada Example", "Ben Example"],
        Summary = "A \"quiet\" book",
        SeriesName = "Shore",
        SeriesPosition = 2,
        CoverUrl = "/artwork/a b.jpg",
        Files = [new OpdsFile("files/1/2", "application/epub+zip", "EPUB", 12)],
        Stream = new OpdsStream("pages/1/2/{pageNumber}?width={maxWidth}", 30, 4)
    };

    private static OpdsFeed Feed => new() { Id = "books", Title = "All e-books", Path = "books", Page = 2, Total = 130, HasMore = true, Publications = [Book] };

    [Fact]
    public void Keys_are_random_and_match_what_KOReader_sends()
    {
        var key = ReaderAppKeyFormat.NewKey();

        key.Should().MatchRegex("^([a-z2-9]{5}-){3}[a-z2-9]{5}$").And.NotBe(ReaderAppKeyFormat.NewKey());
        ReaderAppKeyFormat.DigestOf("abcde-fghjk-mnpqr-stuvw").Should().Be("5aacee803d77702bc6a38c54a26d7791");
        ReaderAppKeyFormat.IsDigest("5aacee803d77702bc6a38c54a26d7791").Should().BeTrue();
        ReaderAppKeyFormat.IsDigest("abcde-fghjk-mnpqr-stuvw").Should().BeFalse();
    }

    [Fact]
    public async Task A_file_has_the_fingerprint_KOReader_gives_it()
    {
        var path = Path.Combine(_folder, "The Paper Lighthouse.epub");
        await File.WriteAllBytesAsync(path, Enumerable.Range(0, 70000).Select(i => (byte)((i * 7 + i / 251) % 256)).ToArray(), TestContext.Current.CancellationToken);

        (await ReaderAppFiles.FingerprintAsync(path, TestContext.Current.CancellationToken)).Should().Be("38f06bcf7dcb8bd614bd5f82c892ee6c");
        ReaderAppFiles.NameFingerprint(path).Should().Be("a83df8577d1742cf98fe3c17b2c34b5a");
    }

    [Fact]
    public void The_Atom_catalog_lists_books_with_their_files_covers_and_pages()
    {
        var feed = XDocument.Parse(Encoding.UTF8.GetString(OpdsAtom.Write(Feed, new OpdsAddresses("/vora", string.Empty)))).Root;
        var entry = feed?.Element(Atom + "entry");
        Dictionary<string, string> Links(XElement? of) => of?.Elements(Atom + "link").ToDictionary(l => (string?)l.Attribute("rel") ?? "", l => (string?)l.Attribute("href") ?? "") ?? [];

        Links(feed).Should().Contain("next", "/vora/opds/books?page=3").And.Contain("previous", "/vora/opds/books").And.Contain("start", "/vora/opds");
        ((string?)entry?.Element(Atom + "title")).Should().Be("Salt & <Stone> 📚");
        entry?.Elements(Atom + "author").Should().HaveCount(2);
        Links(entry).Should()
            .Contain(OpdsRelations.Acquisition, "/vora/opds/files/1/2")
            .And.Contain(OpdsRelations.Stream, "/vora/opds/pages/1/2/{pageNumber}?width={maxWidth}")
            .And.Contain(OpdsRelations.Thumbnail, "/vora/api/artwork/thumb?src=%2Fartwork%2Fa%20b.jpg&w=200&kind=poster");
        ((string?)entry?.Elements(Atom + "link").Last().Attribute(Pages + "count")).Should().Be("30");
    }

    [Fact]
    public void The_JSON_catalog_says_the_same()
    {
        using var json = JsonDocument.Parse(OpdsJson.Write(Feed, new OpdsAddresses(string.Empty, "/v2")));
        var book = json.RootElement.GetProperty("publications")[0];

        json.RootElement.GetProperty("metadata").GetProperty("numberOfItems").GetInt32().Should().Be(130);
        json.RootElement.GetProperty("links").EnumerateArray().Select(l => l.GetProperty("href").GetString()).Should().Contain("/opds/v2/books?page=3");
        book.GetProperty("metadata").GetProperty("belongsTo").GetProperty("series").GetProperty("position").GetDecimal().Should().Be(2);
        book.GetProperty("links")[0].GetProperty("href").GetString().Should().Be("/opds/files/1/2");
        json.RootElement.TryGetProperty("navigation", out _).Should().BeFalse();
    }
}
