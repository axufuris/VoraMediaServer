using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Artwork;
using Vora.Application.Media;
using Vora.Application.Posters;
using Vora.Application.Settings;
using Vora.Application.Subtitles;
using Vora.Application.Tasks;
using Vora.Application.Thumbnails;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Media;

public class SeasonDetailsRatingsTests
{
    private static readonly OverlayRatings Show = new(4m, "IMDb", 8.4m, "Rotten Tomatoes", 96m);

    private readonly IMediaRepository _repository = Substitute.For<IMediaRepository>();

    private MediaManager Manager() => new(
        _repository,
        Substitute.For<IClientNotifier>(),
        Substitute.For<ITaskQueueManager>(),
        Substitute.For<Vora.Application.Analysis.OnlineMarkers.IOnlineMarkerManager>(),
        Substitute.For<ISystemSettingsRepository>(),
        [],
        Options.Create(new StoragePathsOptions()),
        Substitute.For<IVideoThumbnailStorageService>(),
        Substitute.For<IArtworkThumbnailService>(),
        Substitute.For<ISubtitlePreExtractionManager>(),
        Substitute.For<Vora.Application.Posters.ISeriesMultiAudioCanvases>(),
        NullLogger<MediaManager>.Instance);

    private static MediaDetailsVM Season(OverlayRatings own, OverlayRatings? show) => Page("Season", own, show);

    private static MediaDetailsVM Page(string type, OverlayRatings own, OverlayRatings? show) => new()
    {
        Id = Guid.NewGuid(),
        Title = "Season 2",
        Type = type,
        ServerAdminRating = own.ServerAdminRating,
        ThirdPartyRating1Name = own.Rating1Name,
        ThirdPartyRating1 = own.Rating1,
        ThirdPartyRating2Name = own.Rating2Name,
        ThirdPartyRating2 = own.Rating2,
        ShowRatings = show
    };

    private async Task<OverlayRatings> ShownAsync(MediaDetailsVM details)
    {
        _repository.GetMediaDetailsAsync(details.Id, Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<List<Guid>?>(), Arg.Any<List<string>?>(), Arg.Any<List<string>?>(), Arg.Any<bool>())
            .Returns(new MediaDetailsLoad(details, []));

        var shown = await Manager().GetMediaItemAsync(details.Id, Guid.NewGuid(), hasAllAccess: true, [], [], [], blockUnrated: false);

        return new OverlayRatings(shown!.ServerAdminRating, shown.ThirdPartyRating1Name, shown.ThirdPartyRating1, shown.ThirdPartyRating2Name, shown.ThirdPartyRating2);
    }

    [Fact]
    public async Task A_season_without_ratings_shows_its_shows()
    {
        var shown = await ShownAsync(Season(new OverlayRatings(null, "IMDb", null, "Rotten Tomatoes", null), Show));

        shown.Should().Be(Show);
    }

    [Fact]
    public async Task A_season_shows_its_own_score_and_the_shows_for_the_slot_it_has_none_in()
    {
        var shown = await ShownAsync(Season(new OverlayRatings(null, "TMDB", 7.1m, "Rotten Tomatoes", null), new OverlayRatings(4m, "TMDB", 8.2m, "Rotten Tomatoes", 96m)));

        shown.Should().Be(new OverlayRatings(4m, "TMDB", 7.1m, "Rotten Tomatoes", 96m));
    }

    [Fact]
    public async Task A_season_with_every_rating_shows_only_its_own()
    {
        var own = new OverlayRatings(3m, "IMDb", 7.6m, "Rotten Tomatoes", 88m);

        (await ShownAsync(Season(own, Show))).Should().Be(own);
    }

    [Fact]
    public async Task A_source_the_season_shows_in_its_other_slot_is_not_shown_twice()
    {
        var own = new OverlayRatings(null, null, null, "IMDb", 7.6m);

        var shown = await ShownAsync(Season(own, new OverlayRatings(null, "IMDb", 8.4m, null, null)));

        shown.Should().Be(own);
    }

    [Fact]
    public async Task A_page_that_is_not_a_season_shows_only_its_own_ratings()
    {
        var own = new OverlayRatings(null, "IMDb", 8.1m, "Rotten Tomatoes", null);

        (await ShownAsync(Page("Episode", own, show: null))).Should().Be(own);
    }
}
