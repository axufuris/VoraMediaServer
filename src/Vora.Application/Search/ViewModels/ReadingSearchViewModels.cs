namespace Vora.Application.Search.ViewModels;

public enum ComicSearchResultKind
{
    Series,
    Issue
}

public class ComicSearchResultVM
{
    public Guid Id { get; set; }
    public ComicSearchResultKind Kind { get; set; }
    public Guid SeriesId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? StoryTitle { get; set; }
    public string? CoverUrl { get; set; }
    public int? Year { get; set; }
    public string? Publisher { get; set; }
    public int Issues { get; set; }
    public int Unread { get; set; }
    public double Progress { get; set; }
    public bool IsFinished { get; set; }
    public bool HidesSpoilers { get; set; }
}

public class BookPersonSearchResultVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public List<string> Roles { get; set; } = [];
    public Guid LibraryId { get; set; }
    public string LibraryType { get; set; } = string.Empty;
    public int Titles { get; set; }
}
