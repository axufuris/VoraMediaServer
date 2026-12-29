using Vora.Application.Discovery;
using Vora.Application.Discovery.ViewModels;
using Vora.Application.Integrations;
using Vora.Application.Media;
using Vora.Application.Requests;
using Vora.Application.Requests.Approval;
using Vora.Application.Requests.ViewModels;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Dtos;
using Vora.Application.Updates;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Requests;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Integrations;

public class PublicApiManagerTests
{
    private const string TmdbId = "603";

    private readonly IStreamManager _streams = Substitute.For<IStreamManager>();
    private readonly IPublicMediaQueries _media = Substitute.For<IPublicMediaQueries>();
    private readonly IRequestManager _requests = Substitute.For<IRequestManager>();
    private readonly IRequestRepository _requestRepository = Substitute.For<IRequestRepository>();
    private readonly IWatchlistManager _watchlist = Substitute.For<IWatchlistManager>();
    private readonly IDiscoveryManager _discovery = Substitute.For<IDiscoveryManager>();
    private readonly IUserMediaStateManager _watchState = Substitute.For<IUserMediaStateManager>();
    private readonly ServerUpdateState _updates = new();
    private readonly PublicApiManager _manager;
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();
    private readonly MediaAccessFilter _access = new() { HasAllLibraryAccess = false, AllowedLibraryIds = [Guid.NewGuid()] };

    public PublicApiManagerTests()
    {
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting { ServerName = "Den Vora" });
        _manager = new PublicApiManager(
            _streams, _media, _requests, _requestRepository, _watchlist, _discovery,
            Substitute.For<IUserMediaStateRepository>(), _watchState, Substitute.For<IStreamCommandManager>(), _updates, settings);

