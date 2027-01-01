namespace Vora.Application.Books.Stats;

public static class ReadingStats
{
    public const int LongestRanking = 5;
    public const int MostTitles = 60;

    private static readonly TimeSpan SameRead = TimeSpan.FromDays(1);

    public static ReadingStatsVM Build(IEnumerable<FinishedRead> finished, int? year, TimeZoneInfo zone)
    {
        var reads = OncePerWork(finished).Select(read => new DatedRead(read, LocalDay(read.FinishedAt, zone))).ToList();
        var wanted = reads.Where(read => year == null || read.Day.Year == year).OrderByDescending(read => read.Read.FinishedAt).ThenBy(read => read.Read.Id).ToList();
        var books = wanted.Where(read => read.Read.Kind != ReadingKind.Comic).Select(read => read.Read).ToList();
        return new ReadingStatsVM
        {
            Year = year,
            Years = reads.Select(read => read.Day.Year).Distinct().OrderDescending().ToList(),
            Books = Count(wanted, ReadingKind.EBook),
            Audiobooks = Count(wanted, ReadingKind.Audiobook),
            Comics = Count(wanted, ReadingKind.Comic),
            AudiobookSeconds = wanted.Where(read => read.Read.Kind == ReadingKind.Audiobook).Sum(read => read.Read.LengthSeconds ?? 0),
            Pages = wanted.Where(read => read.Read.Kind != ReadingKind.Audiobook).Sum(read => read.Read.PageCount ?? 0),
            Periods = Periods(wanted, year),
            Authors = Ranking(books.Select(read => BookNames.SplitPeople(read.Authors))),
            Genres = Ranking(books.Select(read => (IReadOnlyList<string>)(read.Genres ?? []))),
            ComicSeries = Ranking(wanted.Select(read => (IReadOnlyList<string>)(read.Read.ComicSeries is { } series ? [series] : []))),
            TotalTitles = wanted.Count,
            Titles = wanted.Take(MostTitles).Select(read => Describe(read.Read)).ToList()
        };
    }

    private static List<FinishedRead> OncePerWork(IEnumerable<FinishedRead> finished)
    {
        var kept = new List<FinishedRead>();
        foreach (var group in finished.GroupBy(read => read.WorkId ?? read.Id))
        {
            FinishedRead? last = null;
            foreach (var read in group.OrderBy(read => read.FinishedAt).ThenBy(read => read.Id))
            {
                if (last == null || last.MediaItemId == read.MediaItemId || read.FinishedAt - last.FinishedAt > SameRead)
                {
                    kept.Add(read);
                    last = read;
                    continue;
                }
                if (read.Progress <= last.Progress) continue;
                kept[^1] = read;
                last = read;
            }
        }
        return kept;
    }

    private static List<ReadingPeriodVM> Periods(List<DatedRead> reads, int? year)
    {
        if (year is { } wanted) return Enumerable.Range(1, 12).Select(month => Period(reads.Where(read => read.Day.Month == month).ToList(), wanted, month)).ToList();
        if (reads.Count == 0) return [];

        var first = reads.Min(read => read.Day.Year);
        return Enumerable.Range(first, reads.Max(read => read.Day.Year) - first + 1)
            .Select(each => Period(reads.Where(read => read.Day.Year == each).ToList(), each, null))
            .ToList();
    }

    private static ReadingPeriodVM Period(List<DatedRead> reads, int year, int? month) => new()
    {
        Year = year,
        Month = month,
        Books = Count(reads, ReadingKind.EBook),
        Audiobooks = Count(reads, ReadingKind.Audiobook),
        Comics = Count(reads, ReadingKind.Comic)
    };

    private static List<ReadingCountVM> Ranking(IEnumerable<IReadOnlyList<string>> namesPerTitle) =>
        namesPerTitle
            .SelectMany(names => names.Distinct(StringComparer.OrdinalIgnoreCase))
            .GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ReadingCountVM { Name = group.First(), Titles = group.Count() })
            .OrderByDescending(entry => entry.Titles)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .Take(LongestRanking)
            .ToList();

    private static FinishedTitleVM Describe(FinishedRead read) => new()
    {
        Id = read.Id,
        MediaItemId = read.MediaItemId,
        Kind = read.Kind,
        Title = read.Title,
        Authors = read.Authors,
        CoverUrl = read.CoverUrl,
        FinishedAt = read.FinishedAt
    };

    private static int Count(List<DatedRead> reads, ReadingKind kind) => reads.Count(read => read.Read.Kind == kind);

    private static DateOnly LocalDay(DateTime finishedAt, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(finishedAt, DateTimeKind.Utc), zone));

    private sealed record DatedRead(FinishedRead Read, DateOnly Day);
}
