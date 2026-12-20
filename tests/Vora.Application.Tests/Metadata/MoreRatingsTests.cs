using Vora.Application.Artwork;
using Vora.Application.Libraries;
using Vora.Application.Metadata;
using Vora.Application.Metadata.Local;
using Vora.Application.Plugins;
using Vora.Application.Settings;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Metadata;

public class MoreRatingsTests
{
    private sealed class FixedProvider(string id, string source, decimal? answer, bool available = true) : IRatingsProvider
    {
        public int Asked { get; private set; }
        public string Id => id;
        public string Name => id;
        public string Version => "1.0";
        public string Description => id;
        public bool IsSystemPlugin => true;
        public string Type => "Ratings";
        public string RatingSourceName => source;
        public bool IsCurrentlyAvailable => available;
        public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => [];

        public Task<decimal?> FetchRatingAsync(string? imdbId, string? tmdbId, string? tvdbId, string mediaType, CancellationToken cancellationToken = default)
        {
            Asked++;
            return Task.FromResult(answer);
        }
    }

    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();

    private MetadataFetchService FetchWith(params IRatingsProvider[] providers) =>
        new([], providers, [], Substitute.For<ILocalMediaReader>(), Substitute.For<IVideoFrameArtworkService>(), _settings);

    private static Movie MovieIn(MediaLibrary library, params ThirdPartyScore[] stored) => new()
    {
        Title = "Heat",
        ImdbId = "tt0113277",
        Library = library,
        MoreRatings = [.. stored]
    };

    private static MediaLibrary Library(string? rating1, string? rating2, params string[] more) => new()
    {
        Name = "Movies",
        Type = LibraryType.Movie,
        ThirdPartyRating1ProviderId = rating1,
        ThirdPartyRating2ProviderId = rating2,
        MoreRatingProviderIds = [.. more]
    };

    [Fact]
    public async Task Every_provider_after_the_first_two_is_asked_in_the_library_order()
    {
        var imdb = new FixedProvider("omdb_imdb", "IMDb", 7.9m);
        var tomatoes = new FixedProvider("mdblist_rotten_tomatoes", "Rotten Tomatoes", 88m);
        var metacritic = new FixedProvider("omdb_metacritic", "Metacritic", 76m);
        var tmdb = new FixedProvider("tmdb_rating", "TMDB", 7.7m);
        var library = Library(imdb.Id, tomatoes.Id, tmdb.Id, metacritic.Id);

        var more = await FetchWith(imdb, tomatoes, metacritic, tmdb).GetMoreRatingsAsync(MovieIn(library), TestContext.Current.CancellationToken);

        more.Should().Equal(FetchedScore.Asked("TMDB", 7.7m), FetchedScore.Asked("Metacritic", 76m));
        imdb.Asked.Should().Be(0);
        tomatoes.Asked.Should().Be(0);
    }

    [Fact]
    public async Task A_provider_already_in_the_first_two_slots_or_listed_twice_is_asked_once()
    {
        var imdb = new FixedProvider("omdb_imdb", "IMDb", 7.9m);
        var tmdb = new FixedProvider("tmdb_rating", "TMDB", 7.7m);
        var library = Library(imdb.Id, null, imdb.Id, tmdb.Id, tmdb.Id, "unknown_provider");

        var more = await FetchWith(imdb, tmdb).GetMoreRatingsAsync(MovieIn(library), TestContext.Current.CancellationToken);

        more.Should().Equal(FetchedScore.Asked("TMDB", 7.7m));
        tmdb.Asked.Should().Be(1);
    }

    [Fact]
    public async Task A_switched_off_provider_is_not_asked_and_does_not_hold_back_the_check()
    {
        var metacritic = new FixedProvider("omdb_metacritic", "Metacritic", 76m);
        _settings.GetPluginSettingAsync(metacritic.Id, PluginSwitch.SettingKey).Returns(PluginSwitch.OffValue);

        var more = await FetchWith(metacritic).GetMoreRatingsAsync(MovieIn(Library(null, null, metacritic.Id)), TestContext.Current.CancellationToken);

        more.Should().Equal(FetchedScore.SwitchedOff("Metacritic"));
        more.Single().NeedsAskingAgain.Should().BeFalse();
        metacritic.Asked.Should().Be(0);
    }

    [Fact]
    public async Task A_provider_out_of_quota_is_not_asked_and_is_asked_again_later()
    {
        var metacritic = new FixedProvider("omdb_metacritic", "Metacritic", 76m, available: false);

        var more = await FetchWith(metacritic).GetMoreRatingsAsync(MovieIn(Library(null, null, metacritic.Id)), TestContext.Current.CancellationToken);

        more.Should().Equal(FetchedScore.NotAsked("Metacritic"));
        more.Single().NeedsAskingAgain.Should().BeTrue();
        metacritic.Asked.Should().Be(0);
    }

    [Fact]
    public async Task A_title_kept_off_the_internet_asks_nobody()
    {
        var tmdb = new FixedProvider("tmdb_rating", "TMDB", 7.7m);
        var library = Library(null, null, tmdb.Id);
        library.Type = LibraryType.HomeVideo;

        (await FetchWith(tmdb).GetMoreRatingsAsync(MovieIn(library), TestContext.Current.CancellationToken)).Should().BeEmpty();
        tmdb.Asked.Should().Be(0);
    }

    [Fact]
    public void Merging_keeps_scores_of_providers_not_asked_and_drops_ones_that_answered_without_a_score()
    {
        var stored = new List<ThirdPartyScore> { new("Metacritic", 70m), new("TMDB", 7.1m), new("Letterboxd", 4.1m) };

        var merged = MoreRatings.Merge(stored,
        [
            FetchedScore.Asked("IMDb", 7.9m),
            FetchedScore.NotAsked("Metacritic"),
            FetchedScore.Asked("TMDB", null),
            FetchedScore.SwitchedOff("Trakt"),
        ]);

        merged.Should().Equal(new ThirdPartyScore("IMDb", 7.9m), new ThirdPartyScore("Metacritic", 70m));
    }

    [Fact]
    public void The_list_after_the_first_two_drops_blanks_duplicates_and_the_first_two()
    {
        RatingProviderLists.More("omdb_imdb", " tmdb_rating ", ["", "tmdb_rating", " omdb_metacritic", "omdb_metacritic", "omdb_imdb", "mdblist_rotten_tomatoes"])
            .Should().Equal("omdb_metacritic", "mdblist_rotten_tomatoes");
    }
}
