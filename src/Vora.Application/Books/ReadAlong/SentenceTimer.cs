namespace Vora.Application.Books.ReadAlong;

internal sealed record TimedSentence(int Page, string Id, double Begin, double End);

internal sealed record TimedBook(IReadOnlyList<TimedSentence> Sentences, double TextCovered, double AudioCovered);

internal static class SentenceTimer
{
    private const double SecondsPerWord = 0.38;
    private const double LongestPause = 4;
    private const double FastestWord = 0.12;
    private const double SlowestWord = 1;
    private const double LeastMatched = 0.4;
    private const int MostGuessedSentences = 6;

    public static TimedBook Time(IReadOnlyList<BookPageSentences> pages, IReadOnlyList<SpokenWord> spoken, CancellationToken cancellationToken = default)
    {
        var lines = new List<Line>();
        var words = new List<string>();
        for (var page = 0; page < pages.Count; page++)
        {
            foreach (var sentence in pages[page].Sentences)
            {
                var first = words.Count;
                words.AddRange(SpokenText.Words(sentence.Text).Select(word => word.Key));
                lines.Add(new Line(page, sentence.Id, first, words.Count - first));
            }
        }

        var matches = WordMatcher.Match(words, spoken.Select(word => word.Key).ToList(), cancellationToken);
        foreach (var line in lines) Place(line, matches, spoken);
        KeepInOrder(lines);
        GuessBetween(lines);

        var timed = lines.Where(line => line.IsTimed).ToList();
        var covered = spoken.Count == 0 ? 0 : (double)matches.Count(match => match != WordMatcher.NoMatch) / spoken.Count;
        return new TimedBook(
            timed.Select(line => new TimedSentence(line.Page, line.Id, line.Begin, line.End)).ToList(),
            words.Count == 0 ? 0 : (double)timed.Sum(line => line.Count) / words.Count,
            covered);
    }

    private static void Place(Line line, int[] matches, IReadOnlyList<SpokenWord> spoken)
    {
        var (bestFrom, bestTo, bestCount) = (0, 0, 0);
        var (from, last, count) = (-1, -1, 0);
        for (var index = line.First; index < line.First + line.Count; index++)
        {
            if (matches[index] == WordMatcher.NoMatch) continue;
            if (last >= 0 && spoken[matches[index]].Begin - spoken[matches[last]].End > LongestPause + (index - last - 1) * SlowestWord) (from, count) = (-1, 0);
            if (from < 0) from = index;
            last = index;
            count++;
            if (count > bestCount) (bestFrom, bestTo, bestCount) = (from, last, count);
        }
        if (bestCount == 0 || bestCount < line.Count * LeastMatched) return;

        line.Begin = Math.Max(0, spoken[matches[bestFrom]].Begin - (bestFrom - line.First) * SecondsPerWord);
        line.End = spoken[matches[bestTo]].End + (line.First + line.Count - 1 - bestTo) * SecondsPerWord;
        line.FirstHeard = spoken[matches[bestFrom]].Begin;
        line.LastHeard = spoken[matches[bestTo]].End;
        line.IsTimed = true;
    }

    private static void KeepInOrder(List<Line> lines)
    {
        Line? before = null;
        foreach (var line in lines.Where(line => line.IsTimed))
        {
            if (before is not null)
            {
                if (line.Begin < before.LastHeard) line.Begin = Math.Min(before.LastHeard, line.FirstHeard);
                if (before.End > line.Begin) before.End = Math.Max(before.Begin, line.Begin);
            }
            before = line;
        }
    }

    private static void GuessBetween(List<Line> lines)
    {
        for (var index = 1; index < lines.Count; index++)
        {
            if (lines[index].IsTimed || !lines[index - 1].IsTimed) continue;
            var to = index;
            while (to < lines.Count && !lines[to].IsTimed) to++;
            if (to == lines.Count) return;

            var missing = lines[index..to];
            var count = missing.Sum(line => line.Count);
            var (begin, seconds) = (lines[index - 1].End, lines[to].Begin - lines[index - 1].End);
            if (missing.Count <= MostGuessedSentences && seconds >= count * FastestWord && seconds <= LongestPause + count * SlowestWord)
            {
                foreach (var line in missing)
                {
                    line.Begin = begin;
                    line.End = begin += seconds * line.Count / count;
                    line.IsTimed = true;
                }
            }
            index = to;
        }
    }

    private sealed class Line(int page, string id, int first, int count)
    {
        public int Page { get; } = page;
        public string Id { get; } = id;
        public int First { get; } = first;
        public int Count { get; } = Math.Max(1, count);
        public double Begin { get; set; }
        public double End { get; set; }
        public double FirstHeard { get; set; }
        public double LastHeard { get; set; }
        public bool IsTimed { get; set; }
    }
}
