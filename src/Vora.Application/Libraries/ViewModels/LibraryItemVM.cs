using System.Linq.Expressions;
using Vora.Application.Media;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Libraries.ViewModels;

public class LibraryItemVM
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? SortTitle { get; set; }
    public string? Overview { get; set; }
    public DateOnly? ReleaseDate { get; set; }
    public DateTime AddedAt { get; set; }
    public DateTime? LastContentAddedAt { get; set; }
    public string Type { get; set; } = string.Empty;
    public string? PosterUrl { get; set; }
    public string? BackgroundUrl { get; set; }
    public string? LogoUrl { get; set; }
    public string? ContentRating { get; set; }
    public string? Resolution { get; set; }
    public int? DurationSeconds { get; set; }
    public int? NumberOfSeasons { get; set; }
    public string? TvShowTitle { get; set; }
    public string? Artist { get; set; }
    public int? SeasonNumber { get; set; }
    public string? SeasonName { get; set; }
    public int? EpisodeNumber { get; set; }
    public int? EndEpisodeNumber { get; set; }
    public string? Edition { get; set; }
    public Guid LibraryId { get; set; }
    public decimal? TimelineOrder { get; set; }
    public bool IsPlayed { get; set; }
    public int? UnplayedItemCount { get; set; }
    public decimal? ServerAdminRating { get; set; }
    public decimal? ThirdPartyRating1 { get; set; }
    public string? ThirdPartyRating1Name { get; set; }
    public decimal? ThirdPartyRating2 { get; set; }
    public string? ThirdPartyRating2Name { get; set; }
    public decimal? MyRating { get; set; }
    public Guid? TrailerId { get; set; }
    public List<string> Genres { get; set; } = new();
    public List<string>? Networks { get; set; }
    public List<Guid>? PersonIds { get; set; }

    public static Expression<Func<MediaItem, LibraryItemVM>> ProjectionFor(Guid? profileId, IQueryable<UserMediaState> states, IQueryable<UserMediaRating> ratings) =>
        Projection
            .Assign(vm => vm.IsPlayed, TitleWatchState.IsPlayed(profileId, states))
            .Assign(vm => vm.UnplayedItemCount, TitleWatchState.EpisodesLeft(profileId, states))
            .Assign(vm => vm.MyRating, TitleWatchState.Rating(profileId, ratings))
            .Assign(vm => vm.TrailerId, TitleTrailer.For(profileId, states));

    public static Expression<Func<MediaItem, List<string>?>> NetworkNames(IQueryable<TvShow> shows) =>
        item => shows.Where(s => s.Id == item.Id).SelectMany(s => s.Networks).Select(n => n.Name).Distinct().OrderBy(n => n).ToList();

    public static Expression<Func<MediaItem, LibraryItemVM>> Projection => WithoutVersions.Assign(vm => vm.Resolution, BestVersion.Resolution);

    private static Expression<Func<MediaItem, LibraryItemVM>> WithoutVersions =>
        item => new LibraryItemVM
        {
            Id = item.Id,
            Title = item.Title,
            SortTitle = item.SortTitle,
            Overview = item.Overview,
            Type = item is Movie ? "Movie"
                : item is TvShow ? "TvShow"
                : item is Season ? "Season"
                : item is Episode ? "Episode"
                : item is Track ? "Track"
                : "Unknown",
            // Episodes in a list use their season's poster (falling back to the
            // show's) rather than the 16:9 still — the still only belongs on the
            // season/episode detail pages.
            PosterUrl = item is Episode
                ? (((Episode)item).Season.TvShow.PosterUrl ?? ((Episode)item).Season.PosterUrl)
                : (item.PosterUrl ?? (item is Season ? ((Season)item).TvShow.PosterUrl : null)),
            BackgroundUrl = item.BackgroundUrl ?? (item is Season ? ((Season)item).TvShow.BackgroundUrl : null),
            LogoUrl = item is Episode
                ? ((Episode)item).Season.TvShow.LogoUrl
                : (item is Season ? ((Season)item).TvShow.LogoUrl : item.LogoUrl),
            ContentRating = item.ContentRating,
            DurationSeconds = item.MediaParts.FirstOrDefault() != null && item.MediaParts.FirstOrDefault()!.Duration.HasValue
                ? (int?)item.MediaParts.FirstOrDefault()!.Duration!.Value.TotalSeconds
                : null,
            ReleaseDate = item.ReleaseDate,
            AddedAt = item.AddedAt,
            LastContentAddedAt = item.LastContentAddedAt,
            IsPlayed = false,
            UnplayedItemCount = null,
            ServerAdminRating = item.ServerAdminRating,
            ThirdPartyRating1 = item.ThirdPartyRating1,
            ThirdPartyRating1Name = item.ThirdPartyRating1Name,
            ThirdPartyRating2 = item.ThirdPartyRating2,
            ThirdPartyRating2Name = item.ThirdPartyRating2Name,
            NumberOfSeasons = item is TvShow ? ((TvShow)item).Seasons.Count(s => s.MissingSince == null) : (int?)null,
            TvShowTitle = item is Season ? ((Season)item).TvShow.Title
                : item is Episode ? ((Episode)item).Season.TvShow.Title
                : null,
            SeasonNumber = item is Season ? ((Season)item).SeasonNumber
                : item is Episode ? ((Episode)item).Season.SeasonNumber
                : (int?)null,
            SeasonName = item.Library != null && !item.Library.UseSeasonTitles ? null
                : item is Season ? item.Title
                : item is Episode ? ((Episode)item).Season.Title
                : null,
            EpisodeNumber = item is Episode ? ((Episode)item).EpisodeNumber : (int?)null,
            EndEpisodeNumber = item is Episode ? ((Episode)item).EndEpisodeNumber : null,
            Artist = item is Track ? ((Track)item).Artist : null,
            Edition = item is Movie ? item.Edition : null,
            Genres = item.Genres.Select(g => g.Name).ToList()
        };
}
