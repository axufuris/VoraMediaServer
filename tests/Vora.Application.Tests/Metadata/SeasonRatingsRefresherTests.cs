using System.Linq.Expressions;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Artwork;
using Vora.Application.Libraries;
using Vora.Application.Media;
using Vora.Application.Media.Dtos;
using Vora.Application.Metadata;
using Vora.Application.Metadata.Local;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Library;
using Vora.Domain.Enums;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Local;

namespace Vora.Application.Tests.Metadata;

public class SeasonRatingsRefresherTests
{
    private const string Imdb = "Internet Movie Database";

    private readonly ILibraryRepository _libraries = Substitute.For<ILibraryRepository>();
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly ITaskQueueManager _queue = Substitute.For<ITaskQueueManager>();
    private readonly List<StoredSeasonRatings> _written = [];
    private readonly SeasonRatingsRefresher _refresher;

    private readonly MediaLibrary _shows = new()
    {
        Name = "Shows",
        Type = LibraryType.TvShow,
        MetadataProviderId = "tmdb_metadata",
        ThirdPartyRating1ProviderId = "omdb_imdb",
        ThirdPartyRating2ProviderId = "tmdb_rating"
    };

    public SeasonRatingsRefresherTests()
    {
        var fetch = new MetadataFetchService(
            [Metadata("tmdb_metadata"), Metadata("tvdb_metadata"), new LocalMetadataProvider(NullLogger<LocalMetadataProvider>.Instance)],
            [Provider("omdb_imdb", Imdb), Provider("tmdb_rating", "TMDB", scoreComesWithMetadataFrom: "tmdb_metadata")],
            [],
            Substitute.For<ILocalMediaReader>(),
            Substitute.For<IVideoFrameArtworkService>(),
            Substitute.For<Vora.Application.Settings.ISystemSettingsRepository>());
        _media.SetSeasonRatingsAsync(Arg.Do<IReadOnlyCollection<StoredSeasonRatings>>(_written.AddRange)).Returns(Task.CompletedTask);
        _media.GetStoredSeasonRatingsAsync(Arg.Any<Guid>()).Returns([]);
        Known(_shows);
        _refresher = new SeasonRatingsRefresher(_libraries, _media, fetch, _queue, NullLogger<SeasonRatingsRefresher>.Instance);
    }

    private static IRatingsProvider Provider(string id, string source, string? scoreComesWithMetadataFrom = null)
    {
        var provider = Substitute.For<IRatingsProvider>();
        provider.Id.Returns(id);
        provider.RatingSourceName.Returns(source);
        provider.ScoreComesWithMetadataFrom.Returns(scoreComesWithMetadataFrom);
        return provider;
    }

    private static IMetadataProvider Metadata(string id)
    {
        var provider = Substitute.For<IMetadataProvider>();
        provider.Id.Returns(id);
        return provider;
    }

    private void Known(MediaLibrary library) =>
        _libraries.GetProjectedByIdAsync(library.Id, Arg.Any<Expression<Func<MediaLibrary, MediaLibrary>>>()).Returns(library);

    private static StoredSeasonRatings Stored(decimal? score, (decimal?, string?) slot1 = default, (decimal?, string?) slot2 = default, bool showIsUnmatched = false, bool rating1Locked = false, bool hasTmdbId = true) =>
        new(Guid.NewGuid(), score, showIsUnmatched, hasTmdbId, rating1Locked, Rating2Locked: false, slot1.Item1, slot1.Item2, slot2.Item1, slot2.Item2);

    private void Seasons(MediaLibrary library, params StoredSeasonRatings[] seasons) =>
        _media.GetStoredSeasonRatingsAsync(library.Id).Returns(seasons.ToList());

    private static (decimal?, string?, decimal?, string?) SlotsOf(StoredSeasonRatings season) =>
        (season.Rating1, season.Name1, season.Rating2, season.Name2);

    [Fact]
    public async Task A_tmdb_score_in_the_slot_the_library_gave_to_imdb_moves_to_its_tmdb_slot()
    {
        var season = Stored(7.9m, slot1: (7.9m, "TMDB"));
        Seasons(_shows, season);

        var changed = await _refresher.RefreshLibraryAsync(_shows.Id);

        changed.Should().Be(1);
        _written.Should().ContainSingle().Which.SeasonId.Should().Be(season.SeasonId);
        SlotsOf(_written[0]).Should().Be(((decimal?)null, (string?)null, (decimal?)7.9m, (string?)"TMDB"));
    }

    [Fact]
    public async Task Another_shows_tmdb_score_gives_way_to_the_seasons_own()
    {
        Seasons(_shows, Stored(7.9m, slot2: (6.3m, "TMDB")));

        await _refresher.RefreshLibraryAsync(_shows.Id);

        SlotsOf(_written.Single()).Should().Be(((decimal?)null, (string?)null, (decimal?)7.9m, (string?)"TMDB"));
    }

