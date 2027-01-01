using System.Globalization;
using Vora.Application.Books.ReadAlong;
using Vora.Application.Books.Reading;

namespace Vora.Application.Books.Recaps;

internal static class CharacterPlaces
{
    public static IReadOnlyList<BookCharacter> Place(IReadOnlyList<ListedCharacter> listed, RecapNames names, IReadOnlyList<BookPageSentences> pages, SentencePlace? place, IReadOnlyList<EbookLink> contents)
    {
        var chapters = Chapters(pages, contents);
        return listed.Select(one =>
        {
            var others = one.AlsoCalled.Where(names.Knows).ToList();
            var at = FirstPage([.. others.Prepend(one.Name).Where(RecapNames.IsProper)], pages, place);
            return new BookCharacter(one.Name, others, one.About, at is { } page ? chapters[page] : null);
        }).ToList();
    }

    private static int? FirstPage(IReadOnlyList<string> names, IReadOnlyList<BookPageSentences> pages, SentencePlace? place)
    {
        if (names.Count == 0) return null;
        for (var page = 0; page < pages.Count && page <= (place?.Page ?? int.MaxValue); page++)
        {
            var read = page == place?.Page ? pages[page].Sentences.Take(place.Sentence) : pages[page].Sentences;
            if (read.Any(sentence => names.Any(name => Holds(sentence.Text, name)))) return page;
        }
        return null;
    }

    private static bool Holds(string text, string name)
    {
        for (var at = text.IndexOf(name, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(name, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            if (!Continues(text, at - 1, name[0]) && !Continues(text, at + name.Length, name[^1])) return true;
        }
        return false;
    }

    private static bool Continues(string text, int at, char edge) =>
        at >= 0 && at < text.Length && HasCase(edge) && char.IsLetterOrDigit(text[at]);

    private static bool HasCase(char letter) => char.GetUnicodeCategory(letter) is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter;

    private static IEnumerable<EbookLink> Flat(IReadOnlyList<EbookLink> links) => links.SelectMany(link => Flat(link.Children ?? []).Prepend(link));

    private static string?[] Chapters(IReadOnlyList<BookPageSentences> pages, IReadOnlyList<EbookLink> contents)
    {
        var titles = Flat(contents).Where(link => !string.IsNullOrWhiteSpace(link.Title)).GroupBy(link => link.Href).Select(same => same.Last()).GroupBy(link => link.Href.Split('#')[0]).ToDictionary(group => group.Key, group => group.ToList());
        var chapters = new string?[pages.Count];
        for (var page = 0; page < pages.Count; page++)
        {
            chapters[page] = titles.TryGetValue(pages[page].Href, out var here) ? here.Count == 1 ? here[0].Title : null : page > 0 ? chapters[page - 1] : null;
        }
        return chapters;
    }
}
