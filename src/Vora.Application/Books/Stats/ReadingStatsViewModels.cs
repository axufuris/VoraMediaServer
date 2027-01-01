namespace Vora.Application.Books.Stats;

public class ReadingStatsVM
{
    public int? Year { get; set; }
    public List<int> Years { get; set; } = [];
    public int Books { get; set; }
    public int Audiobooks { get; set; }
    public int Comics { get; set; }
    public double AudiobookSeconds { get; set; }
    public int Pages { get; set; }
    public int WithoutDate { get; set; }
    public List<ReadingPeriodVM> Periods { get; set; } = [];
    public List<ReadingCountVM> Authors { get; set; } = [];
    public List<ReadingCountVM> Genres { get; set; } = [];
    public List<ReadingCountVM> ComicSeries { get; set; } = [];
    public int TotalTitles { get; set; }
    public List<FinishedTitleVM> Titles { get; set; } = [];
}

public class ReadingPeriodVM
{
    public int Year { get; set; }
    public int? Month { get; set; }
    public int Books { get; set; }
    public int Audiobooks { get; set; }
    public int Comics { get; set; }
}

public class ReadingCountVM
{
    public required string Name { get; set; }
    public int Titles { get; set; }
}

public class FinishedTitleVM
{
    public Guid Id { get; set; }
    public Guid MediaItemId { get; set; }
    public ReadingKind Kind { get; set; }
    public required string Title { get; set; }
    public string? Authors { get; set; }
    public string? CoverUrl { get; set; }
    public DateTime FinishedAt { get; set; }
}
