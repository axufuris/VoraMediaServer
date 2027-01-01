using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Vora.Application.Books.Reading;

namespace Vora.Application.Books.ReadAlong;

internal sealed record FoundSecond(double Seconds, bool IsExact);

internal sealed record FoundPlace(string Locator, double Progress);

internal sealed record SentencePlace(int Page, int Sentence);

internal static class ReadAlongPlaces
{
    private const int LongestSearch = 60;
    private const int LongestQuote = 200;

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static SentencePlace? SentenceAt(string locator, IReadOnlyList<BookPageSentences> pages)
    {
        if (Read(locator) is not { } place) return null;
        var at = pages.ToList().FindIndex(page => page.Href == place.Href);
        return at < 0 ? null : new SentencePlace(at, SentenceIn(pages[at], place).Index);
    }

    public static FoundSecond? SecondOf(string locator, IReadOnlyList<BookPageSentences> pages, ReadAlongMap map)
    {
        if (Read(locator) is not { } place) return null;
        var at = pages.ToList().FindIndex(page => page.Href == place.Href);
        if (at < 0) return null;

        var (sentence, isExact) = SentenceIn(pages[at], place);
        var timed = map.Pages.FirstOrDefault(page => page.Href == place.Href)?.Items.ToDictionary(item => item.Fragment, item => item.Begin) ?? [];
        for (var index = sentence; index < pages[at].Sentences.Count; index++)
        {
            if (timed.TryGetValue(pages[at].Sentences[index].Id, out var begin)) return new FoundSecond(begin, isExact && index == sentence);
        }

        var later = pages.Skip(at + 1).Select(page => map.Pages.FirstOrDefault(made => made.Href == page.Href)?.Items.FirstOrDefault()).FirstOrDefault(item => item is not null);
        if (later is not null) return new FoundSecond(later.Begin, false);
        return map.Pages.LastOrDefault()?.Items.LastOrDefault() is { } last ? new FoundSecond(last.End, false) : null;
    }

    public static FoundPlace? PlaceAt(double seconds, IReadOnlyList<BookPageSentences> pages, ReadAlongMap map, EbookPositions positions)
    {
        var found = map.SentenceAt(seconds) ?? (map.Pages.FirstOrDefault(page => page.Items.Count > 0) is { } first ? (first.Href, first.Items[0].Fragment) : null);
        if (found is not var (href, fragment) || pages.FirstOrDefault(page => page.Href == href) is not { } page) return null;
        var index = page.Sentences.ToList().FindIndex(sentence => sentence.Id == fragment);
        if (index < 0) return null;

        double length = page.Sentences.Sum(sentence => sentence.Text.Length);
        var progression = length == 0 ? 0 : page.Sentences.Take(index).Sum(sentence => sentence.Text.Length) / length;
        var starts = positions.Positions.Where(position => position.Locations.Progression == 0).ToList();
        var chapter = starts.FindIndex(position => position.Href == href);
        var begin = chapter < 0 ? 0 : starts[chapter].Locations.TotalProgression;
        var end = chapter >= 0 && chapter + 1 < starts.Count ? starts[chapter + 1].Locations.TotalProgression : 1;
        var total = Math.Round(begin + (end - begin) * progression, 6);
        var quote = page.Sentences[index].Text;

        var locator = JsonSerializer.Serialize(new
        {
            href,
            type = EbookKinds.PageType,
            locations = new { progression = Math.Round(progression, 6), totalProgression = total },
            text = new { highlight = quote.Length <= LongestQuote ? quote : quote[..LongestQuote] }
        }, Json);
        return new FoundPlace(locator, total);
    }

    private static (int Index, bool IsExact) SentenceIn(BookPageSentences page, LocatorPlace place)
    {
        var text = new StringBuilder();
        var starts = new List<int>();
        foreach (var sentence in page.Sentences)
        {
            starts.Add(text.Length);
            AddLetters(text, sentence.Text);
        }

        var whole = text.ToString();
        var near = (int)(whole.Length * Math.Clamp(place.Progression, 0, 1));
        var wanted = new StringBuilder();
        AddLetters(wanted, place.Text ?? string.Empty);
        var search = wanted.ToString(0, Math.Min(wanted.Length, LongestSearch));
        var found = search.Length == 0 ? -1 : Nearest(whole, search, near);
        var at = found < 0 ? near : found;
        return (Math.Max(0, starts.FindLastIndex(start => start <= at)), found >= 0);
    }

    private static int Nearest(string text, string search, int near)
    {
        var best = -1;
        for (var at = text.IndexOf(search, StringComparison.Ordinal); at >= 0; at = text.IndexOf(search, at + 1, StringComparison.Ordinal))
        {
            if (best < 0 || Math.Abs(at - near) < Math.Abs(best - near)) best = at;
        }
        return best;
    }

    private static void AddLetters(StringBuilder into, string text)
    {
        foreach (var letter in text.Normalize(NormalizationForm.FormKC))
        {
            if (char.IsLetterOrDigit(letter)) into.Append(char.ToLower(letter, CultureInfo.InvariantCulture));
        }
    }

    private static LocatorPlace? Read(string locator)
    {
        try
        {
            using var json = JsonDocument.Parse(locator);
            if (json.RootElement is not { ValueKind: JsonValueKind.Object } root || !root.TryGetProperty("href", out var href) || href.ValueKind != JsonValueKind.String) return null;
            var progression = root.TryGetProperty("locations", out var locations) && locations.ValueKind == JsonValueKind.Object
                && locations.TryGetProperty("progression", out var part) && part.TryGetDouble(out var value) ? value : 0;
            var text = root.TryGetProperty("text", out var quote) && quote.ValueKind == JsonValueKind.Object
                && quote.TryGetProperty("highlight", out var highlight) && highlight.ValueKind == JsonValueKind.String ? highlight.GetString() : null;
            return new LocatorPlace(href.GetString()?.Split('#')[0] ?? string.Empty, progression, text);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private sealed record LocatorPlace(string Href, double Progression, string? Text);
}
