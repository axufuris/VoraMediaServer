using System.Collections.Frozen;
using System.Globalization;

namespace Vora.Application.Books.Reading.Documents;

internal static class SentenceSplitter
{
    private const string Ends = ".!?…؟۔।॥։።";
    private const string FullWidthEnds = "。！？｡";

    private const int LongestSentence = 220;
    private const int ShortestPart = 50;
    private const int CommaCost = 60;

    private static readonly FrozenSet<string> Abbreviations =
        ("mr mrs ms dr st ste prof sr jr vs no nos vol vols capt cpt col gen lt sgt cpl maj adm cmdr rev hon pres gov sen rep messrs mme mlle mt ft fig figs pp cf ed eds ch sec approx dept est inc ltd "
        + "e.g i.e a.m p.m viz al nr bzw z.b d.h ca usw sra srta núm pág").Split(' ').ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<int> Starts(string text)
    {
        var starts = new List<int>();
        var whole = WholeStarts(text);
        for (var index = 0; index < whole.Count; index++)
        {
            AddPauses(text, whole[index], index + 1 < whole.Count ? whole[index + 1] : text.Length, starts);
        }
        return starts;
    }

    public static IReadOnlyList<(int Start, int End)> Split(string text)
    {
        var starts = Starts(text);
        var sentences = new List<(int, int)>(starts.Count);
        for (var index = 0; index < starts.Count; index++)
        {
            var (start, end) = (starts[index], index + 1 < starts.Count ? starts[index + 1] : text.Length);
            while (start < end && char.IsWhiteSpace(text[start])) start++;
            while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
            if (end > start) sentences.Add((start, end));
        }
        return sentences;
    }

    private static void AddPauses(string text, int start, int end, List<int> starts)
    {
        if (end - start <= LongestSentence || BestPause(text, start, end) is not { } pause)
        {
            starts.Add(start);
            return;
        }
        AddPauses(text, start, pause, starts);
        AddPauses(text, pause, end, starts);
    }

    private static int? BestPause(string text, int start, int end)
    {
        var (best, least) = ((int?)null, int.MaxValue);
        for (var index = start + ShortestPart; index < end - ShortestPart; index++)
        {
            if (char.IsWhiteSpace(text[index]) || !char.IsWhiteSpace(text[index - 1])) continue;
            var before = index - 1;
            while (before > start && (char.IsWhiteSpace(text[before]) || IsClosing(text, before))) before--;
            var away = Math.Abs(index - (start + end) / 2);
            var cost = text[before] switch
            {
                ';' or ':' or '!' or '?' or '—' => away,
                ',' or '–' or '،' => away + CommaCost,
                _ => int.MaxValue
            };
            if (cost < least) (best, least) = (index, cost);
        }
        return best;
    }

    private static List<int> WholeStarts(string text)
    {
        var starts = new List<int>();
        if (text.Length == 0) return starts;
        starts.Add(0);
        var index = 0;
        while (index < text.Length)
        {
            if (!IsEnd(text[index]))
            {
                index++;
                continue;
            }

            var first = index;
            while (index < text.Length && IsEnd(text[index])) index++;
            var isFullWidth = FullWidthEnds.Contains(text[index - 1]);
            while (index < text.Length && IsClosing(text, index)) index++;
            var next = index;
            while (next < text.Length && char.IsWhiteSpace(text[next])) next++;
            if (next >= text.Length) break;
            if (next == index && !isFullWidth) continue;
            if (!isFullWidth && Continues(text, first, next)) continue;
            starts.Add(next);
            index = next;
        }
        return starts;
    }

    private static bool Continues(string text, int end, int next)
    {
        var begins = next;
        while (begins < text.Length && IsOpening(text[begins])) begins++;
        if (begins < text.Length && char.IsLower(text[begins])) return true;
        if (text[end] != '.' || end + 1 < text.Length && IsEnd(text[end + 1])) return false;

        var start = end;
        while (start > 0 && (char.IsLetter(text[start - 1]) || text[start - 1] == '.')) start--;
        var word = text[start..end];
        if (word.Length == 0) return false;
        return Abbreviations.Contains(word) || word.Length == 1 && char.IsUpper(word[0]) && word != "I";
    }

    private static bool IsEnd(char character) => Ends.Contains(character) || FullWidthEnds.Contains(character);

    private static bool IsClosing(string text, int index) => text[index] switch
    {
        '"' or '\'' or FlowText.Picture => true,
        var character => char.GetUnicodeCategory(character) is UnicodeCategory.ClosePunctuation or UnicodeCategory.FinalQuotePunctuation
            || character is '“' or '«' && (index + 1 >= text.Length || char.IsWhiteSpace(text[index + 1]))
    };

    private static bool IsOpening(char character) =>
        character is '"' or '\'' or '¿' or '¡'
        || char.GetUnicodeCategory(character) is UnicodeCategory.OpenPunctuation or UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.DashPunctuation;
}
