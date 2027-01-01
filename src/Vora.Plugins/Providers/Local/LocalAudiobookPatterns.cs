namespace Vora.Plugins.Providers.Local;

public static class LocalAudiobookPatterns
{
    public const string AuthorThenTitle =
        @"^(?<Author>[^/]+)/(?<Title>[^/]+?)(?:,\s*Book\s+(?<SeriesIndex>\d+(?:\.\d+)?))?(?:\s+-\s+(?<Narrator>(?:(?!\s-\s)[^/])+))?/[^/]+$";

    public const string AuthorThenNumberedTitle =
        @"^(?<Author>[^/]+)/(?=(?:Book|Vol\.?|Volume)\s*\d|\d{4}\s*-\s|[^/]*\{[^}/]+\}/)(?:(?:Book|Vol\.?|Volume)\s*(?<SeriesIndex>\d+(?:\.\d+)?)\s*-\s*)?(?:(?<Year>\d{4})\s*-\s*)?(?<Title>[^/{]+?)(?:\s*\{(?<Narrator>[^}]+)\})?/[^/]+$";

    public const string AuthorThenSeriesThenTitle =
        @"^(?:[^/]+/)*?(?<Author>[^/]+)/(?<Series>[^/]+)/(?:(?:(?:Book|Vol\.?|Volume)\s*(?<SeriesIndex>\d+(?:\.\d+)?)|(?<SeriesIndex>\d{1,3}(?:\.\d+)?))\s*-\s*)?(?:(?<Year>\d{4})\s*-\s*)?(?<Title>[^/{]+?)(?:\s*\{(?<Narrator>[^}]+)\})?/[^/]+$";

    public const string AuthorAndTitleInOneName =
        @"^(?<Author>[^/]+?)\s+-\s+(?<Title>[^/]+?)(?:/[^/]+|\.[^./]+)$";

    public const string TitleOnly =
        @"^(?<Title>[^/]+?)(?:/[^/]+|\.[^./]+)$";

    public static readonly IReadOnlyList<string> Automatic =
    [
        AuthorThenNumberedTitle,
        AuthorThenTitle,
        AuthorThenSeriesThenTitle,
        AuthorAndTitleInOneName,
        TitleOnly
    ];
}