        _media.FindByExternalIdAsync(ApiExternalIdKind.Tmdb, TmdbId, Arg.Any<MediaAccessFilter>()).Returns(new List<ApiMediaVM>());
        _requests.CanRequestAsync(_accountId).Returns(true);
        _requests.GetAllServersAsync().Returns([new RequestServerVM { MediaType = "Movie", IsEnabled = true }]);
        _discovery.GetItemDetailsAsync("tmdb_discovery", TmdbId, "Movie", Arg.Any<CancellationToken>())
            .Returns(new DiscoveryItemDetailsVM { ExternalId = TmdbId, ProviderId = "tmdb_discovery", Title = "The Matrix" });
        _requests.ProcessWatchlistAdditionAsync(TmdbId, "tmdb_discovery", "The Matrix", "Movie", Arg.Any<string>(), _profileId, Arg.Any<DateOnly?>())
            .Returns(new WatchlistRequestVM { RequestStatus = RequestStatus.Pending });
    }

    private Task<ApiCreateRequestResultVM> RequestAsync() =>
        _manager.CreateRequestAsync(_profileId, _accountId, _access, new ApiCreateRequest { TmdbId = TmdbId, Type = "movie" }, TestContext.Current.CancellationToken);

    private void EarlierRequest(RequestStatus status) =>
        _requestRepository.GetRequestAsync(TmdbId, "Movie").Returns(new MediaRequest { ExternalId = TmdbId, Type = "Movie", Title = "The Matrix", Status = status });

    [Fact]
    public async Task A_new_request_is_requested()
    {
        (await RequestAsync()).Outcome.Should().Be(ApiRequestOutcome.Requested);
    }

    [Fact]
    public async Task A_title_someone_already_asked_for_is_already_requested()
    {
        EarlierRequest(RequestStatus.Processing);

        var result = await RequestAsync();

        result.Outcome.Should().Be(ApiRequestOutcome.AlreadyRequested);
        result.Message.Should().Contain("already requested");
    }

    [Fact]
    public async Task A_title_whose_request_was_declined_says_declined()
    {
        EarlierRequest(RequestStatus.Denied);

        (await RequestAsync()).Outcome.Should().Be(ApiRequestOutcome.Declined);
    }

    [Fact]
    public async Task A_title_the_profile_can_open_is_in_the_library()
    {
        var movie = new ApiMediaVM { Id = Guid.NewGuid(), Type = ApiMediaType.Movie, Title = "The Matrix", Ids = new() };
        _media.FindByExternalIdAsync(ApiExternalIdKind.Tmdb, TmdbId, _access).Returns([movie]);

        var result = await RequestAsync();

        result.Outcome.Should().Be(ApiRequestOutcome.InLibrary);
        result.MediaId.Should().Be(movie.Id);
        await _requests.DidNotReceive().ProcessWatchlistAdditionAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<DateOnly?>());
    }

    [Fact]
    public async Task A_title_on_the_server_the_profile_can_not_open_is_answered_as_the_web_app_answers_it()
    {
        _requests.ProcessWatchlistAdditionAsync(TmdbId, "tmdb_discovery", "The Matrix", "Movie", Arg.Any<string>(), _profileId, Arg.Any<DateOnly?>())
            .Returns((WatchlistRequestVM?)null);

        var result = await RequestAsync();

        result.Outcome.Should().Be(ApiRequestOutcome.NotAllowed);
        result.MediaId.Should().BeNull();
        result.Message.Should().NotContain("already");
        await _media.Received(1).FindByExternalIdAsync(ApiExternalIdKind.Tmdb, TmdbId, _access);
    }

    [Fact]
    public async Task Streams_are_counted_only_for_a_key_that_may_read_activity()
    {
        _streams.GetNowPlayingSessionsAsync().Returns([new NowPlayingSessionDto(), new NowPlayingSessionDto()]);

        var reader = await _manager.GetServerAsync("Dashboard", [ApiScopes.ActivityRead]);
        var other = await _manager.GetServerAsync("Requests", [ApiScopes.RequestsWrite]);

        reader.ActiveStreams.Should().Be(2);
        other.ActiveStreams.Should().BeNull();
        await _streams.Received(1).GetNowPlayingSessionsAsync();
    }

    [Fact]
    public async Task A_newer_version_found_by_either_check_is_reported()
    {
        (await _manager.GetServerAsync("Dashboard", [ApiScopes.LibraryRead])).UpdateAvailable.Should().BeNull();

        _updates.RecordRelease("1.8.0");

        (await _manager.GetServerAsync("Dashboard", [ApiScopes.LibraryRead])).UpdateAvailable.Should().Be("1.8.0");
    }

    [Fact]
    public async Task Marking_watched_is_for_titles_the_profile_can_open_and_never_songs()
    {
        var episode = new ApiMediaVM { Id = Guid.NewGuid(), Type = ApiMediaType.Episode, Ids = new() };
        var song = new ApiMediaVM { Id = Guid.NewGuid(), Type = ApiMediaType.Track, Ids = new() };
        _media.GetAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(episode.Id)), _access).Returns([episode]);
        _media.GetAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(song.Id)), _access).Returns([song]);
        _media.GetAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => !ids.Contains(episode.Id) && !ids.Contains(song.Id)), _access).Returns(new List<ApiMediaVM>());

        (await _manager.SetWatchedAsync(_profileId, episode.Id, _access, true)).Should().Be(ApiWatchedOutcome.Done);
        (await _manager.SetWatchedAsync(_profileId, song.Id, _access, true)).Should().Be(ApiWatchedOutcome.NotAVideo);
        (await _manager.SetWatchedAsync(_profileId, Guid.NewGuid(), _access, false)).Should().Be(ApiWatchedOutcome.NotFound);

        await _watchState.Received(1).SetMediaPlayedStateAsync(episode.Id, _profileId, true);
        await _watchState.ReceivedWithAnyArgs(1).SetMediaPlayedStateAsync(default, default, default);
    }

    [Fact]
    public async Task Requests_are_paged_newest_first_with_their_total()
    {
        var now = DateTime.UtcNow;
        _requests.GetAllRequestsAsync().Returns(Enumerable.Range(0, 5)
            .Select(i => new MediaRequestVM { Id = Guid.NewGuid(), Title = "Title " + i, CreatedAt = now.AddDays(-i), Status = (int)RequestStatus.Pending })
            .ToList());

        var page = await _manager.GetRequestsAsync(null, new ApiPaging(1, 2));

        page.Total.Should().Be(5);
        page.Items.Select(r => r.Title).Should().Equal("Title 1", "Title 2");
    }

    [Theory]
    [InlineData("movie", ApiMediaType.Movie)]
    [InlineData("Movie", ApiMediaType.Movie)]
    [InlineData("show", ApiMediaType.TvShow)]
    [InlineData("TvShow", ApiMediaType.TvShow)]
    [InlineData(" series ", ApiMediaType.TvShow)]
    [InlineData("SEASON", ApiMediaType.Season)]
    [InlineData("episode", ApiMediaType.Episode)]
    [InlineData("song", ApiMediaType.Track)]
    [InlineData("Track", ApiMediaType.Track)]
    public void A_type_is_read_by_any_of_its_names(string written, ApiMediaType expected)
    {
        ApiMediaTypes.Parse(written).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("podcast")]
    public void An_unknown_type_is_none(string? written)
    {
        ApiMediaTypes.Parse(written).Should().BeNull();
    }

    [Theory]
    [InlineData("0", ApiMediaType.Movie)]
    [InlineData("1", ApiMediaType.TvShow)]
    [InlineData("4", ApiMediaType.Track)]
    [InlineData("shows", ApiMediaType.TvShow)]
    public void A_query_type_may_also_be_the_number_of_its_kind(string written, ApiMediaType expected)
    {
        ApiMediaTypes.FromQuery(written).Should().Be(expected);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("-1")]
    [InlineData("podcast")]
    public void A_number_that_is_no_kind_is_none(string written)
    {
        ApiMediaTypes.FromQuery(written).Should().BeNull();
    }

    [Fact]
    public void The_names_in_the_error_include_the_plurals()
    {
        ApiMediaTypes.Accepted.Should().Contain("movies").And.Contain("shows").And.Contain("seasons").And.Contain("episodes").And.Contain("songs");
    }

    [Theory]
    [InlineData("{\"tmdbId\":438631,\"type\":\"show\"}", "438631", "show")]
    [InlineData("{\"tmdbId\":\"438631\",\"type\":\"TvShow\"}", "438631", "TvShow")]
    [InlineData("{\"tmdbId\":null}", "", "")]
    [InlineData("{\"tmdbId\":1.5}", "1.5", "")]
    [InlineData("{\"tmdbId\":99999999999999999999}", "99999999999999999999", "")]
    public void A_request_s_tmdb_id_may_be_a_number_or_a_string(string body, string tmdbId, string type)
    {
        var request = System.Text.Json.JsonSerializer.Deserialize<ApiCreateRequest>(body, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));

        request?.TmdbId.Should().Be(tmdbId);
        request?.Type.Should().Be(type);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1.5")]
    [InlineData("-3")]
    [InlineData("1e3")]
    [InlineData("99999999999999999999")]
    [InlineData("1234567890123456789")]
    [InlineData(" 603")]
    [InlineData("603\n")]
    public async Task A_tmdb_id_that_is_not_a_positive_whole_number_is_refused_saying_so(string tmdbId)
    {
        var result = await _manager.CreateRequestAsync(_profileId, _accountId, _access, new ApiCreateRequest { TmdbId = tmdbId, Type = "movie" }, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(ApiRequestOutcome.Invalid);
        result.Message.Should().Be(PublicApiManager.TmdbIdMustBeWhole);
    }

    [Fact]
    public async Task A_tmdb_id_with_leading_zeros_finds_the_title_stored_without_them()
    {
        var movie = new ApiMediaVM { Id = Guid.NewGuid(), Type = ApiMediaType.Movie, Title = "Dr. No", Ids = new() };
        _media.FindByExternalIdAsync(ApiExternalIdKind.Tmdb, "7", _access).Returns([movie]);

        var result = await _manager.CreateRequestAsync(_profileId, _accountId, _access, new ApiCreateRequest { TmdbId = "007", Type = "movie" }, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(ApiRequestOutcome.InLibrary);
        result.MediaId.Should().Be(movie.Id);
    }

    [Fact]
    public async Task A_tmdb_id_of_eighteen_digits_after_its_leading_zeros_is_read()
    {
        _media.FindByExternalIdAsync(ApiExternalIdKind.Tmdb, "999999999999999999", _access).Returns(new List<ApiMediaVM>());
        var result = await _manager.CreateRequestAsync(_profileId, _accountId, _access, new ApiCreateRequest { TmdbId = "000" + PublicApiManager.LargestTmdbId, Type = "movie" }, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(ApiRequestOutcome.NotFound);
        await _discovery.Received(1).GetItemDetailsAsync("tmdb_discovery", "999999999999999999", "Movie", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_tmdb_id_with_leading_zeros_is_asked_of_TMDB_without_them()
    {
        var result = await _manager.CreateRequestAsync(_profileId, _accountId, _access, new ApiCreateRequest { TmdbId = "000" + TmdbId, Type = "movie" }, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(ApiRequestOutcome.Requested);
        await _discovery.Received(1).GetItemDetailsAsync("tmdb_discovery", TmdbId, "Movie", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_show_may_be_requested_as_TvShow()
    {
        _requests.GetAllServersAsync().Returns([]);

        var result = await _manager.CreateRequestAsync(_profileId, _accountId, _access, new ApiCreateRequest { TmdbId = TmdbId, Type = "TvShow" }, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(ApiRequestOutcome.NoServer);
        result.Message.Should().Be("No request server takes shows.");
    }
}
