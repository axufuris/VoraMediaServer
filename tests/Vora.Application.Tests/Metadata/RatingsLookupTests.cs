using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.MdbList;
using Vora.Plugins.Providers.Omdb;

namespace Vora.Application.Tests.Metadata;

public class RatingsLookupTests
{
    private sealed class Replies(Func<Uri, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public List<Uri> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("A request without an address.");
            Asked.Add(uri);
            return Task.FromResult(reply(uri));
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body, params (string Name, string Value)[] headers)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        foreach (var (name, value) in headers) response.Headers.TryAddWithoutValidation(name, value);
        return response;
    }

    private static IServiceScopeFactory Settings(params (string Plugin, string Key, string Value)[] values)
    {
        var settings = Substitute.For<IPluginSettingsProvider>();
        foreach (var (plugin, key, value) in values) settings.GetSettingAsync(plugin, key).Returns(value);
        return new ServiceCollection().AddSingleton(settings).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private static readonly IServiceScopeFactory OmdbKey = Settings(("omdb_imdb", "api_key", "key"));
    private static readonly IServiceScopeFactory MdbListKey = Settings(("mdblist_collection_sync", "api_key", "key"));

    private static (OmdbImdbRatingsProvider Imdb, OmdbMetacriticRatingsProvider Metacritic) Omdb(Replies omdb)
    {
        var lookups = new OmdbLookups();
        return (new OmdbImdbRatingsProvider(new HttpClient(omdb), OmdbKey, lookups), new OmdbMetacriticRatingsProvider(new HttpClient(omdb), OmdbKey, lookups));
    }

    private static (MdbListRottenTomatoesRatingsProvider Critic, MdbListRottenTomatoesAudienceRatingsProvider Audience) MdbList(Replies mdbList)
    {
        var lookups = new MdbListLookups();
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(mdbList));
        return (new MdbListRottenTomatoesRatingsProvider(clients, MdbListKey, lookups), new MdbListRottenTomatoesAudienceRatingsProvider(clients, MdbListKey, lookups));
    }

    private const string Shawshank = """
        { "Title": "The Shawshank Redemption", "imdbRating": "9.3", "Metascore": "82", "Response": "True",
          "Ratings": [ { "Source": "Internet Movie Database", "Value": "9.3/10" }, { "Source": "Metacritic", "Value": "82/100" } ] }
        """;

    [Fact]
    public async Task IMDb_and_Metacritic_come_from_one_OMDb_answer()
    {
        var omdb = new Replies(_ => Json(HttpStatusCode.OK, Shawshank));
        var (imdb, metacritic) = Omdb(omdb);

        (await imdb.FetchRatingAsync("tt0111161", null, null, "Movie", TestContext.Current.CancellationToken)).Should().Be(9.3m);
        (await metacritic.FetchRatingAsync("tt0111161", null, null, "Movie", TestContext.Current.CancellationToken)).Should().Be(82m);

        omdb.Asked.Should().ContainSingle();
    }

    [Fact]
    public async Task An_OMDb_score_reads_the_same_whatever_the_server_culture()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            var (imdb, _) = Omdb(new Replies(_ => Json(HttpStatusCode.OK, Shawshank)));

            (await imdb.FetchRatingAsync("tt0111161", null, null, "Movie", TestContext.Current.CancellationToken)).Should().Be(9.3m);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public async Task OMDb_refusing_a_lookup_for_its_daily_limit_pauses_every_OMDb_provider()
    {
        var omdb = new Replies(_ => Json(HttpStatusCode.Unauthorized, """{"Response":"False","Error":"Request limit reached!"}"""));
        var (imdb, metacritic) = Omdb(omdb);

        (await imdb.FetchRatingAsync("tt0111161", null, null, "Movie", TestContext.Current.CancellationToken)).Should().BeNull();

        imdb.IsCurrentlyAvailable.Should().BeFalse();
        metacritic.IsCurrentlyAvailable.Should().BeFalse();
        (await metacritic.FetchRatingAsync("tt0068646", null, null, "Movie", TestContext.Current.CancellationToken)).Should().BeNull();
        omdb.Asked.Should().ContainSingle();
    }

    [Fact]
    public async Task OMDb_rejecting_the_key_pauses_lookups()
    {
        var (imdb, _) = Omdb(new Replies(_ => Json(HttpStatusCode.Unauthorized, """{"Response":"False","Error":"Invalid API key!"}""")));

        (await imdb.FetchRatingAsync("tt0111161", null, null, "Movie", TestContext.Current.CancellationToken)).Should().BeNull();

        imdb.IsCurrentlyAvailable.Should().BeFalse();
    }

    [Fact]
    public async Task Resuming_OMDb_after_a_refused_key_reopens_every_OMDb_provider()
    {
        var (imdb, metacritic) = Omdb(new Replies(_ => Json(HttpStatusCode.Unauthorized, """{"Response":"False","Error":"Invalid API key!"}""")));
        await imdb.FetchRatingAsync("tt0111161", null, null, "Movie", TestContext.Current.CancellationToken);

        metacritic.ResumeLookups();

        imdb.IsCurrentlyAvailable.Should().BeTrue();
        metacritic.IsCurrentlyAvailable.Should().BeTrue();
    }

    [Fact]
    public async Task An_OMDb_server_error_pauses_lookups_rather_than_answering_no_score()
    {
        var (imdb, _) = Omdb(new Replies(_ => Json(HttpStatusCode.BadGateway, "<html>Bad gateway</html>")));

        (await imdb.FetchRatingAsync("tt0111161", null, null, "Movie", TestContext.Current.CancellationToken)).Should().BeNull();

        imdb.IsCurrentlyAvailable.Should().BeFalse();
    }

    [Fact]
    public async Task A_title_OMDb_does_not_know_has_no_score_and_leaves_lookups_running()
    {
        var (imdb, _) = Omdb(new Replies(_ => Json(HttpStatusCode.OK, """{"Response":"False","Error":"Incorrect IMDb ID."}""")));

        (await imdb.FetchRatingAsync("tt0000000", null, null, "Movie", TestContext.Current.CancellationToken)).Should().BeNull();

        imdb.IsCurrentlyAvailable.Should().BeTrue();
    }

    private const string MdbListShawshank = """
        { "title": "The Shawshank Redemption", "type": "movie",
          "ratings": [ { "source": "imdb", "value": 9.3, "score": 93 }, { "source": "tomatoes", "value": 89, "score": 89 },
                       { "source": "popcorn", "value": 98, "score": 98 }, { "source": "rogerebert", "value": null } ] }
        """;

    [Fact]
    public async Task Rotten_Tomatoes_critic_and_audience_scores_come_from_one_MDbList_lookup()
    {
        var mdbList = new Replies(_ => Json(HttpStatusCode.OK, MdbListShawshank));
        var (critic, audience) = MdbList(mdbList);

        (await critic.FetchRatingAsync("tt0111161", "278", null, "Movie", TestContext.Current.CancellationToken)).Should().Be(89m);
        (await audience.FetchRatingAsync("tt0111161", "278", null, "Movie", TestContext.Current.CancellationToken)).Should().Be(98m);

        mdbList.Asked.Should().ContainSingle().Which.AbsolutePath.Should().Be("/imdb/movie/tt0111161");
        critic.RatingSourceName.Should().Be("Rotten Tomatoes");
        audience.RatingSourceName.Should().Be("Rotten Tomatoes Audience");
    }

    [Fact]
    public async Task A_show_without_an_IMDb_id_is_looked_up_on_MDbList_as_a_show_by_its_TMDB_id()
    {
        var mdbList = new Replies(_ => Json(HttpStatusCode.OK, """{ "title": "Game of Thrones", "ratings": [ { "source": "tomatoes", "value": 89 } ] }"""));
        var (critic, _) = MdbList(mdbList);

        (await critic.FetchRatingAsync(null, "1399", "121361", "TvShow", TestContext.Current.CancellationToken)).Should().Be(89m);

        mdbList.Asked.Should().ContainSingle().Which.AbsolutePath.Should().Be("/tmdb/show/1399");
    }

    [Theory]
    [InlineData("Season")]
    [InlineData("Episode")]
    public async Task Seasons_and_episodes_are_never_looked_up_on_MDbList(string mediaType)
    {
        var mdbList = new Replies(_ => Json(HttpStatusCode.OK, MdbListShawshank));
        var (critic, _) = MdbList(mdbList);

        (await critic.FetchRatingAsync("tt0959621", "62085", "349232", mediaType, TestContext.Current.CancellationToken)).Should().BeNull();

        mdbList.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task A_title_MDbList_does_not_know_has_no_score_and_leaves_lookups_running()
    {
        var (critic, _) = MdbList(new Replies(_ => Json(HttpStatusCode.NotFound, """{"error":"Item not found"}""")));

        (await critic.FetchRatingAsync("tt99999999", null, null, "Movie", TestContext.Current.CancellationToken)).Should().BeNull();

        critic.IsCurrentlyAvailable.Should().BeTrue();
    }

    [Fact]
    public async Task MDbList_rejecting_the_key_pauses_lookups()
    {
        var (critic, audience) = MdbList(new Replies(_ => Json(HttpStatusCode.Unauthorized, """{"error":"Invalid API key"}""")));

        (await critic.FetchRatingAsync("tt0111161", null, null, "Movie", TestContext.Current.CancellationToken)).Should().BeNull();

        critic.IsCurrentlyAvailable.Should().BeFalse();
        audience.IsCurrentlyAvailable.Should().BeFalse();
    }

    [Fact]
    public async Task Resuming_MDbList_after_a_refused_key_reopens_both_Rotten_Tomatoes_providers()
    {
        var (critic, audience) = MdbList(new Replies(_ => Json(HttpStatusCode.Unauthorized, """{"error":"Invalid API key"}""")));
        await critic.FetchRatingAsync("tt0111161", null, null, "Movie", TestContext.Current.CancellationToken);

        audience.ResumeLookups();

        critic.IsCurrentlyAvailable.Should().BeTrue();
        audience.IsCurrentlyAvailable.Should().BeTrue();
    }

    [Fact]
    public async Task Running_out_of_MDbList_lookups_pauses_them_until_the_quota_resets()
    {
        var resets = DateTimeOffset.UtcNow.AddHours(3);
        var mdbList = new Replies(_ => Json(HttpStatusCode.TooManyRequests, """{"error":"Rate limit exceeded"}""", ("x-ratelimit-reset", resets.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture))));
        var (critic, _) = MdbList(mdbList);

        (await critic.FetchRatingAsync("tt0111161", null, null, "Movie", TestContext.Current.CancellationToken)).Should().BeNull();
        (await critic.FetchRatingAsync("tt0068646", null, null, "Movie", TestContext.Current.CancellationToken)).Should().BeNull();

        critic.IsCurrentlyAvailable.Should().BeFalse();
        mdbList.Asked.Should().ContainSingle();
    }

    [Fact]
    public async Task The_last_MDbList_lookup_of_the_day_still_answers_and_then_pauses()
    {
        var resets = DateTimeOffset.UtcNow.AddHours(3);
        var (critic, _) = MdbList(new Replies(_ => Json(HttpStatusCode.OK, MdbListShawshank,
            ("x-ratelimit-remaining", "0"), ("x-ratelimit-reset", resets.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)))));

        (await critic.FetchRatingAsync("tt0111161", null, null, "Movie", TestContext.Current.CancellationToken)).Should().Be(89m);

        critic.IsCurrentlyAvailable.Should().BeFalse();
    }

    [Fact]
    public void The_MDbList_providers_use_the_MDbList_key_and_the_OMDb_Metacritic_provider_the_OMDb_key()
    {
        var (critic, audience) = MdbList(new Replies(_ => Json(HttpStatusCode.OK, "{}")));
        var (_, metacritic) = Omdb(new Replies(_ => Json(HttpStatusCode.OK, "{}")));

        ((IVoraPlugin)critic).SettingsFromPluginId.Should().Be("mdblist_collection_sync");
        ((IVoraPlugin)audience).SettingsFromPluginId.Should().Be("mdblist_collection_sync");
        ((IVoraPlugin)metacritic).SettingsFromPluginId.Should().Be("omdb_imdb");
        metacritic.SupportedLibraryKinds.Should().Equal(LibraryKind.Movie);
    }
}
