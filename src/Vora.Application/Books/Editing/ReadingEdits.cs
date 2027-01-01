using Vora.Domain.Enums;

namespace Vora.Application.Books.Editing;

public class BookEdits
{
    public string Title { get; set; } = string.Empty;
    public string? SortTitle { get; set; }
    public string? Subtitle { get; set; }
    public string? Overview { get; set; }
    public List<string> Authors { get; set; } = [];
    public List<string> Narrators { get; set; } = [];
    public string? SeriesName { get; set; }
    public decimal? SeriesPosition { get; set; }
    public string? Publisher { get; set; }
    public DateOnly? ReleaseDate { get; set; }
    public string? Language { get; set; }
    public string? AgeRating { get; set; }
    public List<string> Genres { get; set; } = [];
    public string? CoverUrl { get; set; }
    public List<string> LockedFields { get; set; } = [];
}

public class ComicSeriesEdits
{
    public string Title { get; set; } = string.Empty;
    public string? SortTitle { get; set; }
    public string? Overview { get; set; }
    public string? Publisher { get; set; }
    public DateOnly? ReleaseDate { get; set; }
    public string? AgeRating { get; set; }
    public ComicDirection? Direction { get; set; }
    public string? CoverUrl { get; set; }
    public List<string> LockedFields { get; set; } = [];
}

public class ComicIssueEdits
{
    public string Title { get; set; } = string.Empty;
    public string? SortTitle { get; set; }
    public string? StoryTitle { get; set; }
    public string? Overview { get; set; }
    public string? Publisher { get; set; }
    public DateOnly? ReleaseDate { get; set; }
    public string? AgeRating { get; set; }
    public ComicDirection? Direction { get; set; }
    public List<ComicCreditEdit> Credits { get; set; } = [];
    public List<string> Genres { get; set; } = [];
    public string? CoverUrl { get; set; }
    public List<string> LockedFields { get; set; } = [];
}

public class ComicCreditEdit
{
    public string Role { get; set; } = string.Empty;
    public List<string> Names { get; set; } = [];
}

public class OtherNameVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class KnownNamesVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public List<OtherNameVM> OtherNames { get; set; } = [];
}

public enum NamedKind
{
    BookSeries,
    Person,
    ComicSeries
}

public enum NameChange
{
    Done,
    NotFound,
    InUse,
    NotAllowed
}
