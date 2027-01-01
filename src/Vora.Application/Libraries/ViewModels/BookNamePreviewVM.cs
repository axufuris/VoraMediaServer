namespace Vora.Application.Libraries.ViewModels;

public enum BookNameOutcome
{
    Pattern,
    Automatic,
    TitleOnly
}

public class BookNamePreviewFileVM
{
    public required string Path { get; set; }
    public BookNameOutcome Outcome { get; set; }
    public required string Title { get; set; }
    public string? Author { get; set; }
    public string? Narrator { get; set; }
    public string? Series { get; set; }
    public string? Number { get; set; }
    public int? Year { get; set; }
}

public class BookNamePreviewVM
{
    public string? PatternProblem { get; set; }
    public int TitlesFound { get; set; }
    public bool MoreFilesThanChecked { get; set; }
    public int ReadByPattern { get; set; }
    public int ReadAutomatically { get; set; }
    public int TitleOnly { get; set; }
    public int? AutomaticReadsDifferently { get; set; }
    public List<BookNamePreviewFileVM> Files { get; set; } = new();
}
