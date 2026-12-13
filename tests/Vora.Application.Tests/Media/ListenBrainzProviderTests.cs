using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.ListenBrainz;

namespace Vora.Application.Tests.Media;

public class ListenBrainzProviderTests
{
    private const string Radiohead = "a74b1b7f-71a5-4011-9441-d0b5e4122711";

    private const string ArtistTotals = """
    [{"artist_mbid":"a74b1b7f-71a5-4011-9441-d0b5e4122711","total_listen_count":171622930,"total_user_count":712345}]
    """;

    private const string UnknownArtistTotals = """
    [{"artist_mbid":"00000000-0000-0000-0000-000000000001","total_listen_count":null,"total_user_count":null}]
    """;

    private const string TopRecordings = """
    [{"artist_mbids":["a74b1b7f-71a5-4011-9441-d0b5e4122711"],"artist_name":"Radiohead","length":262426,"recording_mbid":"9e2ad5bc-c6f9-40d2-a36f-3122ee2072a3","recording_name":"Karma Police","release_mbid":"1834eae1-741b-3c03-9ca5-0df3decb43ea","release_name":"OK Computer","total_listen_count":3890683,"total_user_count":283512},
     {"artist_mbids":["a74b1b7f-71a5-4011-9441-d0b5e4122711"],"artist_name":"Radiohead","length":384000,"recording_mbid":"9f9cf187-d6f9-437f-9d98-d59cdbd52757","recording_name":"Paranoid Android","release_mbid":"1834eae1-741b-3c03-9ca5-0df3decb43ea","release_name":"OK Computer","total_listen_count":3092016,"total_user_count":260301}]
    """;

    private const string TopReleaseGroups = """
    [{"release_group":{"name":"In Rainbows","date":"2007-10-10","type":"Album"},"release_group_mbid":"6e335887-60ba-38f0-95af-fae7774336bf","total_listen_count":27057653,"total_user_count":277665},
     {"release_group":{"name":"OK Computer","date":"1997-05-21","type":"Album"},"release_group_mbid":"b1392450-e666-3926-a536-22c65f834433","total_listen_count":24379986,"total_user_count":357428}]
    """;

    private const string SimilarArtists = """
    [{"artist_mbid":"a74b1b7f-71a5-4011-9441-d0b5e4122711","name":"Radiohead","score":9000,"reference_mbid":"a74b1b7f-71a5-4011-9441-d0b5e4122711"},
     {"artist_mbid":"8bfac288-ccc5-448d-9573-c33ea2aa5c30","name":"Red Hot Chili Peppers","score":800,"reference_mbid":"a74b1b7f-71a5-4011-9441-d0b5e4122711"},
     {"artist_mbid":"9c9f1380-2516-4fc9-a3e6-f9f61941d090","name":"Muse","score":1600,"reference_mbid":"a74b1b7f-71a5-4011-9441-d0b5e4122711"}]
    """;

    private const string AuthRequired = """
    {"code":401,"error":"Due to bad actors and AI scrapers causing undue traffic on our sites, you need to provide an Auth token for this endpoint. Sorry for this mess."}
    """;

