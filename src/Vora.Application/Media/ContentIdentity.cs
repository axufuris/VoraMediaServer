using Vora.Application.Books;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Application.Media;

public static class ContentIdentity
{
    public static string? Compute(
        string type,
        string? tmdbId, string? imdbId, string? tvdbId,
        int? seasonNumber, int? episodeNumber,
        string? seriesTmdbId, string? seriesImdbId, string? seriesTvdbId)
    {
        switch (type)
        {
            case "movie":
            case "show":
            {
                var key = PickId(tmdbId, imdbId, tvdbId);
                return key == null ? null : $"{type}:{key}";
            }
            case "season":
            {
                var series = PickId(seriesTmdbId, seriesImdbId, seriesTvdbId);
                return series == null || seasonNumber == null ? null : $"season:{series}:{seasonNumber}";
            }
            case "episode":
            {
                var series = PickId(seriesTmdbId, seriesImdbId, seriesTvdbId);
                return series == null || seasonNumber == null || episodeNumber == null
                    ? null
                    : $"episode:{series}:{seasonNumber}:{episodeNumber}";
            }
            default:
                return null;
        }
    }

    public static string? Compute(ContentIdentitySource source) =>
        source.Type == "book" ? BookKey(source)
        : source.Type == "comic" ? ComicKey(source)
        : source.Type == "comic-series" ? $"comic-series:{source.ComicSeriesKey}"
        : Compute(
            source.Type, source.TmdbId, source.ImdbId, source.TvdbId,
            source.SeasonNumber, source.EpisodeNumber,
            source.SeriesTmdbId, source.SeriesImdbId, source.SeriesTvdbId);

    public static IQueryable<ContentIdentitySource> SelectContentIdentitySource(this IQueryable<MediaItem> items) =>
        items.Select(m => new ContentIdentitySource
        {
            Id = m.Id,
            Type = m is Movie ? "movie"
                : m is TvShow ? "show"
                : m is Season ? "season"
                : m is Episode ? "episode"
                : m is Book ? "book"
                : m is ComicIssue ? "comic"
                : m is ComicSeries ? "comic-series"
                : "other",
            Title = m.Title,
            BookFormat = m is Book ? ((Book)m).Format : null,
            BookAsin = m is Book ? ((Book)m).Asin : null,
            BookIsbn = m is Book ? ((Book)m).Isbn : null,
            BookAuthors = m is Book ? ((Book)m).Authors : null,
            BookNarrators = m is Book ? ((Book)m).Narrators : null,
            ComicSeriesKey = m is ComicIssue ? ((ComicIssue)m).ComicSeries.SeriesKey
                : m is ComicSeries ? ((ComicSeries)m).SeriesKey
                : null,
            ComicIssueKey = m is ComicIssue ? ((ComicIssue)m).IssueKey : null,
            ComicRunYear = m is ComicIssue ? ((ComicIssue)m).ComicRun.StartYear : null,
            ComicRunNumber = m is ComicIssue ? ((ComicIssue)m).ComicRun.VolumeNumber : null,
            ReleaseDate = m.ReleaseDate,
            LibraryId = m.LibraryId,
            TmdbId = m.TmdbId,
            ImdbId = m.ImdbId,
            TvdbId = m.TvdbId,
            SeasonNumber = m is Season ? ((Season)m).SeasonNumber
                : m is Episode ? ((Episode)m).Season.SeasonNumber
                : (int?)null,
            EpisodeNumber = m is Episode ? ((Episode)m).EpisodeNumber : (int?)null,
            SeriesTitle = m is Season ? ((Season)m).TvShow.Title
                : m is Episode ? ((Episode)m).Season.TvShow.Title
                : null,
            SeriesReleaseDate = m is Season ? ((Season)m).TvShow.ReleaseDate
                : m is Episode ? ((Episode)m).Season.TvShow.ReleaseDate
                : null,
            SeriesTmdbId = m is Season ? ((Season)m).TvShow.TmdbId
                : m is Episode ? ((Episode)m).Season.TvShow.TmdbId
                : null,
            SeriesImdbId = m is Season ? ((Season)m).TvShow.ImdbId
                : m is Episode ? ((Episode)m).Season.TvShow.ImdbId
                : null,
            SeriesTvdbId = m is Season ? ((Season)m).TvShow.TvdbId
                : m is Episode ? ((Episode)m).Season.TvShow.TvdbId
                : null
        });

    private static string? BookKey(ContentIdentitySource source)
    {
        if (source.BookFormat == BookFormat.Audiobook && !string.IsNullOrWhiteSpace(source.BookAsin)) return $"audiobook:asin:{source.BookAsin}";
        if (source.BookFormat == BookFormat.EBook && !string.IsNullOrWhiteSpace(source.BookIsbn)) return $"ebook:isbn:{source.BookIsbn}";

        var work = BookNames.WorkKey(source.Title, BookNames.SplitPeople(source.BookAuthors).FirstOrDefault());
        return source.BookFormat == BookFormat.Audiobook
            ? $"audiobook:{work}|{BookNames.Key(source.BookNarrators)}"
            : $"ebook:{work}";
    }

    private static string ComicKey(ContentIdentitySource source) =>
        $"comic:{source.ComicSeriesKey}|{source.ComicRunYear?.ToString() ?? $"v{source.ComicRunNumber}"}|{source.ComicIssueKey}";

    private static string? PickId(string? tmdbId, string? imdbId, string? tvdbId)
    {
        if (!string.IsNullOrWhiteSpace(tmdbId)) return $"tmdb:{tmdbId}";
        if (!string.IsNullOrWhiteSpace(imdbId)) return $"imdb:{imdbId}";
        if (!string.IsNullOrWhiteSpace(tvdbId)) return $"tvdb:{tvdbId}";
        return null;
    }
}

public sealed class ContentIdentitySource
{
    public Guid Id { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public DateOnly? ReleaseDate { get; set; }
    public Guid LibraryId { get; set; }
    public string? TmdbId { get; set; }
    public string? ImdbId { get; set; }
    public string? TvdbId { get; set; }
    public int? SeasonNumber { get; set; }
    public int? EpisodeNumber { get; set; }
    public string? SeriesTitle { get; set; }
    public DateOnly? SeriesReleaseDate { get; set; }
    public string? SeriesTmdbId { get; set; }
    public string? SeriesImdbId { get; set; }
    public string? SeriesTvdbId { get; set; }
    public BookFormat? BookFormat { get; set; }
    public string? BookAsin { get; set; }
    public string? BookIsbn { get; set; }
    public string? BookAuthors { get; set; }
    public string? BookNarrators { get; set; }
    public string? ComicSeriesKey { get; set; }
    public string? ComicIssueKey { get; set; }
    public int? ComicRunYear { get; set; }
    public int? ComicRunNumber { get; set; }
}
