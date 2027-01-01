using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Vora.Application.Books.ReadAlong;
using Vora.Application.Books.Reading.Documents;

namespace Vora.Application.Books.Reading;

public sealed record SpokenPage(
    [property: JsonPropertyName("href")] string Href,
    [property: JsonPropertyName("items")] IReadOnlyList<SpokenSentence> Items);

public sealed record SpokenSentence(
    [property: JsonPropertyName("fragment")] string Fragment,
    [property: JsonPropertyName("begin")] int Begin,
    [property: JsonPropertyName("end")] int End,
    [property: JsonPropertyName("text")] string Text);

internal static partial class SpokenPages
{
    public static IReadOnlyList<SpokenPage> Of(IEnumerable<BookPageSentences> pages)
    {
        var number = 0;
        return pages.Select(page => new SpokenPage(page.Href, page.Sentences.Select(sentence => new SpokenSentence(sentence.Id, number, ++number, Plain(sentence.Text))).ToList())).ToList();
    }

    private static string Plain(string text) => GapBeforeMark().Replace(Gaps().Replace(text.Replace("\u00AD", "").Replace("\u200B", "").Replace(FlowText.Picture, ' '), " "), "").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Gaps();

    [GeneratedRegex(@" (?=[.,;:!?…])")]
    private static partial Regex GapBeforeMark();
}