    [Fact]
    public async Task A_season_whose_ratings_are_already_right_is_left_alone()
    {
        Seasons(_shows, Stored(7.9m, slot2: (7.90m, "TMDB")), Stored(null));

        var changed = await _refresher.RefreshLibraryAsync(_shows.Id);

        changed.Should().Be(0);
        await _media.DidNotReceiveWithAnyArgs().SetSeasonRatingsAsync(default!);
    }

    [Fact]
    public async Task A_locked_slot_keeps_its_score()
    {
        Seasons(_shows, Stored(7.9m, slot1: (9m, Imdb), rating1Locked: true));

        await _refresher.RefreshLibraryAsync(_shows.Id);

        SlotsOf(_written.Single()).Should().Be(((decimal?)9m, (string?)Imdb, (decimal?)7.9m, (string?)"TMDB"));
    }

    [Theory]
    [InlineData("tvdb metadata")]
    [InlineData("unmatched show")]
    [InlineData("no rating sources")]
    [InlineData("no score of its own")]
    public async Task A_season_with_no_score_from_the_librarys_sources_is_left_to_draw_its_shows(string why)
    {
        var library = why switch
        {
            "tvdb metadata" => new MediaLibrary { Name = "TVDB", Type = LibraryType.TvShow, MetadataProviderId = "tvdb_metadata", ThirdPartyRating1ProviderId = "omdb_imdb", ThirdPartyRating2ProviderId = "tmdb_rating" },
            "no rating sources" => new MediaLibrary { Name = "Plain", Type = LibraryType.TvShow, MetadataProviderId = "tmdb_metadata" },
            _ => _shows
        };
        Known(library);
        Seasons(library, Stored(why == "no score of its own" ? null : 7.9m, slot1: (8m, "TVDB"), slot2: (6.3m, "TMDB"), showIsUnmatched: why == "unmatched show"));

        await _refresher.RefreshLibraryAsync(library.Id);

        SlotsOf(_written.Single()).Should().Be(((decimal?)null, (string?)null, (decimal?)null, (string?)null));
    }

    [Fact]
    public async Task A_season_tmdb_never_supplied_does_not_pass_its_score_off_as_tmdbs()
    {
        Seasons(_shows, Stored(51234m, slot1: (51234m, "TVDB"), hasTmdbId: false));

        await _refresher.RefreshLibraryAsync(_shows.Id);

        SlotsOf(_written.Single()).Should().Be(((decimal?)null, (string?)null, (decimal?)null, (string?)null));
    }

    [Fact]
    public async Task A_library_naming_no_known_metadata_provider_follows_the_one_its_shows_are_refreshed_with()
    {
        var unnamed = new MediaLibrary { Name = "Unnamed", Type = LibraryType.TvShow, MetadataProviderId = "", ThirdPartyRating1ProviderId = "omdb_imdb", ThirdPartyRating2ProviderId = "tmdb_rating" };
        Known(unnamed);
        Seasons(unnamed, Stored(7.9m, slot2: (7.9m, "TMDB")));

        var changed = await _refresher.RefreshLibraryAsync(unnamed.Id);

        changed.Should().Be(0);
    }

    [Fact]
    public async Task At_startup_every_library_is_read_and_only_one_whose_seasons_changed_is_redrawn()
    {
        var movies = new MediaLibrary { Name = "Movies", Type = LibraryType.Movie };
        var rightAlready = new MediaLibrary { Name = "Anime", Type = LibraryType.TvShow, MetadataProviderId = "tmdb_metadata", ThirdPartyRating1ProviderId = "tmdb_rating" };
        _libraries.GetAllLibrariesAsync().Returns([_shows, movies, rightAlready]);
        Seasons(_shows, Stored(7.9m, slot1: (7.9m, "TMDB")), Stored(8.2m, slot2: (8.2m, "TMDB")));
        Seasons(rightAlready, Stored(8.4m, slot1: (8.4m, "TMDB")));

        await _refresher.RefreshAllAsync();

        await _media.Received(1).GetStoredSeasonRatingsAsync(movies.Id);
        await _media.Received(1).SetSeasonRatingsAsync(Arg.Any<IReadOnlyCollection<StoredSeasonRatings>>());
        _written.Should().ContainSingle();
        _queue.Received(1).QueueGenerateLibraryPosterOverlays(_shows.Id, "Shows");
        _queue.ReceivedWithAnyArgs(1).QueueGenerateLibraryPosterOverlays(default);
    }

    [Fact]
    public async Task A_library_refresh_leaves_the_redraw_to_its_ratings_pass()
    {
        Seasons(_shows, Stored(7.9m, slot1: (7.9m, "TMDB")));

        await _refresher.RefreshLibraryAsync(_shows.Id);

        _written.Should().ContainSingle();
        _queue.DidNotReceiveWithAnyArgs().QueueGenerateLibraryPosterOverlays(default);
    }

    [Fact]
    public async Task A_library_that_is_gone_is_not_read()
    {
        var changed = await _refresher.RefreshLibraryAsync(Guid.NewGuid());

        changed.Should().Be(0);
        await _media.DidNotReceiveWithAnyArgs().GetStoredSeasonRatingsAsync(default);
    }
}
