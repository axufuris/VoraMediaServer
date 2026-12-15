using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Vora.Application.Artwork;
using Vora.Application.Metadata;
using Vora.Application.Metadata.Local;
using Vora.Application.Settings;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.MdbList;
using Vora.Plugins.Providers.Omdb;

namespace Vora.Application.Tests.Metadata;

public class RatingsPluginSwitchTests
{
    private sealed class Replies(string body) : HttpMessageHandler
    {
        public List<Uri> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri ?? throw new InvalidOperationException("A request without an address."));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private const string OmdbShawshank = """
        { "Title": "The Shawshank Redemption", "imdbRating": "9.3", "Metascore": "82", "Response": "True",
          "Ratings": [ { "Source": "Internet Movie Database", "Value": "9.3/10" }, { "Source": "Metacritic", "Value": "82/100" } ] }
        """;

    private const string MdbListShawshank = """
        { "title": "The Shawshank Redemption", "type": "movie",
          "ratings": [ { "source": "tomatoes", "value": 89, "score": 89 }, { "source": "popcorn", "value": 98, "score": 98 } ] }
        """;

    private readonly Replies _omdb = new(OmdbShawshank);
    private readonly Replies _mdbList = new(MdbListShawshank);
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly MetadataFetchService _fetch;

    public RatingsPluginSwitchTests()
    {
        var keys = Keys();
        var omdbLookups = new OmdbLookups();
        var mdbListLookups = new MdbListLookups();
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(_mdbList));
        IRatingsProvider[] providers =
        [
            new OmdbImdbRatingsProvider(new HttpClient(_omdb), keys, omdbLookups),
            new OmdbMetacriticRatingsProvider(new HttpClient(_omdb), keys, omdbLookups),
            new MdbListRottenTomatoesRatingsProvider(clients, keys, mdbListLookups),
            new MdbListRottenTomatoesAudienceRatingsProvider(clients, keys, mdbListLookups)
        ];
        _fetch = new MetadataFetchService([], providers, [], Substitute.For<ILocalMediaReader>(), Substitute.For<IVideoFrameArtworkService>(), _settings);
    }

    private static IServiceScopeFactory Keys()
    {
        var settings = Substitute.For<IPluginSettingsProvider>();
        settings.GetSettingAsync("omdb_imdb", "api_key").Returns("key");
        settings.GetSettingAsync("mdblist_collection_sync", "api_key").Returns("key");
        return new ServiceCollection().AddSingleton(settings).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private void SwitchedOff(string pluginId) => _settings.GetPluginSettingAsync(pluginId, "is_enabled").Returns("false");

    private static Movie Shawshank(string slot1, string? slot2 = null) => new()
    {
        Title = "The Shawshank Redemption",
        ImdbId = "tt0111161",
        TmdbId = "278",
        Library = new MediaLibrary { Name = "Movies", Type = LibraryType.Movie, ThirdPartyRating1ProviderId = slot1, ThirdPartyRating2ProviderId = slot2 }
    };

    [Theory]
    [InlineData("omdb_imdb")]
    [InlineData("omdb_metacritic")]
    [InlineData("mdblist_rotten_tomatoes")]
    [InlineData("mdblist_rotten_tomatoes_audience")]
    public async Task A_switched_off_OMDb_or_MDbList_plugin_is_never_asked(string pluginId)
    {
        SwitchedOff(pluginId);
        var movie = Shawshank(pluginId);

        var ratings = await _fetch.GetRatingsAsync(movie, TestContext.Current.CancellationToken);

        _omdb.Asked.Should().BeEmpty();
        _mdbList.Asked.Should().BeEmpty();
        ratings.Name1.Should().BeNull("a slot nobody was asked about keeps the score it has");
        (await _fetch.CanAskRatingsProvidersAsync(movie.Library!)).Should().BeFalse();
        (await _fetch.WantedRatingSlotsAsync(movie.Library!)).Should().Be((false, false));
    }

    [Theory]
    [InlineData("omdb_imdb")]
    [InlineData("omdb_metacritic")]
    [InlineData("mdblist_rotten_tomatoes")]
    [InlineData("mdblist_rotten_tomatoes_audience")]
    public async Task Switched_on_it_is_asked(string pluginId)
    {
        var movie = Shawshank(pluginId);

        var ratings = await _fetch.GetRatingsAsync(movie, TestContext.Current.CancellationToken);

        _omdb.Asked.Concat(_mdbList.Asked).Should().ContainSingle();
        ratings.Name1.Should().NotBeNull();
        (await _fetch.CanAskRatingsProvidersAsync(movie.Library!)).Should().BeTrue();
        (await _fetch.WantedRatingSlotsAsync(movie.Library!)).Should().Be((true, false));
    }

    [Fact]
    public async Task Only_the_switched_off_slot_goes_unasked()
    {
        SwitchedOff("mdblist_rotten_tomatoes");
        var movie = Shawshank("omdb_imdb", "mdblist_rotten_tomatoes");

        var ratings = await _fetch.GetRatingsAsync(movie, TestContext.Current.CancellationToken);

        _omdb.Asked.Should().ContainSingle();
        _mdbList.Asked.Should().BeEmpty();
        ratings.Should().Be((9.3m, OmdbLookups.ImdbSource, (decimal?)null, (string?)null));
        (await _fetch.CanAskRatingsProvidersAsync(movie.Library!)).Should().BeTrue();
        (await _fetch.WantedRatingSlotsAsync(movie.Library!)).Should().Be((true, false));
    }

    [Fact]
    public async Task A_ratings_pass_knows_which_providers_are_switched_off()
    {
        SwitchedOff("omdb_imdb");
        SwitchedOff("mdblist_rotten_tomatoes_audience");

        (await _fetch.SwitchedOffRatingsProvidersAsync()).Should().BeEquivalentTo(["omdb_imdb", "mdblist_rotten_tomatoes_audience"]);
    }
}
