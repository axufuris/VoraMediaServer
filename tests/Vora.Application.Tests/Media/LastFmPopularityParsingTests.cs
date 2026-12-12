using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.LastFm;

namespace Vora.Application.Tests.Media;

// Pinned against payloads captured from the live Last.fm API. A misspelled field
// is a silent no-op — the value never arrives, and looks exactly like an artist
// nobody listens to — so the shapes are asserted rather than trusted. Checked
// live: artist.getInfo and artist.getTopTracks quote their counts,
// artist.getTopAlbums does not and carries no listener count at all, an unknown
// artist is HTTP 200 with error 6, and a bad key is HTTP 403 with error 10.
public class LastFmPopularityParsingTests
{
    // Routes by the method= query parameter, so one provider can answer all three
    // calls a refresh makes.
    private sealed class MethodHandler(Dictionary<string, (HttpStatusCode Status, string Body)> byMethod) : HttpMessageHandler
    {
        public List<string> Methods { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var query = request.RequestUri!.Query;
            var method = System.Web.HttpUtility.ParseQueryString(query)["method"] ?? string.Empty;
            Methods.Add(method);

            var (status, body) = byMethod.TryGetValue(method, out var r) ? r : (HttpStatusCode.NotFound, "{}");
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static (LastFmListeningDataProvider Provider, MethodHandler Handler) Provider(
        Dictionary<string, (HttpStatusCode, string)> byMethod, string? apiKey = "test-key", LastFmProGate? gate = null)
    {
        var handler = new MethodHandler(byMethod);
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(handler));

        var settings = Substitute.For<IPluginSettingsProvider>();
        settings.GetSettingAsync(Arg.Any<string>(), "api_key").Returns(apiKey);
        settings.GetSettingAsync(Arg.Any<string>(), "api_secret").Returns((string?)null);

        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(IPluginSettingsProvider)).Returns(settings);
        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(services);
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(scope);

        return (new LastFmListeningDataProvider(factory, scopeFactory, gate ?? new LastFmProGate(), NullLogger<LastFmListeningDataProvider>.Instance), handler);
    }

    // artist.getInfo quotes its counts; artist.getTopAlbums does not. Both are
    // real, and trusting either shape alone drops the other's numbers.
    private const string ArtistInfo = """
    {"artist":{"name":"Luke Bryan","stats":{"listeners":"2140000","playcount":"98765432"}}}
    """;

    private const string TopTracks = """
    {"toptracks":{"track":[
        {"name":"Country Girl (Shake It for Me)","playcount":"12000000","listeners":"900000"},
        {"name":"Kansas","playcount":"450000","listeners":"80000"}
    ]}}
    """;

    private const string TopAlbums = """
    {"topalbums":{"album":[
        {"name":"Tailgates & Tanlines","playcount":5400000},
        {"name":"Crash My Party","playcount":4100000}
    ]}}
    """;

    private static Dictionary<string, (HttpStatusCode, string)> Happy() => new()
    {
        ["artist.getInfo"] = (HttpStatusCode.OK, ArtistInfo),
        ["artist.getTopTracks"] = (HttpStatusCode.OK, TopTracks),
        ["artist.getTopAlbums"] = (HttpStatusCode.OK, TopAlbums),
    };

    [Fact]
    public async Task One_refresh_reads_the_artist_its_tracks_and_its_albums_in_three_calls()
    {
        var (provider, handler) = Provider(Happy());

        var result = await provider.GetArtistPopularityAsync(new ArtistQuery("Luke Bryan", null), 50, 50, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PopularityLookupOutcome.Found);
        handler.Methods.Should().BeEquivalentTo(new[] { "artist.getInfo", "artist.getTopTracks", "artist.getTopAlbums" });
    }

    [Fact]
    public async Task Quoted_counts_are_read()
    {
        var (provider, _) = Provider(Happy());

        var result = await provider.GetArtistPopularityAsync(new ArtistQuery("Luke Bryan", null), 50, 50, TestContext.Current.CancellationToken);

        result.Listeners.Should().Be(2_140_000);
        result.Plays.Should().Be(98_765_432);
        result.TopTracks.Should().ContainSingle(t => t.Name == "Kansas").Which.Listeners.Should().Be(80_000);
    }

    [Fact]
    public async Task Unquoted_counts_are_read_too()
    {
        var (provider, _) = Provider(Happy());

        var result = await provider.GetArtistPopularityAsync(new ArtistQuery("Luke Bryan", null), 50, 50, TestContext.Current.CancellationToken);

        result.TopAlbums.Should().ContainSingle(a => a.Name == "Crash My Party").Which.Plays.Should().Be(4_100_000);
    }

