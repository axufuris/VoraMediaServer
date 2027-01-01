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
            var at = First([.. others.Prepend(one.Name).Where(RecapNames.IsProper)], pages, place);
            return new BookCharacter(one.Name, others, one.About, at is null ? null : ChapterAt(at, chapters));
        }).ToList();
    }

    private static SentencePlace? First(IReadOnlyList<string> names, IReadOnlyList<BookPageSentences> pages, SentencePlace? place)
    {
        if (names.Count == 0) return null;
        for (var page = 0; page < pages.Count && page <= (place?.Page ?? int.MaxValue); page++)
        {
            var read = page == place?.Page ? place.Sentence : pages[page].Sentences.Count;
            for (var sentence = 0; sentence < read; sentence++)
            {
                if (names.Any(name => Holds(pages[page].Sentences[sentence].Text, name))) return new SentencePlace(page, sentence);
            }
        }
        return null;
    }

    private static string? ChapterAt(SentencePlace at, IReadOnlyList<Chapter> chapters) =>
        chapters.LastOrDefault(chapter => chapter.Page < at.Page || chapter.Page == at.Page && chapter.Sentence <= at.Sentence)?.Title;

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

    private static List<Chapter> Chapters(IReadOnlyList<BookPageSentences> pages, IReadOnlyList<EbookLink> contents)
    {
        var numbers = pages.Select((page, number) => (page.Href, number)).DistinctBy(page => page.Href).ToDictionary(page => page.Href, page => page.number);
        var chapters = new List<Chapter>();
        foreach (var link in ContentsPlaces.Flat(contents))
        {
            var (href, fragment) = ContentsPlaces.Split(link.Href);
            if (string.IsNullOrWhiteSpace(link.Title) || !numbers.TryGetValue(href, out var page)) continue;
            if (fragment is null) chapters.Add(new Chapter(page, 0, link.Title));
            else if (pages[page].Anchors.TryGetValue(fragment, out var sentence)) chapters.Add(new Chapter(page, sentence, link.Title));
        }
        return [.. chapters.OrderBy(chapter => chapter.Page).ThenBy(chapter => chapter.Sentence)];
    }

    private sealed record Chapter(int Page, int Sentence, string Title);
}
