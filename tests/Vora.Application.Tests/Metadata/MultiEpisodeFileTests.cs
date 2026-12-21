using Microsoft.Extensions.Options;
using Vora.Application.Actors;
using Vora.Application.Artwork;
using Vora.Application.Collections;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Metadata.Local;
using Vora.Application.Settings;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Metadata;

public class MultiEpisodeFileTests
{
    private const string Tmdb = "tmdb_metadata";
    private const string Tvdb = "tvdb_metadata";

    private readonly IMetadataProvider _tmdb = Provider(Tmdb);
    private readonly IMetadataProvider _tvdb = Provider(Tvdb);

    private static IMetadataProvider Provider(string id)
    {
        var provider = Substitute.For<IMetadataProvider>();
        provider.Id.Returns(id);
        provider.ProviderName.Returns(id);
        provider.FetchEpisodeMetadataAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns((MetadataResult?)null);
        return provider;
    }

    private static MetadataResult Answer(string title, int runtime, string overview, decimal rating = 7, params CastMemberResult[] cast) => new()
    {
        Title = title,
        Overview = overview,
        RuntimeMinutes = runtime,
        Rating = rating,
        TmdbId = $"tmdb-{title}",
        ReleaseDate = new DateOnly(1997, 1, 20),
        Cast = [.. cast]
    };

    private static void Season(IMetadataProvider provider, string showId, int seasonNumber, params (int Number, MetadataResult Answer)[] episodes) =>
        provider.FetchSeasonEpisodesAsync(showId, seasonNumber, Arg.Any<CancellationToken>())
            .Returns(episodes.ToDictionary(episode => episode.Number, episode => episode.Answer));

    private static Episode Episode(int first, int? last, string providerId = Tmdb)
    {
        var library = new MediaLibrary { Name = "Cartoons", Type = LibraryType.TvShow, MetadataProviderId = providerId };
        var show = new TvShow { Title = "Aaahh!!! Real Monsters", TmdbId = "3570", TvdbId = "76080", Library = library };
        var season = new Season { Title = "Season 3", SeasonNumber = 3, TvShow = show, Library = library };
        return new Episode { Title = "S03E32-E33.mkv", EpisodeNumber = first, EndEpisodeNumber = last, Season = season, Library = library };
    }

    private MetadataFetchService Fetch() => new(
        [_tmdb, _tvdb], [], [], Substitute.For<ILocalMediaReader>(), Substitute.For<IVideoFrameArtworkService>(), Substitute.For<ISystemSettingsRepository>());