    private sealed class RouteHandler(Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> route) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Authorization, string? Body)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method, request.RequestUri?.ToString() ?? string.Empty, request.Headers.Authorization?.ToString(), body));
            var (status, text) = route(request);
            return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    private static (ListenBrainzListeningDataProvider Provider, RouteHandler Handler) Provider(
        Func<HttpRequestMessage, (HttpStatusCode, string)> route, string? configuredToken = null, string? linkedToken = null)
    {
        var handler = new RouteHandler(route);
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(handler));

        var settings = Substitute.For<IPluginSettingsProvider>();
        settings.GetSettingAsync(ListenBrainzListeningDataProvider.PluginId, ListenBrainzListeningDataProvider.ReadTokenSettingKey).Returns(configuredToken);
        var tokens = Substitute.For<IListeningTokenSource>();
        tokens.GetLinkedTokenAsync(ListenBrainzListeningDataProvider.PluginId, Arg.Any<CancellationToken>()).Returns(linkedToken);

        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(IPluginSettingsProvider)).Returns(settings);
        services.GetService(typeof(IListeningTokenSource)).Returns(tokens);
        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(services);
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(scope);

        return (new ListenBrainzListeningDataProvider(factory, scopeFactory, NullLogger<ListenBrainzListeningDataProvider>.Instance), handler);
    }

    private static (HttpStatusCode, string) Happy(HttpRequestMessage request)
    {
        var path = request.RequestUri?.AbsolutePath ?? string.Empty;
        if (path == "/1/popularity/artist") return (HttpStatusCode.OK, ArtistTotals);
        if (path.StartsWith("/1/popularity/top-recordings-for-artist/")) return (HttpStatusCode.OK, TopRecordings);
        if (path.StartsWith("/1/popularity/top-release-groups-for-artist/")) return (HttpStatusCode.OK, TopReleaseGroups);
        if (path == "/similar-artists/json") return (HttpStatusCode.OK, SimilarArtists);
        return (HttpStatusCode.NotFound, "{}");
    }

    [Fact]
    public async Task Popularity_reads_totals_top_recordings_and_top_release_groups()
    {
        var (provider, handler) = Provider(Happy, linkedToken: "linked-token");

        var result = await provider.GetArtistPopularityAsync(new ArtistQuery("Radiohead", Radiohead), 100, 50, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PopularityLookupOutcome.Found);
        result.Listeners.Should().Be(712_345);
        result.Plays.Should().Be(171_622_930);
        result.TopTracks.Select(t => (t.Name, t.MusicBrainzId, t.Listeners)).Should().Equal(
            ("Karma Police", "9e2ad5bc-c6f9-40d2-a36f-3122ee2072a3", 283_512L),
            ("Paranoid Android", "9f9cf187-d6f9-437f-9d98-d59cdbd52757", 260_301L));
        result.TopAlbums.Select(a => (a.Name, a.MusicBrainzId, a.Plays)).Should().Equal(
            ("In Rainbows", "6e335887-60ba-38f0-95af-fae7774336bf", 27_057_653L),
            ("OK Computer", "b1392450-e666-3926-a536-22c65f834433", 24_379_986L));
        handler.Requests.Should().HaveCount(3);
        handler.Requests[0].Body.Should().Be("""{"artist_mbids":["a74b1b7f-71a5-4011-9441-d0b5e4122711"]}""");
        handler.Requests[0].Authorization.Should().BeNull();
        handler.Requests.Skip(1).Select(r => r.Authorization).Should().AllBe("Token linked-token");
    }

    [Fact]
    public async Task The_configured_read_token_wins_over_a_linked_profile()
    {
        var (provider, handler) = Provider(Happy, configuredToken: " admin-token ", linkedToken: "linked-token");

        await provider.GetArtistPopularityAsync(new ArtistQuery("Radiohead", Radiohead), 100, 50, TestContext.Current.CancellationToken);

        handler.Requests.Skip(1).Select(r => r.Authorization).Should().AllBe("Token admin-token");
    }

    [Fact]
    public async Task Without_any_token_the_artist_keeps_its_totals_and_the_lists_are_empty()
    {
        var (provider, _) = Provider(request =>
            request.RequestUri?.AbsolutePath == "/1/popularity/artist" ? (HttpStatusCode.OK, ArtistTotals) : (HttpStatusCode.Unauthorized, AuthRequired));

        var result = await provider.GetArtistPopularityAsync(new ArtistQuery("Radiohead", Radiohead), 100, 50, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PopularityLookupOutcome.Found);
        result.Listeners.Should().Be(712_345);
        result.TopTracks.Should().BeEmpty();
        result.TopAlbums.Should().BeEmpty();
    }

    private const string KarmaPolice = "9e2ad5bc-c6f9-40d2-a36f-3122ee2072a3";
    private const string NoListens = "00000000-0000-0000-0000-0000000000aa";
    private const string OkComputer = "b1392450-e666-3926-a536-22c65f834433";

    private static (HttpStatusCode, string) ById(HttpRequestMessage request)
    {
        var path = request.RequestUri?.AbsolutePath ?? string.Empty;
        if (path == "/1/popularity/artist") return (HttpStatusCode.OK, ArtistTotals);
        if (path == "/1/popularity/recording") return (HttpStatusCode.OK, $$"""
            [{"recording_mbid":"{{KarmaPolice}}","total_listen_count":3890683,"total_user_count":283512},
             {"recording_mbid":"{{NoListens}}","total_listen_count":null,"total_user_count":null}]
            """);
        if (path == "/1/popularity/release-group") return (HttpStatusCode.OK, $$"""
            [{"release_group_mbid":"{{OkComputer}}","total_listen_count":1781830,"total_user_count":25280}]
            """);
        return (HttpStatusCode.Unauthorized, AuthRequired);
    }

    [Fact]
    public async Task Without_a_token_tagged_songs_and_albums_are_looked_up_by_id_and_the_top_lists_are_not_asked()
    {
        var (provider, handler) = Provider(ById);
        var query = new ArtistQuery("Radiohead", Radiohead)
        {
            RecordingMusicBrainzIds = new[] { KarmaPolice.ToUpperInvariant(), NoListens, "not-an-id", KarmaPolice },
            ReleaseGroupMusicBrainzIds = new[] { OkComputer },
        };

        var result = await provider.GetArtistPopularityAsync(query, 100, 50, TestContext.Current.CancellationToken);

        result.TopTracks.Select(t => (t.MusicBrainzId, t.Listeners, t.Plays)).Should().Equal((KarmaPolice, 283_512L, 3_890_683L));
        result.TopAlbums.Select(a => (a.MusicBrainzId, a.Plays)).Should().Equal((OkComputer, 1_781_830L));
        handler.Requests.Select(r => r.Url).Should().Equal(
            "https://api.listenbrainz.org/1/popularity/artist",
            "https://api.listenbrainz.org/1/popularity/recording",
            "https://api.listenbrainz.org/1/popularity/release-group");
        handler.Requests[1].Body.Should().Be($$"""{"recording_mbids":["{{KarmaPolice}}","{{NoListens}}"]}""");
        handler.Requests[2].Body.Should().Be($$"""{"release_group_mbids":["{{OkComputer}}"]}""");
        handler.Requests.Select(r => r.Authorization).Should().AllSatisfy(a => a.Should().BeNull());
    }

    [Fact]
    public async Task With_a_token_the_top_lists_follow_the_id_figures()
    {
        var (provider, handler) = Provider(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            return path.StartsWith("/1/popularity/top-") ? Happy(request) : ById(request);
        }, configuredToken: "admin-token");
        var query = new ArtistQuery("Radiohead", Radiohead) { RecordingMusicBrainzIds = new[] { KarmaPolice } };

        var result = await provider.GetArtistPopularityAsync(query, 100, 50, TestContext.Current.CancellationToken);

        result.TopTracks.Select(t => (t.Name, t.MusicBrainzId)).Should().Equal(
            ("", KarmaPolice), ("Karma Police", KarmaPolice), ("Paranoid Android", "9f9cf187-d6f9-437f-9d98-d59cdbd52757"));
        result.TopAlbums.Select(a => a.Name).Should().Equal("In Rainbows", "OK Computer");
        handler.Requests.Should().HaveCount(4);
    }

    [Fact]
    public async Task More_ids_than_one_request_takes_are_sent_in_batches()
    {
        var (provider, handler) = Provider(ById);
        var ids = Enumerable.Range(0, ListenBrainzListeningDataProvider.MaxIdsPerRequest + 1).Select(_ => Guid.NewGuid().ToString()).ToArray();

        await provider.GetArtistPopularityAsync(new ArtistQuery("Radiohead", Radiohead) { RecordingMusicBrainzIds = ids }, 100, 50, TestContext.Current.CancellationToken);

        var batches = handler.Requests.Where(r => r.Url.EndsWith("/1/popularity/recording"))
            .Select(r => JsonDocument.Parse(r.Body!).RootElement.GetProperty("recording_mbids").GetArrayLength())
            .ToList();
        batches.Should().Equal(ListenBrainzListeningDataProvider.MaxIdsPerRequest, 1);
    }

    [Fact]
    public async Task A_failed_id_lookup_leaves_the_artist_its_totals()
    {
        var (provider, _) = Provider(request =>
            request.RequestUri?.AbsolutePath == "/1/popularity/artist" ? (HttpStatusCode.OK, ArtistTotals) : (HttpStatusCode.ServiceUnavailable, "{}"));

        var result = await provider.GetArtistPopularityAsync(
            new ArtistQuery("Radiohead", Radiohead) { RecordingMusicBrainzIds = new[] { KarmaPolice } }, 100, 50, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PopularityLookupOutcome.Found);
        result.Listeners.Should().Be(712_345);
        result.TopTracks.Should().BeEmpty();
    }

    [Fact]
    public async Task An_artist_without_a_musicbrainz_id_is_not_found_and_costs_no_call()
    {
        var (provider, handler) = Provider(Happy);

        var result = await provider.GetArtistPopularityAsync(new ArtistQuery("Some Local Band", null), 100, 50, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PopularityLookupOutcome.NotFound);
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public void An_artist_listenbrainz_has_no_listens_for_is_not_found()
    {
        ListenBrainzListeningDataProvider.ReadArtistTotals(UnknownArtistTotals, "00000000-0000-0000-0000-000000000001")
            .Outcome.Should().Be(PopularityLookupOutcome.NotFound);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task A_service_problem_is_unavailable_not_not_found(HttpStatusCode status)
    {
        var (provider, _) = Provider(_ => (status, "{}"));

        var result = await provider.GetArtistPopularityAsync(new ArtistQuery("Radiohead", Radiohead), 100, 50, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PopularityLookupOutcome.Unavailable);
    }

    [Fact]
    public void List_limits_are_respected()
    {
        using var doc = JsonDocument.Parse(TopRecordings);

        ListenBrainzListeningDataProvider.ReadTopRecordings(doc.RootElement, 1).Should().ContainSingle(r => r.Name == "Karma Police");
    }

    [Fact]
    public async Task Similar_artists_skip_the_artist_itself_and_are_scored_against_the_closest()
    {
        var (provider, handler) = Provider(Happy);

        var similar = await provider.GetSimilarArtistsAsync(new ArtistQuery("Radiohead", Radiohead.ToUpperInvariant()), 10, TestContext.Current.CancellationToken);

        similar.Select(s => (s.Name, s.MusicBrainzId, s.Score)).Should().Equal(
            ("Muse", "9c9f1380-2516-4fc9-a3e6-f9f61941d090", 1.0),
            ("Red Hot Chili Peppers", "8bfac288-ccc5-448d-9573-c33ea2aa5c30", 0.5));
        handler.Requests.Single().Url.Should().StartWith($"{ListenBrainzListeningDataProvider.LabsRoot}/similar-artists/json?artist_mbids={Radiohead}&algorithm=");
    }

    [Fact]
    public async Task Similar_artists_need_a_musicbrainz_id()
    {
        var (provider, handler) = Provider(Happy);

        (await provider.GetSimilarArtistsAsync(new ArtistQuery("Radiohead", null), 10, TestContext.Current.CancellationToken)).Should().BeEmpty();
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public void A_listen_carries_the_timestamp_track_and_ids_listenbrainz_expects()
    {
        var track = new ScrobbleTrack
        {
            Artist = "Radiohead",
            Title = "Karma Police",
            Album = "OK Computer",
            DurationSeconds = 262,
            RecordingMusicBrainzId = "9e2ad5bc-c6f9-40d2-a36f-3122ee2072a3",
            ReleaseGroupMusicBrainzId = "b1392450-e666-3926-a536-22c65f834433",
            ArtistMusicBrainzId = Radiohead,
        };

        var body = ListenBrainzListeningDataProvider.BuildSubmitBody("single", track, new DateTime(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc));

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        root.GetProperty("listen_type").GetString().Should().Be("single");
        var listen = root.GetProperty("payload").EnumerateArray().Single();
        listen.GetProperty("listened_at").GetInt64().Should().Be(1_796_990_400);
        var metadata = listen.GetProperty("track_metadata");
        metadata.GetProperty("artist_name").GetString().Should().Be("Radiohead");
        metadata.GetProperty("track_name").GetString().Should().Be("Karma Police");
        metadata.GetProperty("release_name").GetString().Should().Be("OK Computer");
        var info = metadata.GetProperty("additional_info");
        info.GetProperty("duration_ms").GetInt64().Should().Be(262_000);
        info.GetProperty("submission_client").GetString().Should().Be("Vora");
        info.GetProperty("recording_mbid").GetString().Should().Be("9e2ad5bc-c6f9-40d2-a36f-3122ee2072a3");
        info.GetProperty("release_group_mbid").GetString().Should().Be("b1392450-e666-3926-a536-22c65f834433");
        info.GetProperty("artist_mbids").EnumerateArray().Select(e => e.GetString()).Should().Equal(Radiohead);
    }

    [Fact]
    public void Now_playing_has_no_timestamp_and_skips_missing_or_malformed_ids()
    {
        var track = new ScrobbleTrack { Artist = "Some Local Band", Title = "Demo", RecordingMusicBrainzId = "not-an-id" };

        var body = ListenBrainzListeningDataProvider.BuildSubmitBody("playing_now", track, null);

        using var doc = JsonDocument.Parse(body);
        var listen = doc.RootElement.GetProperty("payload").EnumerateArray().Single();
        listen.TryGetProperty("listened_at", out _).Should().BeFalse();
        var metadata = listen.GetProperty("track_metadata");
        metadata.TryGetProperty("release_name", out _).Should().BeFalse();
        var info = metadata.GetProperty("additional_info");
        info.TryGetProperty("recording_mbid", out _).Should().BeFalse();
        info.TryGetProperty("artist_mbids", out _).Should().BeFalse();
        info.TryGetProperty("duration_ms", out _).Should().BeFalse();
    }

    [Fact]
    public async Task A_scrobble_posts_to_submit_listens_with_the_profiles_token()
    {
        var (provider, handler) = Provider(_ => (HttpStatusCode.OK, """{"status":"ok"}"""));

        var sent = await provider.ScrobbleAsync("profile-token", new ScrobbleTrack { Artist = "Radiohead", Title = "Creep" }, DateTime.UtcNow, TestContext.Current.CancellationToken);

        sent.Should().BeTrue();
        var request = handler.Requests.Single();
        request.Method.Should().Be(HttpMethod.Post);
        request.Url.Should().Be($"{ListenBrainzListeningDataProvider.ApiRoot}/1/submit-listens");
        request.Authorization.Should().Be("Token profile-token");
    }

    [Fact]
    public async Task A_rejected_scrobble_reports_failure_without_throwing()
    {
        var (provider, _) = Provider(_ => (HttpStatusCode.Unauthorized, """{"code":401,"error":"Invalid authorization token."}"""));

        var sent = await provider.ScrobbleAsync("stale-token", new ScrobbleTrack { Artist = "Radiohead", Title = "Creep" }, DateTime.UtcNow, TestContext.Current.CancellationToken);

        sent.Should().BeFalse();
    }

    [Fact]
    public async Task A_valid_token_returns_its_user_name()
    {
        var (provider, handler) = Provider(_ => (HttpStatusCode.OK, """{"code":200,"message":"Token valid.","user_name":"andy","valid":true}"""));

        var check = await provider.ValidateTokenAsync(" good-token ", TestContext.Current.CancellationToken);

        check.Outcome.Should().Be(UserTokenOutcome.Valid);
        check.UserName.Should().Be("andy");
        handler.Requests.Single().Authorization.Should().Be("Token good-token");
        handler.Requests.Single().Url.Should().Be($"{ListenBrainzListeningDataProvider.ApiRoot}/1/validate-token");
    }

    [Fact]
    public async Task An_invalid_token_is_reported_as_invalid_from_a_200_answer()
    {
        var (provider, _) = Provider(_ => (HttpStatusCode.OK, """{"code":200,"message":"Token invalid.","valid":false}"""));

        (await provider.ValidateTokenAsync("bad-token", TestContext.Current.CancellationToken)).Outcome.Should().Be(UserTokenOutcome.Invalid);
    }

    [Fact]
    public async Task A_service_problem_while_validating_is_unavailable_not_invalid()
    {
        var (provider, _) = Provider(_ => (HttpStatusCode.BadGateway, "bad gateway"));

        (await provider.ValidateTokenAsync("token", TestContext.Current.CancellationToken)).Outcome.Should().Be(UserTokenOutcome.Unavailable);
    }

    [Fact]
    public async Task ListenBrainz_needs_no_configuration()
    {
        var (provider, _) = Provider(Happy);

        (await provider.IsConfiguredAsync(TestContext.Current.CancellationToken)).Should().BeTrue();
        provider.GetSettingDefinitions().Should().OnlyContain(d => !d.Required);
    }
}
