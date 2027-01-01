using System.Text.Json;
using Vora.Application.Books.Reading;
using Vora.Application.Books.ReadAlong;

namespace Vora.Application.Tests.Books.ReadAlong;

public class ReadAlongPlacesTests
{
    private const string First = "content/one.xhtml";
    private const string Second = "content/two.xhtml";

    private static readonly BookPageSentences[] Pages =
    [
        new(First, [new("vora-s1", "The ferry left."), new("vora-s2", "Nobody waved."), new("vora-s3", "The ferry left.")]),
        new(Second, [new("vora-s1", "A printer's note."), new("vora-s2", "Morning came late.")])
    ];

    private static readonly ReadAlongMap Map = new(ReadAlongMap.CurrentVersion, "b", "a", "base", 1, 1,
    [
        new(First, "audiobook", [new("vora-s1", 10, 12), new("vora-s2", 12, 14), new("vora-s3", 14, 16)]),
        new(Second, "audiobook", [new("vora-s2", 30, 33)])
    ]);

    private static readonly EbookPositions Positions = new(3,
    [
        new(First, EbookKinds.PageType, new EbookLocations(1, 0, 0)),
        new(First, EbookKinds.PageType, new EbookLocations(2, 0.5, 0.25)),
        new(Second, EbookKinds.PageType, new EbookLocations(3, 0, 0.5))
    ]);

    private static string Locator(string href, double progression, string? text = null) =>
        JsonSerializer.Serialize(new { href, locations = new { progression }, text = new { highlight = text } });

    [Theory]
    [InlineData("Nobody waved.", 0.9, 12, true)]
    [InlineData("The ferry left.", 0.0, 10, true)]
    [InlineData("The ferry left.", 0.9, 14, true)]
    [InlineData("ferry left", 0.9, 14, true)]
    [InlineData(null, 0.4, 12, false)]
    [InlineData("Words of another edition", 0.4, 12, false)]
    public void A_place_in_the_book_becomes_a_second_of_the_audiobook(string? text, double progression, double second, bool isExact) =>
        ReadAlongPlaces.SecondOf(Locator(First, progression, text), Pages, Map).Should().Be(new FoundSecond(second, isExact));

    [Fact]
    public void A_sentence_nobody_reads_aloud_goes_on_at_the_next_one_that_is() =>
        ReadAlongPlaces.SecondOf(Locator(Second, 0, "A printer's note."), Pages, Map).Should().Be(new FoundSecond(30, false));

    [Theory]
    [InlineData("nonsense")]
    [InlineData("[]")]
    [InlineData("""{"href":"content/gone.xhtml"}""")]
    public void A_place_that_cannot_be_found_is_not_guessed(string locator) =>
        ReadAlongPlaces.SecondOf(locator, Pages, Map).Should().BeNull();

    [Theory]
    [InlineData(0, First, "The ferry left.", 0)]
    [InlineData(12.5, First, "Nobody waved.", 0.17)]
    [InlineData(20, First, "The ferry left.", 0.33)]
    [InlineData(31, Second, "Morning came late.", 0.74)]
    public void A_second_of_the_audiobook_becomes_a_place_in_the_book(double second, string href, string text, double progress)
    {
        var place = ReadAlongPlaces.PlaceAt(second, Pages, Map, Positions);

        place.Should().NotBeNull();
        place!.Progress.Should().BeApproximately(progress, 0.01);
        using var locator = JsonDocument.Parse(place.Locator);
        locator.RootElement.GetProperty("href").GetString().Should().Be(href);
        locator.RootElement.GetProperty("text").GetProperty("highlight").GetString().Should().Be(text);
        ReadAlongPlaces.SecondOf(place.Locator, Pages, Map)!.IsExact.Should().BeTrue();
    }
}
