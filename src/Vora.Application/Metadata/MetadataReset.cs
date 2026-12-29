using Vora.Application.Analysis;
using Vora.Application.Artwork;
using Vora.Application.Media;
using Vora.Domain.Entities.Media;
using Vora.Plugins.Providers.Local;

namespace Vora.Application.Metadata;

public static class MetadataReset
{
    public static void ClearTitle(MediaItem title, string? fileTitle, int? fileYear, IReadOnlySet<string> uploadedArtwork)
    {
        ClearLookedUp(title, uploadedArtwork);

        if (!string.IsNullOrWhiteSpace(fileTitle)) Unless(title, nameof(title.Title), () => title.Title = fileTitle.Trim());
        Unless(title, nameof(title.SortTitle), () => title.SortTitle = null);
        Unless(title, nameof(title.OriginalTitle), () => title.OriginalTitle = null);
        Unless(title, nameof(title.ReleaseDate), () => title.ReleaseDate = fileYear is int year ? new DateOnly(year, 1, 1) : null);

        switch (title)
        {
            case Movie movie:
                Unless(movie, nameof(movie.Budget), () => movie.Budget = null);
                Unless(movie, nameof(movie.Revenue), () => movie.Revenue = null);
                Unless(movie, nameof(movie.TheatricalReleaseDate), () => movie.TheatricalReleaseDate = null);
                Unless(movie, nameof(movie.DigitalReleaseDate), () => movie.DigitalReleaseDate = null);
                break;
            case TvShow show:
                ForgetAiring(show);
                show.UpcomingEpisodesJson = "[]";
                show.Networks.Clear();
                break;
        }
    }

    public static void ClearSeason(Season season, IReadOnlySet<string> uploadedArtwork)
    {
        ClearLookedUp(season, uploadedArtwork);

        var name = SeasonNames.Default(season.SeasonNumber);
        Unless(season, nameof(season.Title), () => season.Title = name);
        Unless(season, nameof(season.SortTitle), () => season.SortTitle = name);
        Unless(season, nameof(season.OriginalTitle), () => season.OriginalTitle = name);
        Unless(season, nameof(season.ReleaseDate), () => season.ReleaseDate = null);
        Unless(season, nameof(season.VoteAverage), () => season.VoteAverage = null);
    }

    public static void ForgetShowMatch(TvShow show, IReadOnlySet<string> uploadedArtwork)
    {
        ForgetLookedUp(show, uploadedArtwork);

        Unless(show, nameof(show.OriginalTitle), () => show.OriginalTitle = null);
        Unless(show, nameof(show.ReleaseDate), () => show.ReleaseDate = null);
        ForgetAiring(show);
        show.UpcomingEpisodesJson = "[]";
        Unless(show, nameof(show.Networks), () => show.Networks.Clear());
    }

    public static void ForgetMovieMatch(Movie movie, IReadOnlySet<string> uploadedArtwork)
    {
        ForgetLookedUp(movie, uploadedArtwork);

        Unless(movie, nameof(movie.OriginalTitle), () => movie.OriginalTitle = null);
        Unless(movie, nameof(movie.Budget), () => movie.Budget = null);
        Unless(movie, nameof(movie.Revenue), () => movie.Revenue = null);
        Unless(movie, nameof(movie.TheatricalReleaseDate), () => movie.TheatricalReleaseDate = null);
        Unless(movie, nameof(movie.DigitalReleaseDate), () => movie.DigitalReleaseDate = null);
        Unless(movie, MarkerLock.Field, () => movie.OnlineMarkersCheckedAt = null);
    }

    public static void ForgetSeasonMatch(Season season, IReadOnlySet<string> uploadedArtwork)
    {
        ForgetMatch(season, null, uploadedArtwork);

        var name = SeasonNames.Default(season.SeasonNumber);
        Unless(season, nameof(season.Title), () => season.Title = name);
        Unless(season, nameof(season.SortTitle), () => season.SortTitle = name);
        Unless(season, nameof(season.OriginalTitle), () => season.OriginalTitle = name);
        Unless(season, nameof(season.EpisodeCount), () => season.EpisodeCount = null);
        Unless(season, nameof(season.VoteAverage), () => season.VoteAverage = null);
    }

