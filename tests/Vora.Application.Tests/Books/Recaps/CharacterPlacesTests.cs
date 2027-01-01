using Vora.Application.Books.ReadAlong;
using Vora.Application.Books.Reading;
using Vora.Application.Books.Recaps;

namespace Vora.Application.Tests.Books.Recaps;

public class CharacterPlacesTests
{
    private static readonly IReadOnlyList<BookPageSentences> Pages =
    [
        Page("one.xhtml", "The lamp was lit.", "Marabel laughed."),
        Page("two.xhtml", "MARA came in.", "Then Tobin spoke."),
        Page("three.xhtml", "三郎は海を見た。"),
        Page("four.xhtml", "Iris sat down.", "Chapter five.", "Otto came.") with { Anchors = new Dictionary<string, int> { ["a"] = 0, ["b"] = 1 } }
    ];

    private static readonly IReadOnlyList<EbookLink> Contents =
    [
        new() { Href = "one.xhtml", Title = "Part One", Children = [new() { Href = "one.xhtml", Title = "The Lamp" }, new() { Href = "two.xhtml", Title = "The Guest" }] },
        new() { Href = "four.xhtml#a", Title = "Four" },
        new() { Href = "four.xhtml#b", Title = "Five" }
    ];

    private static BookPageSentences Page(string href, params string[] sentences) => new(href, [.. sentences.Select((text, index) => new PageSentence($"s{index}", text))]);

    private static string? FirstSeen(string name, SentencePlace? place = null, params string[] others)
    {
        var names = new RecapNames(string.Join('\n', RecapPassages.Before(Pages, place).Rest));
        return CharacterPlaces.Place([new ListedCharacter(name, others, "x")], names, Pages, place, Contents)[0].FirstSeen;
    }

    [Theory]
    [InlineData("Mara", "The Guest")]
    [InlineData("Marabel", "The Lamp")]
    [InlineData("三郎", "The Guest")]
    [InlineData("Iris", "Four")]
    [InlineData("Otto", "Five")]
    [InlineData("the lamp", null)]
    public void The_chapter_someone_first_appears_in_is_found(string name, string? chapter) => FirstSeen(name).Should().Be(chapter);

    [Fact]
    public void Another_name_counts_and_a_later_page_does_not()
    {
        FirstSeen("The Guest", null, "Tobin").Should().Be("The Guest");
        FirstSeen("Tobin", new SentencePlace(1, 1)).Should().BeNull();
    }

    [Theory]
    [InlineData("Mara", true)]
    [InlineData("the keeper", true)]
    [InlineData("三郎", true)]
    [InlineData("次郎", false)]
    [InlineData("Mara Voss", false)]
    public void A_name_is_known_when_the_text_has_every_word_of_it(string name, bool known) =>
        new RecapNames(string.Join('\n', RecapPassages.Before(Pages, null).Rest)).Knows(name).Should().Be(known);
}