    [Fact]
    public async Task A_file_holding_two_episodes_gets_both_titles_plots_and_runtimes()
    {
        var guest = new CastMemberResult { TmdbId = 9, Name = "Guest" };
        Season(_tmdb, "3570", 3,
            (32, Answer("Abner Come Home", 11, "Abner runs away.", 7, guest)),
            (33, Answer("Pigs Is Pigs", 11, "Ickis becomes a pig.", 8, guest, new CastMemberResult { TmdbId = 10, Name = "Pig" })));

        var metadata = Assert.IsType<MetadataResult>((await Fetch().GetTextMetadataAsync(Episode(32, 33))).Metadata);

        metadata.Title.Should().Be("Abner Come Home / Pigs Is Pigs");
        metadata.Overview.Should().Be("Abner runs away.\n\nIckis becomes a pig.");
        metadata.RuntimeMinutes.Should().Be(22);
        metadata.Rating.Should().Be(7.5m);
        metadata.TmdbId.Should().Be("tmdb-Abner Come Home");
        metadata.ReleaseDate.Should().Be(new DateOnly(1997, 1, 20));
        metadata.Cast.Select(member => member.Name).Should().Equal("Guest", "Pig");
        await _tmdb.Received(1).FetchSeasonEpisodesAsync("3570", 3, Arg.Any<CancellationToken>());
        await _tmdb.DidNotReceive().FetchEpisodeMetadataAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_season_answer_it_borrows_from_is_left_as_it_was()
    {
        var first = Answer("Abner Come Home", 11, "Abner runs away.");
        Season(_tmdb, "3570", 3, (32, first), (33, Answer("Pigs Is Pigs", 11, "Ickis becomes a pig.")));
        var fetch = Fetch();

        await fetch.GetTextMetadataAsync(Episode(32, 33));
        var alone = await fetch.GetTextMetadataAsync(Episode(32, null));

        alone.Metadata.Should().BeSameAs(first);
        first.Title.Should().Be("Abner Come Home");
        first.RuntimeMinutes.Should().Be(11);
    }

    [Fact]
    public async Task A_three_part_file_names_all_three()
    {
        Season(_tmdb, "3570", 3,
            (1, Answer("Part 1", 22, "One.")), (2, Answer("Part 2", 22, "Two.")), (3, Answer("Part 3", 23, "Three.")));

        var metadata = Assert.IsType<MetadataResult>((await Fetch().GetTextMetadataAsync(Episode(1, 3))).Metadata);

        metadata.Title.Should().Be("Part 1 / Part 2 / Part 3");
        metadata.RuntimeMinutes.Should().Be(67);
    }

    [Fact]
    public async Task An_episode_the_season_lacks_is_asked_for_on_its_own()
    {
        Season(_tmdb, "3570", 3, (32, Answer("Abner Come Home", 11, "Abner runs away.")));
        _tmdb.FetchEpisodeMetadataAsync("3570", 3, 33, Arg.Any<CancellationToken>()).Returns(Answer("Pigs Is Pigs", 11, "Ickis becomes a pig."));

        var metadata = Assert.IsType<MetadataResult>((await Fetch().GetTextMetadataAsync(Episode(32, 33))).Metadata);

        metadata.Title.Should().Be("Abner Come Home / Pigs Is Pigs");
    }

    [Fact]
    public async Task When_the_provider_knows_only_the_first_episode_the_file_keeps_its_title_and_no_runtime_is_guessed()
    {
        var first = Answer("Abner Come Home", 11, "Abner runs away.");
        Season(_tmdb, "3570", 3, (32, first));

        var metadata = (await Fetch().GetTextMetadataAsync(Episode(32, 33))).Metadata;

        metadata.Should().BeSameAs(first);
    }

    [Fact]
    public async Task A_tvdb_library_asks_tvdb_for_every_episode_of_the_file()
    {
        Season(_tvdb, "76080", 3, (32, Answer("Abner Come Home", 11, "A.")), (33, Answer("Pigs Is Pigs", 11, "B.")));

        var metadata = Assert.IsType<MetadataResult>((await Fetch().GetTextMetadataAsync(Episode(32, 33, Tvdb))).Metadata);

        metadata.Title.Should().Be("Abner Come Home / Pigs Is Pigs");
        await _tmdb.DidNotReceive().FetchSeasonEpisodesAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void The_same_title_twice_is_written_once()
    {
        var merged = EpisodeRangeMetadata.Merge([Answer("Finale", 22, "Same."), Answer("Finale", 22, "Same.")]);

        Assert.IsType<MetadataResult>(merged).Title.Should().Be("Finale");
        merged.Overview.Should().Be("Same.");
        merged.RuntimeMinutes.Should().Be(44);
    }

    [Fact]
    public void A_missing_runtime_leaves_the_runtime_unknown_rather_than_half()
    {
        var second = Answer("Pigs Is Pigs", 11, "B.");
        second.RuntimeMinutes = null;

        Assert.IsType<MetadataResult>(EpisodeRangeMetadata.Merge([Answer("Abner Come Home", 11, "A."), second])).RuntimeMinutes.Should().BeNull();
    }

    [Fact]
    public void Without_the_first_episode_there_is_nothing_to_merge()
    {
        EpisodeRangeMetadata.Merge([null, Answer("Pigs Is Pigs", 11, "B.")]).Should().BeNull();
    }

    [Fact]
    public void An_absurd_range_is_cut_to_ten_episodes()
    {
        EpisodeRangeMetadata.Numbers(5, 900).Should().Equal(Enumerable.Range(5, EpisodeRangeMetadata.MaxEpisodes));
        EpisodeRangeMetadata.Numbers(5, null).Should().Equal(5);
        EpisodeRangeMetadata.Numbers(5, 4).Should().Equal(5);
    }

    private static MetadataMappingService Mapper()
    {
        var pluginSettings = Substitute.For<IPluginSettingsProvider>();
        pluginSettings.GetMetadataLanguageAsync().Returns("eng");
        return new MetadataMappingService(Substitute.For<IMediaRepository>(), Substitute.For<IMediaArtworkRepository>(), Substitute.For<IActorRepository>(),
            Substitute.For<ICollectionRepository>(), Substitute.For<IReferenceRepository>(), new ReferenceWriteGate(), Options.Create(new StoragePathsOptions()), pluginSettings, Substitute.For<IMetadataFetchService>());
    }

    private static Episode Measured(TimeSpan? partLength)
    {
        var episode = Episode(32, 33);
        episode.MediaParts = [new MediaPart { FilePath = "/tv/S03E32-E33.mkv", Duration = partLength }];
        if (partLength is { } length) episode.Analysis = new MediaItemAnalysis { MediaItemId = episode.Id, Duration = length };
        return episode;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_refresh_never_replaces_the_length_measured_from_the_file(bool forceOverride)
    {
        var episode = Measured(TimeSpan.FromSeconds(1342));

        await Mapper().ApplyTextMetadataAsync(episode, Answer("Abner Come Home", 11, "A."), forceOverride, Tmdb, "TMDB");

        episode.Analysis?.Duration.Should().Be(TimeSpan.FromSeconds(1342));
    }

    [Fact]
    public async Task A_file_not_measured_yet_takes_the_runtime_until_it_is()
    {
        var episode = Measured(null);
        var merged = EpisodeRangeMetadata.Merge([Answer("Abner Come Home", 11, "A."), Answer("Pigs Is Pigs", 11, "B.")]);

        await Mapper().ApplyTextMetadataAsync(episode, Assert.IsType<MetadataResult>(merged), false, Tmdb, "TMDB");

        episode.Title.Should().Be("Abner Come Home / Pigs Is Pigs");
        episode.SortTitle.Should().Be("Abner Come Home / Pigs Is Pigs");
        episode.Analysis?.Duration.Should().Be(TimeSpan.FromMinutes(22));
    }

    [Fact]
    public async Task A_title_set_by_hand_stays()
    {
        var episode = Measured(TimeSpan.FromMinutes(22));
        episode.Title = "Abner Come Home (and the pig one)";
        episode.LockField(nameof(MediaItem.Title));
        var merged = EpisodeRangeMetadata.Merge([Answer("Abner Come Home", 11, "A."), Answer("Pigs Is Pigs", 11, "B.")]);

        await Mapper().ApplyTextMetadataAsync(episode, Assert.IsType<MetadataResult>(merged), false, Tmdb, "TMDB");

        episode.Title.Should().Be("Abner Come Home (and the pig one)");
    }
}
