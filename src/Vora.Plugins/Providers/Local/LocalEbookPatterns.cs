namespace Vora.Plugins.Providers.Local;

public static class LocalEbookPatterns
{
    public const string AuthorThenSeriesThenNumberedTitle =
        @"^(?<Author>[^/]+)/(?<Series>[^/]+)/(?:(?:Book|Vol\.?|Volume)\s*)?#?(?<SeriesIndex>\d{1,3}(?:\.\d+)?)\s*(?:-|\.\s)\s*(?<FileTitle>[^/]+)$";

    public const string FolderAndName =
        @"^(?<Author>[^/]+)/(?<Title>[^/]+)/(?:(?:[^/\[]*?\s-\s)?\[(?<Series>[^\]/]*?)\s+(?<SeriesIndex>\d+(?:\.\d+)?)\]\s*-\s*(?<FileTitle>[^/]+?)|[^/\[]*?\s-\s\[(?<Series>[^\]/]+)\]\s*-\s*(?<FileTitle>[^/]+?)|[^/]*?\s-\s(?<Series>[A-Za-z][^/]*?)\s(?<SeriesIndex>\d+(?:\.\d+)?)\s-\s(?<FileTitle>[^/]+?)|(?<FileTitle>[^/]+?))$";

    public const string AuthorAndSeriesInName =
        @"^(?:[^/]+/)*(?<Author>[^/\[]+?)\s+-\s+(?:\[(?<Series>[^\]/]*?)\s+(?<SeriesIndex>\d+(?:\.\d+)?)\]|(?<Series>[A-Za-z][^/]*?)\s(?<SeriesIndex>\d+(?:\.\d+)?))\s*-\s*(?<FileTitle>[^/]+)$";

    public const string AuthorFolder =
        @"^(?<Author>[^/]+)/(?:(?:[^/\[]*?\s-\s)?\[(?<Series>[^\]/]*?)\s+(?<SeriesIndex>\d+(?:\.\d+)?)\]\s*-\s*(?<FileTitle>[^/]+?)|[^/\[]*?\s-\s\[(?<Series>[^\]/]+)\]\s*-\s*(?<FileTitle>[^/]+?)|[^/]*?\s-\s(?<Series>[A-Za-z][^/]*?)\s(?<SeriesIndex>\d+(?:\.\d+)?)\s-\s(?<FileTitle>[^/]+?)|(?<FileTitle>[^/]+?))$";

    public const string AuthorAndTitleInName =
        @"^(?<Author>[^/]+?)\s+-\s+(?<FileTitle>[^/]+)$";

    public const string NameOnly =
        @"^(?:[^/]+/)*(?<FileTitle>[^/]+)$";

    public static readonly IReadOnlyList<string> Automatic =
    [
        AuthorThenSeriesThenNumberedTitle,
        FolderAndName,
        AuthorFolder,
        AuthorAndSeriesInName,
        AuthorAndTitleInName,
        NameOnly
    ];
}
