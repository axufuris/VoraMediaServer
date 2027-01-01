using System.Text.Json;
using Vora.Application.Books.Reading;
using Vora.Application.ReaderApps;
using Vora.Application.Tests.Books.Files.Epub;

namespace Vora.Application.Tests.ReaderApps;

public sealed class KoreaderPlacesTests : IDisposable
{
    private const string Chapter = """
        <h1>Abcde</h1>
        <div><p>Fghij</p><p>Klm <b>no</b> pqrst</p></div>
        <p>Uvwxyabcde</p>
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("vora-koreader-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Ebook Open()
    {
        var builder = new EpubBuilder { Manifest = """<item id="missing" href="text/three.xhtml" media-type="application/xhtml+xml"/>""" };
        builder.Files.Add(("OPS/text/three.xhtml", EpubBuilder.Page(Chapter)));
        var path = Path.Combine(_folder, Guid.NewGuid() + ".epub");
        File.WriteAllBytes(path, builder.Build());
        return Ebook.Open(path);
    }

    private static (string Href, double Within) Read(EbookPlace? place)
    {
        using var json = JsonDocument.Parse(place?.Locator ?? "{}");
        var locations = json.RootElement.GetProperty("locations");
        locations.GetProperty("totalProgression").GetDouble().Should().Be(place?.Progress);
        return (json.RootElement.GetProperty("href").GetString() ?? string.Empty, locations.GetProperty("progression").GetDouble());
    }

    [Theory]
    [InlineData("/body/DocFragment[3]/body/h1/text().0", 0)]
    [InlineData("/body/DocFragment[3]/body/div/p[1]/text().0", 5 / 30d)]
    [InlineData("/body/DocFragment[3]/body/div/p[2]/text()[1].2", 12 / 30d)]
    [InlineData("/body/DocFragment[3]/body/div/p[2]/b/text().1", 14 / 30d)]
    [InlineData("/body/DocFragment[3]/body/div/p[2]/text()[2].3", 17 / 30d)]
    [InlineData("/body/DocFragment[3]/body/p/text().5", 25 / 30d)]
    [InlineData("/body/DocFragment[3]/body/p.0", 20 / 30d)]
    [InlineData("/body/DocFragment[3].0", 0)]
    [InlineData("/body/DocFragment[3]/body/div/p[9]/text().4", 5 / 30d)]
    public void A_place_in_KOReader_lands_on_the_same_words(string pointer, double within)
    {
        var (href, progression) = Read(KoreaderPlaces.PlaceIn(Open(), pointer, 0.5));

        href.Should().EndWith("three.xhtml");
        progression.Should().BeApproximately(within, 0.000001);
    }

    [Theory]
    [InlineData(0, "/body/DocFragment[3]/body/h1.0")]
    [InlineData(0.2, "/body/DocFragment[3]/body/div/p[1].0")]
    [InlineData(0.45, "/body/DocFragment[3]/body/div/p[2]/b.0")]
    [InlineData(0.5, "/body/DocFragment[3]/body/div/p[2].0")]
    [InlineData(1, "/body/DocFragment[3]/body/p.0")]
    public void A_place_in_Vora_becomes_one_KOReader_can_open(double within, string pointer)
    {
        var book = Open();
        var href = EbookAddresses.Href(book.Spine[2]);

        KoreaderPlaces.PointerTo(book, JsonSerializer.Serialize(new { href = href + "#note", locations = new { progression = within } })).Should().Be(pointer);
    }

    [Theory]
    [InlineData("17")]
    [InlineData("/body/DocFragment[99]/body/p.0")]
    [InlineData("/body/DocFragment[0]/body/p.0")]
    [InlineData("#_doc_fragment_1_")]
    public void A_place_that_cannot_be_followed_falls_back_to_how_far_through_the_book_it_is(string pointer)
    {
        var book = Open();

        KoreaderPlaces.PlaceIn(book, pointer, 0)?.Progress.Should().Be(0);
        KoreaderPlaces.PlaceIn(book, pointer, 0.75)?.Progress.Should().BeApproximately(0.75, 0.000001);
        KoreaderPlaces.PlaceIn(book, pointer, 1)?.Progress.Should().Be(1);
    }

    [Fact]
    public void The_last_page_in_KOReader_finishes_the_book() =>
        KoreaderPlaces.PlaceIn(Open(), "/body/DocFragment[3]/body/p/text().1", 1)?.Progress.Should().Be(1);

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{"href":"content/elsewhere.xhtml","locations":{"progression":0.5}}""")]
    public void A_place_Vora_cannot_read_gives_no_pointer(string locator) =>
        KoreaderPlaces.PointerTo(Open(), locator).Should().BeNull();
}