    public static void ForgetEpisodeMatch(Episode episode, string fileTitle, DateOnly? fileAirDate, IReadOnlySet<string> uploadedArtwork)
    {
        ForgetMatch(episode, fileAirDate, uploadedArtwork);

        Unless(episode, nameof(episode.Title), () => episode.Title = fileTitle);
        Unless(episode, nameof(episode.SortTitle), () => episode.SortTitle = fileTitle);
        Unless(episode, nameof(episode.OriginalTitle), () => episode.OriginalTitle = fileTitle);
        Unless(episode, MarkerLock.Field, () => episode.OnlineMarkersCheckedAt = null);
    }

    public static void TakeShowRating(MediaItem child, string? showRating)
    {
        if (child.ContentRating == null || ContentRatingLabels.IsUnrated(showRating)) return;

        Unless(child, nameof(child.ContentRating), () =>
        {
            child.ContentRating = null;
            child.LastOverlayGeneratedAt = null;
        });
    }

    public static string UnmatchedEpisodeTitle(EpisodePlacement? placement, string showTitle, Episode episode) =>
        EpisodeTitleFallback.Or(placement?.Title, ShowFolderTitle.OfEpisodeFile(FileOf(episode)) ?? showTitle, episode.Season.SeasonNumber, episode.EpisodeNumber, episode.EndEpisodeNumber);

    private static string? FileOf(Episode episode) =>
        episode.MediaParts.Select(part => part.FilePath).FirstOrDefault(file => !string.IsNullOrWhiteSpace(file));

    public static EpisodePlacement? PlacementOf(Episode episode, EpisodeFileNames names)
    {
        var path = FileOf(episode);
        return path == null
            ? null
            : names.Place(Path.GetFileNameWithoutExtension(path), Path.GetFileName(Path.GetDirectoryName(path)), () => null);
    }

    private static void ForgetMatch(MediaItem item, DateOnly? releaseDate, IReadOnlySet<string> uploadedArtwork)
    {
        item.TmdbId = null;
        item.TvdbId = null;
        item.ImdbId = null;

        ForgetLookedUp(item, uploadedArtwork);
        Unless(item, nameof(item.ReleaseDate), () => item.ReleaseDate = releaseDate);
    }

    private static void ForgetLookedUp(MediaItem item, IReadOnlySet<string> uploadedArtwork)
    {
        var drawnFrom = OverlayFacts(item);

        if (!KeptAcrossAMatch(item.OriginalPosterUrl ?? item.PosterUrl, uploadedArtwork))
        {
            Unless(item, nameof(item.PosterUrl), () =>
            {
                item.PosterUrl = null;
                item.OriginalPosterUrl = null;
                item.LastOverlayGeneratedAt = null;
            });
        }
        if (!KeptAcrossAMatch(item.BackgroundUrl, uploadedArtwork)) Unless(item, nameof(item.BackgroundUrl), () => item.BackgroundUrl = null);
        if (!KeptAcrossAMatch(item.LogoUrl, uploadedArtwork)) Unless(item, nameof(item.LogoUrl), () => item.LogoUrl = null);

        Unless(item, nameof(item.Overview), () => item.Overview = null);
        Unless(item, nameof(item.Tagline), () => item.Tagline = null);
        Unless(item, nameof(item.Status), () => item.Status = null);
        Unless(item, nameof(item.HomePage), () => item.HomePage = null);
        Unless(item, nameof(item.Keywords), () => item.Keywords = null);
        Unless(item, nameof(item.OriginalLanguage), () => item.OriginalLanguage = null);
        Unless(item, nameof(item.IsAdult), () => item.IsAdult = false);
        Unless(item, nameof(item.Genres), () => item.Genres.Clear());
        item.ProductionCompanies.Clear();
        item.OriginCountries.Clear();
        Unless(item, nameof(item.ThirdPartyRating1), () =>
        {
            item.ThirdPartyRating1 = null;
            item.ThirdPartyRating1Name = null;
        });
        Unless(item, nameof(item.ThirdPartyRating2), () =>
        {
            item.ThirdPartyRating2 = null;
            item.ThirdPartyRating2Name = null;
        });
        item.RatingsCheckedAt = null;
        item.LastMetadataRefresh = null;
        item.FullyRefreshedAt = null;

        if (OverlayFacts(item) != drawnFrom) item.LastOverlayGeneratedAt = null;
    }

