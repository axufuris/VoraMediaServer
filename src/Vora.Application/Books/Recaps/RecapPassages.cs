using System.Text;
using Vora.Application.Books.ReadAlong;

namespace Vora.Application.Books.Recaps;

internal sealed record ReadPassages(IReadOnlyList<string> Whole, string Rest)
{
    public int Length => Whole.Sum(part => part.Length) + Rest.Length;
}

internal static class RecapPassages
{
    public const int PartLength = 24_000;

    public static ReadPassages Before(IReadOnlyList<BookPageSentences> pages, SentencePlace? place)
    {
        var whole = new List<string>();
        var part = new StringBuilder();
        for (var page = 0; page < pages.Count; page++)
        {
            if (part.Length > 0) part.Append("\n\n");
            for (var sentence = 0; sentence < pages[page].Sentences.Count; sentence++)
            {
                if (place is not null && (page > place.Page || page == place.Page && sentence >= place.Sentence)) return new ReadPassages(whole, part.ToString().Trim());
                part.Append(pages[page].Sentences[sentence].Text).Append(' ');
                if (part.Length < PartLength) continue;
                whole.Add(part.ToString().Trim());
                part.Clear();
            }
        }
        return new ReadPassages(whole, part.ToString().Trim());
    }
}
