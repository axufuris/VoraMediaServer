using System.Collections.Frozen;

namespace Vora.Application.Books.ReadAlong;

internal static class SentenceSplitter
{
    public const char Placeholder = '\uFFFC';

    private const string Enders = ".!?…؟۔।";
    private const string EndersWithoutSpace = "。！？｡";
    private const string Closers = "\"'”’»›)]}」』）】〉》";
    private const string Openers = "\"'“‘«‹([{—–-¿¡";

    private const int LongestPart = 220;
    private const int ShortestPart = 50;
    private const int CommaCost = 60;

    private static readonly FrozenSet<string> ShortForms = new[]
    {
        "mr", "mrs", "ms", "dr", "st", "prof", "capt", "col", "gen", "lt", "sgt", "rev", "hon", "messrs", "mme", "mlle", "vs", "no", "vol", "fig", "pp", "cf", "e.g", "i.e", "viz", "hr", "fr", "sra", "sr"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static List<(int Start, int End)> Split(string text)
    {
        var sentences = new List<(int, int)>();
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var endsAnywhere = EndersWithoutSpace.Contains(text[index]);
            if (!endsAnywhere && !Enders.Contains(text[index])) continue;

            var end = index + 1;
            while (end < text.Length && (Enders.Contains(text[end]) || EndersWithoutSpace.Contains(text[end]) || Closers.Contains(text[end]) || text[end] == Placeholder)) end++;
            if (!endsAnywhere && !StartsNew(text, end) || text[index] == '.' && end == index + 1 && IsShortForm(text, start, index))
            {
                index = end - 1;
                continue;
            }
            Add(start, end);
            start = end;
            index = end - 1;
        }
        Add(start, text.Length);
        return sentences;

        void Add(int from, int to)
        {
            while (from < to && char.IsWhiteSpace(text[from])) from++;
            while (to > from && char.IsWhiteSpace(text[to - 1])) to--;
            if (to > from) AddParts(text, from, to, sentences);
        }
    }

    private static void AddParts(string text, int from, int to, List<(int Start, int End)> parts)
    {
        if (to - from <= LongestPart || BestPause(text, from, to) is not { } pause)
        {
            parts.Add((from, to));
            return;
        }
        AddParts(text, from, pause, parts);
        while (pause < to && char.IsWhiteSpace(text[pause])) pause++;
        AddParts(text, pause, to, parts);
    }

    private static int? BestPause(string text, int from, int to)
    {
        var middle = (from + to) / 2;
        var (best, least) = ((int?)null, int.MaxValue);
        for (var index = from + ShortestPart; index < to - ShortestPart; index++)
        {
            if (!char.IsWhiteSpace(text[index])) continue;
            var before = index - 1;
            while (before > from && (Closers.Contains(text[before]) || text[before] == Placeholder)) before--;
            var away = Math.Abs(index - middle);
            var cost = text[before] switch
            {
                ';' or ':' or '!' or '?' or '—' => away,
                ',' or '–' => away + CommaCost,
                _ => int.MaxValue
            };
            if (cost < least) (best, least) = (index, cost);
        }
        return best;
    }

    private static bool StartsNew(string text, int end)
    {
        if (end >= text.Length) return true;
        if (!char.IsWhiteSpace(text[end])) return false;
        var next = end;
        while (next < text.Length && (char.IsWhiteSpace(text[next]) || Openers.Contains(text[next]) || text[next] == Placeholder)) next++;
        return next >= text.Length || !char.IsLower(text[next]);
    }

    private static bool IsShortForm(string text, int start, int dot)
    {
        var from = dot;
        while (from > start && (char.IsLetterOrDigit(text[from - 1]) || text[from - 1] == '.')) from--;
        var word = text[from..dot];
        return word.Length == 1 && char.IsUpper(word[0]) && word != "I" || ShortForms.Contains(word);
    }
}
