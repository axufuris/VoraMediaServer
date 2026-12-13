using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Artwork;
using Vora.Application.Libraries;
using Vora.Application.Metadata;
using Vora.Application.Metadata.Local;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Metadata;

public class RatingsSlotTests
{
    private sealed class QuotaProvider(string id, decimal? answer, bool runsOutWhileAsked) : IRatingsProvider
    {
        public bool Available { get; private set; } = true;
        public string Id => id;
        public string Name => id;
        public string Version => "1.0";
        public string Description => id;
        public bool IsSystemPlugin => true;
        public string Type => "Ratings";
        public string RatingSourceName => "Rotten Tomatoes";
        public bool IsCurrentlyAvailable => Available;
        public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => [];

        public Task<decimal?> FetchRatingAsync(string? imdbId, string? tmdbId, string? tvdbId, string mediaType, CancellationToken cancellationToken = default)
        {
            if (runsOutWhileAsked) Available = false;
            return Task.FromResult(answer);
        }
    }

    private static MetadataFetchService FetchWith(IRatingsProvider provider) =>
        new([], [provider], [], Substitute.For<ILocalMediaReader>(), Substitute.For<IVideoFrameArtworkService>(), Substitute.For<Vora.Application.Settings.ISystemSettingsRepository>());

    private static Movie MovieIn(string rating2ProviderId) => new()
    {
        Title = "Heat",
        ImdbId = "tt0113277",
        Library = new MediaLibrary { Name = "Movies", Type = LibraryType.Movie, ThirdPartyRating2ProviderId = rating2ProviderId }
    };

    [Fact]
    public async Task A_lookup_refused_for_quota_is_not_counted_as_asked()
    {
        var provider = new QuotaProvider("mdblist_rotten_tomatoes", answer: null, runsOutWhileAsked: true);

        var ratings = await FetchWith(provider).GetRatingsAsync(MovieIn(provider.Id), TestContext.Current.CancellationToken);

        ratings.Rating2.Should().BeNull();
        ratings.Name2.Should().BeNull();
    }

    [Fact]
    public async Task A_provider_that_answered_and_has_no_score_counts_as_asked()
    {
        var provider = new QuotaProvider("mdblist_rotten_tomatoes", answer: null, runsOutWhileAsked: false);

        var ratings = await FetchWith(provider).GetRatingsAsync(MovieIn(provider.Id), TestContext.Current.CancellationToken);

        ratings.Name2.Should().Be("Rotten Tomatoes");
    }

    [Fact]
    public async Task The_last_score_before_the_quota_runs_out_is_kept()
    {
        var provider = new QuotaProvider("mdblist_rotten_tomatoes", answer: 91m, runsOutWhileAsked: true);

        var ratings = await FetchWith(provider).GetRatingsAsync(MovieIn(provider.Id), TestContext.Current.CancellationToken);

        (ratings.Rating2, ratings.Name2).Should().Be((91m, "Rotten Tomatoes"));
    }

    [Theory]
    [InlineData(LibraryType.Movie, "tmdb_rating", "omdb_rotten_tomatoes", true, true, "tmdb_rating", "mdblist_rotten_tomatoes")]
    [InlineData(LibraryType.TvShow, "omdb_imdb", "omdb_rotten_tomatoes", true, false, "omdb_imdb", "mdblist_rotten_tomatoes")]
    [InlineData(LibraryType.Movie, "tmdb_rating", "omdb_rotten_tomatoes", false, true, "tmdb_rating", "omdb_metacritic")]
    [InlineData(LibraryType.TvShow, "tmdb_rating", "omdb_rotten_tomatoes", false, true, "tmdb_rating", null)]
    [InlineData(LibraryType.Movie, "omdb_imdb", "omdb_rotten_tomatoes", false, false, "omdb_imdb", null)]
    [InlineData(LibraryType.Movie, "omdb_metacritic", "omdb_rotten_tomatoes", false, true, "omdb_metacritic", null)]
    [InlineData(LibraryType.Movie, "omdb_rotten_tomatoes", "omdb_rotten_tomatoes", true, true, "mdblist_rotten_tomatoes", null)]
    [InlineData(LibraryType.Movie, "omdb_rotten_tomatoes", "tmdb_rating", true, true, "mdblist_rotten_tomatoes", "tmdb_rating")]
    public void A_retired_OMDb_Rotten_Tomatoes_slot_moves_to_MDbList_else_to_Metacritic_for_movies(
        LibraryType type, string slot1, string slot2, bool hasMdbListKey, bool hasOmdbKey, string? expected1, string? expected2)
    {
        RetiredRatingsProviders.Replace(type, slot1, slot2, hasMdbListKey, hasOmdbKey).Should().Be((expected1, expected2));
    }

    [Fact]
    public async Task Libraries_on_the_retired_provider_are_moved_and_asked_again()
    {
        var libraries = Substitute.For<ILibraryRepository>();
        var settings = Substitute.For<ISystemSettingsRepository>();
        var queue = Substitute.For<ITaskQueueManager>();
        var movies = new MediaLibrary { Id = Guid.NewGuid(), Name = "Movies", Type = LibraryType.Movie, ThirdPartyRating1ProviderId = "tmdb_rating", ThirdPartyRating2ProviderId = "omdb_rotten_tomatoes" };
        var shows = new MediaLibrary { Id = Guid.NewGuid(), Name = "Shows", Type = LibraryType.TvShow, ThirdPartyRating1ProviderId = "omdb_imdb", ThirdPartyRating2ProviderId = "tmdb_rating" };
        libraries.GetAllLibrariesAsync().Returns([movies, shows]);
        settings.GetPluginSettingAsync("mdblist_collection_sync", "api_key").Returns("key");

        await new RetiredRatingsProviders(libraries, settings, queue, NullLogger<RetiredRatingsProviders>.Instance).MoveLibrariesOffAsync();

        movies.ThirdPartyRating2ProviderId.Should().Be("mdblist_rotten_tomatoes");
        await libraries.Received(1).UpdateLibraryAsync(movies);
        await libraries.Received(1).ForgetRatingsChecksAsync(movies.Id);
        queue.Received(1).QueueRefreshLibraryRatings(movies.Id, false, null);
        await libraries.DidNotReceive().UpdateLibraryAsync(shows);
        queue.DidNotReceive().QueueRefreshLibraryRatings(shows.Id, Arg.Any<bool>(), Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task Nothing_moves_when_no_library_uses_the_retired_provider()
    {
        var libraries = Substitute.For<ILibraryRepository>();
        var settings = Substitute.For<ISystemSettingsRepository>();
        libraries.GetAllLibrariesAsync().Returns([new MediaLibrary { Name = "Movies", Type = LibraryType.Movie, ThirdPartyRating1ProviderId = "omdb_imdb", ThirdPartyRating2ProviderId = "mdblist_rotten_tomatoes" }]);

        await new RetiredRatingsProviders(libraries, settings, Substitute.For<ITaskQueueManager>(), NullLogger<RetiredRatingsProviders>.Instance).MoveLibrariesOffAsync();

        await libraries.DidNotReceive().UpdateLibraryAsync(Arg.Any<MediaLibrary>());
        await settings.DidNotReceive().GetPluginSettingAsync(Arg.Any<string>(), Arg.Any<string>());
    }
}