    private static (string?, decimal?, string?, decimal?, string?) OverlayFacts(MediaItem item) =>
        (item.ContentRating, item.ThirdPartyRating1, item.ThirdPartyRating1Name, item.ThirdPartyRating2, item.ThirdPartyRating2Name);

    private static void ForgetAiring(TvShow show)
    {
        Unless(show, nameof(show.TvType), () => show.TvType = null);
        Unless(show, nameof(show.InProduction), () => show.InProduction = null);
        Unless(show, nameof(show.NumberOfSeasons), () => show.NumberOfSeasons = null);
        Unless(show, nameof(show.NumberOfEpisodes), () => show.NumberOfEpisodes = null);
        Unless(show, nameof(show.LastAirDate), () => show.LastAirDate = null);
        Unless(show, nameof(show.NextAirDate), () => show.NextAirDate = null);
        Unless(show, nameof(show.LastEpisodeToAirName), () => show.LastEpisodeToAirName = null);
        Unless(show, nameof(show.NextEpisodeToAirName), () => show.NextEpisodeToAirName = null);
    }

    public static void ClearEpisode(Episode episode, string fileTitle, DateOnly? fileAirDate, IReadOnlySet<string> uploadedArtwork)
    {
        ClearLookedUp(episode, uploadedArtwork);

        Unless(episode, nameof(episode.Title), () => episode.Title = fileTitle);
        Unless(episode, nameof(episode.SortTitle), () => episode.SortTitle = fileTitle);
        Unless(episode, nameof(episode.OriginalTitle), () => episode.OriginalTitle = fileTitle);
        Unless(episode, nameof(episode.ReleaseDate), () => episode.ReleaseDate = fileAirDate);
    }

    private static void ClearLookedUp(MediaItem item, IReadOnlySet<string> uploadedArtwork)
    {
        Unless(item, nameof(item.Overview), () => item.Overview = null);
        Unless(item, nameof(item.Tagline), () => item.Tagline = null);
        Unless(item, nameof(item.OriginalLanguage), () => item.OriginalLanguage = null);
        Unless(item, nameof(item.Status), () => item.Status = null);
        Unless(item, nameof(item.HomePage), () => item.HomePage = null);
        Unless(item, nameof(item.IsAdult), () => item.IsAdult = false);
        Unless(item, nameof(item.TmdbId), () => item.TmdbId = null);
        Unless(item, nameof(item.ImdbId), () => item.ImdbId = null);
        Unless(item, nameof(item.TvdbId), () => item.TvdbId = null);
        Unless(item, nameof(item.ThirdPartyRating1), () =>
        {
            item.ThirdPartyRating1 = null;
            item.ThirdPartyRating1Name = null;
        });
        Unless(item, nameof(item.ThirdPartyRating2), () =>
        {
            item.ThirdPartyRating2 = null;
            item.ThirdPartyRating2Name = null;
        });
        item.RatingsCheckedAt = null;

        if (!IsUploaded(item.OriginalPosterUrl ?? item.PosterUrl, uploadedArtwork))
        {
            Unless(item, nameof(item.PosterUrl), () =>
            {
                item.PosterUrl = null;
                item.OriginalPosterUrl = null;
            });
        }
        if (!IsUploaded(item.BackgroundUrl, uploadedArtwork)) Unless(item, nameof(item.BackgroundUrl), () => item.BackgroundUrl = null);
        if (!IsUploaded(item.LogoUrl, uploadedArtwork)) Unless(item, nameof(item.LogoUrl), () => item.LogoUrl = null);

        Unless(item, nameof(item.Genres), () => item.Genres.Clear());
        item.ProductionCompanies.Clear();
        item.OriginCountries.Clear();

        item.LastMetadataRefresh = null;
        item.FullyRefreshedAt = null;
        item.LastOverlayGeneratedAt = null;
    }

    private static bool IsUploaded(string? url, IReadOnlySet<string> uploadedArtwork) =>
        url != null && uploadedArtwork.Contains(url);

    private static bool KeptAcrossAMatch(string? url, IReadOnlySet<string> uploadedArtwork) =>
        url == null || IsUploaded(url, uploadedArtwork) || LocalArtworkAddress.Is(url);

    private static void Unless(MediaItem item, string field, Action clear)
    {
        if (!item.IsLocked(field)) clear();
    }
}