    // Last.fm reports an unknown artist as HTTP 200 with an error body, so the
    // status code alone would read it as success.
    [Fact]
    public async Task An_unknown_artist_is_not_found_and_costs_one_call()
    {
        var (provider, handler) = Provider(new()
        {
            ["artist.getInfo"] = (HttpStatusCode.OK, """{"error":6,"message":"The artist you supplied could not be found"}"""),
        });

        var result = await provider.GetArtistPopularityAsync(new ArtistQuery("Nobody", null), 50, 50, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PopularityLookupOutcome.NotFound);
        handler.Methods.Should().Equal("artist.getInfo");
    }

    [Theory]
    // Rate limited — the artist is fine, the service is not.
    [InlineData(HttpStatusCode.OK, """{"error":29,"message":"Rate limit exceeded"}""")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "upstream unavailable")]
    [InlineData(HttpStatusCode.InternalServerError, "{}")]
    public async Task A_service_problem_is_unavailable_not_not_found(HttpStatusCode status, string body)
    {
        var (provider, _) = Provider(new() { ["artist.getInfo"] = (status, body) });

        var result = await provider.GetArtistPopularityAsync(new ArtistQuery("Luke Bryan", null), 50, 50, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PopularityLookupOutcome.Unavailable);
    }

    // A mistyped key must stop the run, not stamp every artist as "refreshed,
    // nothing found" and hide the misconfiguration for thirty days.
    [Fact]
    public async Task A_rejected_key_is_unavailable_not_not_found()
    {
        var (provider, _) = Provider(new()
        {
            ["artist.getInfo"] = (HttpStatusCode.Forbidden, """{"message":"Invalid API key - You must be granted a valid key by last.fm","error":10}"""),
        });

        var result = await provider.GetArtistPopularityAsync(new ArtistQuery("Luke Bryan", null), 50, 50, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PopularityLookupOutcome.Unavailable);
    }

    [Fact]
    public async Task No_api_key_is_unavailable_and_makes_no_call()
    {
        var (provider, handler) = Provider(Happy(), apiKey: null);

        var result = await provider.GetArtistPopularityAsync(new ArtistQuery("Luke Bryan", null), 50, 50, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PopularityLookupOutcome.Unavailable);
        handler.Methods.Should().BeEmpty();
    }

    // Once the artist itself is found, a failure on a follow-up list must not
    // throw away the artist's own figures.
    [Fact]
    public async Task A_failed_track_list_keeps_the_artists_own_figures()
    {
        var (provider, _) = Provider(new()
        {
            ["artist.getInfo"] = (HttpStatusCode.OK, ArtistInfo),
            ["artist.getTopTracks"] = (HttpStatusCode.InternalServerError, "{}"),
            ["artist.getTopAlbums"] = (HttpStatusCode.OK, TopAlbums),
        });

        var result = await provider.GetArtistPopularityAsync(new ArtistQuery("Luke Bryan", null), 50, 50, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PopularityLookupOutcome.Found);
        result.Listeners.Should().Be(2_140_000);
        result.TopTracks.Should().BeEmpty();
        result.TopAlbums.Should().HaveCount(2);
    }

    [Fact]
    public async Task The_artists_tags_come_from_the_info_call_already_made()
    {
        var (provider, handler) = Provider(new Dictionary<string, (HttpStatusCode, string)>
        {
            ["artist.getInfo"] = (HttpStatusCode.OK, """{"artist":{"name":"Daft Punk","stats":{"listeners":"5"},"tags":{"tag":[{"name":"electronic"},{"name":"House"},{"name":" dance "},{"name":"house"}]}}}"""),
            ["artist.getTopTracks"] = (HttpStatusCode.OK, TopTracks),
            ["artist.getTopAlbums"] = (HttpStatusCode.OK, TopAlbums),
        });

        var result = await provider.GetArtistPopularityAsync(new ArtistQuery("Daft Punk", null), 50, 50, TestContext.Current.CancellationToken);

        result.Tags.Should().Equal("electronic", "House", "dance");
        handler.Methods.Should().HaveCount(3);
    }

    [Theory]
    [InlineData("""{"name":"X","tags":{"tag":{"name":"emo"}}}""", new[] { "emo" })]
    [InlineData("""{"name":"X","tags":""}""", new string[0])]
    [InlineData("""{"name":"X"}""", new string[0])]
    public void A_single_tag_or_no_tags_is_read_without_failing(string artistJson, string[] expected)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(artistJson);

        LastFmListeningDataProvider.ReadTagNames(doc.RootElement).Should().Equal(expected);
    }

    [Fact]
    public void The_biography_comes_without_the_link_licence_line_or_markup()
    {
        const string json = "{\"name\":\"Daft Punk\",\"bio\":{\"summary\":\"short\",\"content\":\"Daft Punk were a French duo &amp; band.\\n\\n\\n\\nThey formed in 1993. <b>Discovery</b> (2001) <a href=\\\"https://www.last.fm/music/Daft+Punk\\\">Read more on Last.fm</a>. User-contributed text is available under the Creative Commons By-SA License; additional terms may apply.\"}}";
        using var doc = System.Text.Json.JsonDocument.Parse(json);

        LastFmListeningDataProvider.ReadBiography(doc.RootElement)
            .Should().Be("Daft Punk were a French duo & band.\n\nThey formed in 1993. Discovery (2001)");
    }

    [Theory]
    [InlineData("{\"name\":\"X\"}")]
    [InlineData("{\"name\":\"X\",\"bio\":{\"content\":\"\"}}")]
    [InlineData("{\"name\":\"X\",\"bio\":{\"content\":\" <a href=\\\"x\\\">Read more on Last.fm</a>\"}}")]
    public void An_artist_with_no_biography_has_none(string artistJson)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(artistJson);

        LastFmListeningDataProvider.ReadBiography(doc.RootElement).Should().BeNull();
    }

    private const string ProRequired = """{"error":33,"message":"This API method requires a Last.fm Pro subscription"}""";

    [Fact]
    public async Task Error_33_means_pro_is_required_and_is_unavailable_not_not_found()
    {
        var (provider, _) = Provider(new() { ["artist.getInfo"] = (HttpStatusCode.OK, ProRequired) });

        var result = await provider.GetArtistPopularityAsync(new ArtistQuery("Luke Bryan", null), 50, 50, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PopularityLookupOutcome.Unavailable);
        result.Problem.Should().Be(LastFmListeningDataProvider.ProRequiredProblem);
    }

    [Fact]
    public async Task After_error_33_no_more_read_calls_are_made_until_the_gate_reopens()
    {
        var gate = new LastFmProGate();
        var (provider, handler) = Provider(new() { ["artist.getInfo"] = (HttpStatusCode.OK, ProRequired) }, gate: gate);

        await provider.GetArtistPopularityAsync(new ArtistQuery("First", null), 50, 50, TestContext.Current.CancellationToken);
        var second = await provider.GetArtistPopularityAsync(new ArtistQuery("Second", null), 50, 50, TestContext.Current.CancellationToken);
        var similar = await provider.GetSimilarArtistsAsync(new ArtistQuery("Third", null), 10, TestContext.Current.CancellationToken);

        handler.Methods.Should().Equal("artist.getInfo");
        second.Problem.Should().Be(LastFmListeningDataProvider.ProRequiredProblem);
        similar.Should().BeEmpty();
        gate.IsClosed(DateTime.UtcNow).Should().BeTrue();
        gate.IsClosed(DateTime.UtcNow + LastFmProGate.RetryAfter + TimeSpan.FromMinutes(1)).Should().BeFalse();
    }

    [Fact]
    public void The_gate_reports_only_the_first_close_in_a_window()
    {
        var gate = new LastFmProGate();
        var now = DateTime.UtcNow;

        gate.Close(now).Should().BeTrue();
        gate.Close(now.AddHours(1)).Should().BeFalse();
        gate.Close(now.AddHours(1) + LastFmProGate.RetryAfter).Should().BeTrue();
    }

    [Fact]
    public async Task Without_a_key_last_fm_is_not_configured_so_it_is_never_a_default()
    {
        var (withKey, _) = Provider(Happy());
        var (withoutKey, _) = Provider(Happy(), apiKey: null);

        (await withKey.IsConfiguredAsync(TestContext.Current.CancellationToken)).Should().BeTrue();
        (await withoutKey.IsConfiguredAsync(TestContext.Current.CancellationToken)).Should().BeFalse();
    }

    [Fact]
    public void Similar_artists_carry_their_musicbrainz_id_when_last_fm_has_one()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""
        {"similarartists":{"artist":[
            {"name":"Muse","mbid":"9c9f1380-2516-4fc9-a3e6-f9f61941d090","match":"1"},
            {"name":"Coldplay","mbid":"","match":"0.5"}
        ]}}
        """);

        var similar = LastFmListeningDataProvider.ReadSimilarArtists(doc.RootElement);

        similar.Select(s => (s.Name, s.MusicBrainzId, s.Score)).Should().Equal(
            ("Muse", "9c9f1380-2516-4fc9-a3e6-f9f61941d090", 1.0),
            ("Coldplay", (string?)null, 0.5));
    }
}
