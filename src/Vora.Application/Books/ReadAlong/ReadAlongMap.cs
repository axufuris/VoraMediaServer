using System.Text.Json.Serialization;
using Vora.Application.Books.Reading;

namespace Vora.Application.Books.ReadAlong;

public sealed record ReadAlongMap(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("book")] string Book,
    [property: JsonPropertyName("audio")] string Audio,
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("textCovered")] double TextCovered,
    [property: JsonPropertyName("audioCovered")] double AudioCovered,
    [property: JsonPropertyName("pages")] IReadOnlyList<EbookNarrationPart> Pages)
{
    public const int CurrentVersion = SentenceMarker.Version * 100 + 1;
    public const double LeastCovered = 0.8;

    [JsonIgnore]
    public bool MayBeAnotherEdition => TextCovered < LeastCovered;

    public double? TimeOf(string href, string fragment)
    {
        var items = Pages.FirstOrDefault(page => page.Href == href)?.Items;
        return items?.FirstOrDefault(item => item.Fragment == fragment)?.Begin;
    }

    public (string Href, string Fragment)? SentenceAt(double seconds)
    {
        (string, string)? found = null;
        foreach (var page in Pages)
        {
            foreach (var item in page.Items)
            {
                if (item.Begin > seconds) return found;
                found = (page.Href, item.Fragment);
            }
        }
        return found;
    }
}
