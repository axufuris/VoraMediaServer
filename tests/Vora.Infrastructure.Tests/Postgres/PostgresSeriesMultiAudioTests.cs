using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Posters;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresSeriesMultiAudioTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly DateTime Drawn = new(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);
    private const string WithTag = """[{"type":"resolution"},{"type":"multi_audio"}]""";
    private const string WithoutTag = """[{"type":"resolution","previewImage":"/Overlays/MultiAudio/multi_audio.png"}]""";

    private sealed record Seed(MediaLibrary Library, TvShow Show, Season One, Season Two, Episode First, Episode Second, MediaPart FirstPart, MediaPart SecondPart, Movie Movie);

    private static MediaAudioTrack Track(string? language, int index = 1) => new() { Language = language, StreamIndex = index, Codec = "eac3" };

    private static Episode EpisodeWith(Season season, int number, MediaPart? part = null, DateTime? missingSince = null) => new()
    {
        Title = "Episode " + number, EpisodeNumber = number, SeasonId = season.Id, LibraryId = season.LibraryId,
        LastOverlayGeneratedAt = Drawn, MissingSince = missingSince, MediaParts = part == null ? [] : [part],
    };

    private static MediaPart PartWith(params MediaAudioTrack[] tracks) => new() { FilePath = $"/shows/{Guid.NewGuid():N}.mkv", AudioTracks = tracks.ToList() };

    private async Task ClearTemplatesAsync(CancellationToken cancellationToken)
    {
        await using var db = database.NewContext();
        await db.OverlayTemplates.ExecuteDeleteAsync(cancellationToken);
    }

    private async Task<Seed> SeedAsync(string layout, CancellationToken cancellationToken, bool templates = true)
    {
        var library = new MediaLibrary { Name = "Shows " + Guid.NewGuid().ToString("N")[..6], Type = LibraryType.TvShow, FolderPaths = ["/shows"] };
        var show = new TvShow { Title = "Dark", LibraryId = library.Id, LastOverlayGeneratedAt = Drawn };
        var one = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = library.Id, LastOverlayGeneratedAt = Drawn };
        var two = new Season { Title = "Season 2", SeasonNumber = 2, TvShowId = show.Id, LibraryId = library.Id, LastOverlayGeneratedAt = Drawn };
        var firstPart = PartWith(Track("ger"));
        var secondPart = PartWith(Track("eng"), Track("en-US", 2), Track("und", 3), Track(null, 4));
        var first = EpisodeWith(one, 1, firstPart);
        var second = EpisodeWith(two, 1, secondPart);
        var movie = new Movie { Title = "Heat", LibraryId = library.Id, LastOverlayGeneratedAt = null };

        if (templates) await ClearTemplatesAsync(cancellationToken);
        await using var db = database.NewContext();
        db.AddRange(library, show, one, two, first, second, movie);
        if (templates)
        {
            db.AddRange(
                new OverlayTemplate { TargetMediaType = "TvShow", ConfigurationJson = layout },
                new OverlayTemplate { TargetMediaType = "Season", ConfigurationJson = layout });
        }
        await db.SaveChangesAsync(cancellationToken);
        return new Seed(library, show, one, two, first, second, firstPart, secondPart, movie);
    }

    private async Task AddAsync(CancellationToken cancellationToken, params object[] entities)
    {
        await using var db = database.NewContext();
        db.AddRange(entities);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<T> UseAsync<T>(Func<MediaRepository, Task<T>> use)
    {
        await using var db = database.NewContext();
        return await use(new MediaRepository(NullLogger<MediaRepository>.Instance, db));
    }

    private Task SetAudioAsync(MediaPart part, params MediaAudioTrack[] tracks) => UseAsync(async repository =>
    {
        await repository.SyncMediaTracksAsync(part.Id, [], tracks.ToList(), []);
        return true;
    });

    private async Task<List<Guid>> StaleAsync(Seed seed, CancellationToken cancellationToken)
    {
        await using var db = database.NewContext();
        Guid[] ids = [seed.Show.Id, seed.One.Id, seed.Two.Id];
        return await db.MediaItems.Where(m => ids.Contains(m.Id) && m.LastOverlayGeneratedAt == null).Select(m => m.Id).ToListAsync(cancellationToken);
    }

    private Task<bool> MultiAudioAsync(Guid showOrSeasonId) => UseAsync(r => r.SeriesHasMultipleAudioAsync(showOrSeasonId));

    [Fact]
    public async Task A_season_draws_the_tag_when_every_analysed_episode_has_two_languages_and_its_show_follows()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(WithTag, cancellationToken);
        await AddAsync(cancellationToken,
            EpisodeWith(seed.One, 2, PartWith(Track("deu"), Track("en", 2))),
            EpisodeWith(seed.One, 3),
            EpisodeWith(seed.One, 4, PartWith(Track("und"), Track(null, 2))));

        (await MultiAudioAsync(seed.One.Id)).Should().BeFalse();

        await SetAudioAsync(seed.FirstPart, Track("ger"), Track("eng", 2));

        (await MultiAudioAsync(seed.One.Id)).Should().BeTrue();
        (await MultiAudioAsync(seed.Two.Id)).Should().BeFalse();
        (await MultiAudioAsync(seed.Show.Id)).Should().BeTrue();
    }

    [Fact]
    public async Task One_single_language_episode_keeps_the_tag_off_its_season_and_a_show_with_no_such_season()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(WithTag, cancellationToken);
        await AddAsync(cancellationToken,
            EpisodeWith(seed.One, 2, PartWith(Track("deu"), Track("eng", 2))),
            EpisodeWith(seed.Two, 2, PartWith(Track("fre"))));

        (await MultiAudioAsync(seed.One.Id)).Should().BeFalse();
        (await MultiAudioAsync(seed.Two.Id)).Should().BeFalse();
        (await MultiAudioAsync(seed.Show.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task Languages_count_across_an_episodes_files_but_not_across_episodes()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(WithTag, cancellationToken);
        await AddAsync(cancellationToken, new MediaPart { FilePath = "/shows/second-copy.mkv", MediaItemId = seed.Second.Id, AudioTracks = [Track("jpn")] });

        (await MultiAudioAsync(seed.Two.Id)).Should().BeTrue();
        (await MultiAudioAsync(seed.One.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task A_missing_episode_is_left_out_of_its_season()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(WithTag, cancellationToken);
        await AddAsync(cancellationToken,
            EpisodeWith(seed.One, 2, PartWith(Track("deu"), Track("eng", 2))),
            EpisodeWith(seed.One, 3, PartWith(Track("deu"), Track("fre", 2)), missingSince: Drawn));
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.Id == seed.First.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.MissingSince, Drawn), cancellationToken);
        }

        (await MultiAudioAsync(seed.One.Id)).Should().BeTrue();
    }

    [Fact]
    public async Task New_audio_languages_send_the_season_and_show_to_be_redrawn()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(WithTag, cancellationToken);

        await SetAudioAsync(seed.FirstPart, Track("ger"));
        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();

        await SetAudioAsync(seed.FirstPart, Track("ger"), Track("eng", 2));

        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, seed.One.Id]);
        (await UseAsync(r => r.GetSeriesPostersAwaitingMultiAudioAsync(seed.First.Id))).Should().BeEquivalentTo([seed.Show.Id, seed.One.Id]);
        (await UseAsync(r => r.GetSeriesPostersAwaitingMultiAudioAsync(seed.One.Id))).Should().BeEquivalentTo([seed.Show.Id, seed.One.Id]);
        (await UseAsync(r => r.GetSeriesPostersAwaitingMultiAudioAsync(seed.Movie.Id))).Should().BeEmpty();
    }

    [Fact]
    public async Task Re_tagging_the_same_languages_another_way_redraws_nothing()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(WithTag, cancellationToken);

        await SetAudioAsync(seed.SecondPart, Track("en"), Track("English", 2), Track(null, 3));
        await SetAudioAsync(seed.FirstPart, Track("deu"), Track("und", 2));

        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task Posters_are_sent_back_by_the_template_their_own_library_draws()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        await ClearTemplatesAsync(cancellationToken);
        var tagged = await SeedAsync(WithTag, cancellationToken, templates: false);
        var plain = await SeedAsync(WithTag, cancellationToken, templates: false);
        await AddAsync(cancellationToken,
            new OverlayTemplate { TargetMediaType = "TvShow", ConfigurationJson = WithoutTag },
            new OverlayTemplate { TargetMediaType = "Season", ConfigurationJson = WithoutTag },
            new OverlayTemplate { TargetMediaType = "Season", ConfigurationJson = WithTag, TargetLibraryId = tagged.Library.Id });

        await SetAudioAsync(tagged.FirstPart, Track("ger"), Track("eng", 2));
        await SetAudioAsync(plain.FirstPart, Track("ger"), Track("eng", 2));

        (await StaleAsync(tagged, cancellationToken)).Should().BeEquivalentTo([tagged.One.Id]);
        (await StaleAsync(plain, cancellationToken)).Should().BeEmpty();
        (await UseAsync(r => r.GetSeriesPostersAwaitingMultiAudioAsync(tagged.First.Id))).Should().BeEquivalentTo([tagged.One.Id]);
        (await UseAsync(r => r.GetSeriesPostersAwaitingMultiAudioAsync(plain.First.Id))).Should().BeEmpty();
    }

    [Fact]
    public async Task An_episode_whose_file_goes_missing_sends_its_posters_back_and_names_its_season()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(WithTag, cancellationToken);

        var missing = await UseAsync(r => r.MarkMediaMissingByFilePathAsync(seed.FirstPart.FilePath));

        missing.SeasonId.Should().Be(seed.One.Id);
        (await StaleAsync(seed, cancellationToken)).Should().Contain([seed.Show.Id]);
    }

    [Fact]
    public async Task Deleting_a_live_episode_sends_its_posters_back_and_purging_a_trashed_one_does_not()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(WithTag, cancellationToken);
        var trashed = EpisodeWith(seed.Two, 2, PartWith(Track("eng"), Track("fre", 2)), missingSince: Drawn);
        await AddAsync(cancellationToken, trashed);

        await UseAsync(async r => { await r.DeleteMediaItemAsync(trashed.Id); return true; });
        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();

        await UseAsync(async r => { await r.DeleteMediaItemAsync(seed.Second.Id); return true; });
        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, seed.Two.Id]);
    }

    [Fact]
    public async Task Deleting_a_season_sends_the_show_poster_back()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(WithTag, cancellationToken);

        await UseAsync(async r => { await r.DeleteMediaItemAsync(seed.Two.Id); return true; });

        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id]);
    }

    [Fact]
    public async Task Nothing_is_redrawn_when_neither_poster_type_has_the_tag()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(WithoutTag, cancellationToken);

        await SetAudioAsync(seed.FirstPart, Track("ger"), Track("eng", 2));
        await UseAsync(async r => { await r.DeleteMediaItemAsync(seed.Second.Id); return true; });

        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();
        (await UseAsync(r => r.GetSeriesPostersAwaitingMultiAudioAsync(seed.First.Id))).Should().BeEmpty();
    }
}
