using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Posters;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresSeriesMultiAudioTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly DateTime Drawn = new(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);

    private sealed record Seed(string Folder, MediaLibrary Library, TvShow Show, Season One, Season Two, Episode First, Episode Second, MediaPart FirstPart, MediaPart SecondPart, Movie Movie);

    private static MediaAudioTrack Track(string? language, int index = 1, string? title = null) => new() { Language = language, StreamIndex = index, Codec = "eac3", Title = title };

    private static Episode EpisodeWith(Season season, int number, MediaPart? part = null, DateTime? missingSince = null) => new()
    {
        Title = "Episode " + number, EpisodeNumber = number, SeasonId = season.Id, LibraryId = season.LibraryId,
        LastOverlayGeneratedAt = Drawn, MissingSince = missingSince, MediaParts = part == null ? [] : [part],
    };

    private static Season SeasonOf(TvShow show, int number) => new()
    {
        Title = number == 0 ? "Specials" : "Season " + number, SeasonNumber = number, TvShowId = show.Id, LibraryId = show.LibraryId,
        LastOverlayGeneratedAt = Drawn, PosterUrl = $"https://image.tmdb.org/t/p/w500/{Guid.NewGuid():N}.jpg",
    };

    private static MediaPart PartWith(params MediaAudioTrack[] tracks) => new() { FilePath = $"/shows/{Guid.NewGuid():N}.mkv", AudioTracks = tracks.ToList() };

    private async Task<Seed> SeedAsync(CancellationToken cancellationToken, params MediaAudioTrack[] firstEpisodeAudio)
    {
        var library = new MediaLibrary { Name = "Shows " + Guid.NewGuid().ToString("N")[..6], Type = LibraryType.TvShow, FolderPaths = ["/shows"] };
        var show = new TvShow { Title = "Dark", LibraryId = library.Id, LastOverlayGeneratedAt = Drawn, PosterUrl = "https://image.tmdb.org/t/p/w500/dark.jpg" };
        var one = SeasonOf(show, 1);
        var two = SeasonOf(show, 2);
        var folder = Path.Combine(Path.GetTempPath(), "vora-series-" + Guid.NewGuid().ToString("N"));
        var firstPart = PartWith(firstEpisodeAudio.Length > 0 ? firstEpisodeAudio : [Track("ger")]);
        firstPart.FilePath = Path.Combine(folder, "Season 1", "Dark - S01E01.mkv");
        var secondPart = PartWith(Track("eng"), Track("en-US", 2), Track("und", 3), Track(null, 4));
        secondPart.FilePath = Path.Combine(folder, "Season 2", "Dark - S02E01.mkv");
        var first = EpisodeWith(one, 1, firstPart);
        var second = EpisodeWith(two, 1, secondPart);
        var movie = new Movie { Title = "Heat", LibraryId = library.Id, LastOverlayGeneratedAt = null, PosterUrl = "https://image.tmdb.org/t/p/w500/heat.jpg" };

        await using var db = database.NewContext();
        db.AddRange(library, show, one, two, first, second, movie);
        await db.SaveChangesAsync(cancellationToken);
        return new Seed(folder, library, show, one, two, first, second, firstPart, secondPart, movie);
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

    private Task DoAsync(Func<MediaRepository, Task> use) => UseAsync(async repository =>
    {
        await use(repository);
        return true;
    });

    private Task SetAudioAsync(MediaPart part, params MediaAudioTrack[] tracks) =>
        DoAsync(repository => repository.SyncMediaTracksAsync(part.Id, [], tracks.ToList(), []));

    private async Task<List<Guid>> StaleAsync(Seed seed, CancellationToken cancellationToken)
    {
        await using var db = database.NewContext();
        return await db.MediaItems
            .Where(m => m.LastOverlayGeneratedAt == null && (m.Id == seed.Show.Id || (m is Season && ((Season)m).TvShowId == seed.Show.Id)))
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);
    }

    private async Task<SeriesMultiAudio> VerdictAsync(Guid showOrSeasonId) =>
        OverlayAudioLanguages.Series(await UseAsync(r => r.GetSeriesAudioTracksAsync(showOrSeasonId)));

    private async Task<bool> SeasonHasItAsync(Season season) => (await VerdictAsync(season.Id)).Seasons.Contains(season.Id);

    [Fact]
    public async Task A_season_draws_the_tag_when_every_checked_episode_has_two_languages_and_its_show_follows()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        await AddAsync(cancellationToken,
            EpisodeWith(seed.One, 2, PartWith(Track("deu"), Track("en", 2))),
            EpisodeWith(seed.One, 3),
            EpisodeWith(seed.One, 4, PartWith(Track("und"), Track(null, 2))));

        (await SeasonHasItAsync(seed.One)).Should().BeFalse();

        await SetAudioAsync(seed.FirstPart, Track("ger"), Track("eng", 2));

        (await SeasonHasItAsync(seed.One)).Should().BeTrue();
        (await SeasonHasItAsync(seed.Two)).Should().BeFalse();
        (await VerdictAsync(seed.Show.Id)).Show.Should().BeTrue();
    }

    [Fact]
    public async Task One_single_language_episode_keeps_the_tag_off_its_season_and_a_show_with_no_such_season()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        await AddAsync(cancellationToken,
            EpisodeWith(seed.One, 2, PartWith(Track("deu"), Track("eng", 2))),
            EpisodeWith(seed.Two, 2, PartWith(Track("fre"))));

        var show = await VerdictAsync(seed.Show.Id);

        show.Seasons.Should().BeEmpty();
        show.Show.Should().BeFalse();
    }

    [Fact]
    public async Task Languages_count_across_an_episodes_files_but_not_across_episodes()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        await AddAsync(cancellationToken, new MediaPart { FilePath = "/shows/second-copy.mkv", MediaItemId = seed.Second.Id, AudioTracks = [Track("jpn")] });

        (await SeasonHasItAsync(seed.Two)).Should().BeTrue();
        (await SeasonHasItAsync(seed.One)).Should().BeFalse();
    }

    [Fact]
    public async Task A_missing_episode_is_left_out_of_its_season()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        await AddAsync(cancellationToken,
            EpisodeWith(seed.One, 2, PartWith(Track("deu"), Track("eng", 2))),
            EpisodeWith(seed.One, 3, PartWith(Track("deu"), Track("fre", 2)), missingSince: Drawn));
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.Id == seed.First.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.MissingSince, Drawn), cancellationToken);
        }

        (await SeasonHasItAsync(seed.One)).Should().BeTrue();
    }

    [Fact]
    public async Task A_commentary_in_a_second_language_does_not_tag_the_season()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);

        await SetAudioAsync(seed.FirstPart, Track("ger"), Track("eng", 2, "Commentary by the cast"));

        (await SeasonHasItAsync(seed.One)).Should().BeFalse();
        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_dual_language_specials_season_is_redrawn_but_does_not_tag_the_show()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        var specials = SeasonOf(seed.Show, 0);
        var specialPart = PartWith(Track("ger"));
        await AddAsync(cancellationToken, specials, EpisodeWith(specials, 1, specialPart));

        await SetAudioAsync(specialPart, Track("ger"), Track("eng", 2));

        var show = await VerdictAsync(seed.Show.Id);
        show.Seasons.Should().BeEquivalentTo([specials.Id]);
        show.Show.Should().BeFalse();
        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([specials.Id]);
    }

    [Fact]
    public async Task Audio_that_flips_the_verdict_sends_the_season_and_show_to_be_redrawn()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);

        await SetAudioAsync(seed.FirstPart, Track("ger"));
        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();

        await SetAudioAsync(seed.FirstPart, Track("ger"), Track("eng", 2));

        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, seed.One.Id]);
        (await UseAsync(r => r.GetSeriesPostersAwaitingOverlayAsync(seed.First.Id))).Should().BeEquivalentTo(
            [new SeriesPoster(seed.Show.Id, seed.Library.Id, true), new SeriesPoster(seed.One.Id, seed.Library.Id, false)]);
        (await UseAsync(r => r.GetSeriesPostersAwaitingOverlayAsync(seed.One.Id))).Should().HaveCount(2);
        (await UseAsync(r => r.GetSeriesPostersAwaitingOverlayAsync(seed.Show.Id))).Should().HaveCount(2);
        (await UseAsync(r => r.GetSeriesPostersAwaitingOverlayAsync(seed.Movie.Id))).Should().BeEmpty();
    }

    [Fact]
    public async Task A_new_episode_file_of_a_single_language_show_redraws_nothing()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        var episode = EpisodeWith(seed.Two, 2);
        await AddAsync(cancellationToken, episode);
        var part = new MediaPart { FilePath = "/shows/dark-s02e02.mkv", MediaItemId = episode.Id };

        await DoAsync(r => r.AddMediaPartAsync(part));
        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();

        await SetAudioAsync(part, Track("eng"));

        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task Re_tagging_the_same_languages_another_way_redraws_nothing()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken, Track("ger"), Track("eng", 2));

        await SetAudioAsync(seed.SecondPart, Track("en"), Track("English", 2), Track(null, 3));
        await SetAudioAsync(seed.FirstPart, Track("deu"), Track("en", 2));

        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task An_episode_whose_file_goes_missing_sends_its_season_and_show_back_and_names_its_season()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken, Track("ger"), Track("eng", 2));

        var missing = await UseAsync(r => r.MarkMediaMissingByFilePathAsync(seed.FirstPart.FilePath));

        missing.SeasonId.Should().Be(seed.One.Id);
        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, seed.One.Id]);
    }

    [Fact]
    public async Task A_folder_going_missing_sends_back_the_posters_whose_verdict_changed()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken, Track("ger"), Track("eng", 2));

        var missing = await UseAsync(r => r.MarkMediaMissingUnderPathAsync(seed.Folder));

        missing.Seasons.Should().BeEquivalentTo([seed.One.Id, seed.Two.Id]);
        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, seed.One.Id]);
    }

    [Fact]
    public async Task Restoring_a_dual_language_episode_from_the_trash_sends_its_posters_back()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        var three = SeasonOf(seed.Show, 3);
        var trashed = EpisodeWith(three, 1, PartWith(Track("eng"), Track("fre", 2)), missingSince: Drawn);
        await AddAsync(cancellationToken, three, trashed);

        await DoAsync(r => r.RestoreMissingMediaAsync(trashed.Id));

        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, three.Id]);
    }

    [Fact]
    public async Task Refreshing_a_show_after_a_duplicate_merge_sends_all_its_posters_back()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);

        await DoAsync(r => r.RefreshShowStateAsync(seed.Show.Id));

        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, seed.One.Id, seed.Two.Id]);
    }

    [Fact]
    public async Task Deleting_a_live_episode_sends_its_posters_back_and_purging_a_trashed_one_does_not()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken, Track("ger"), Track("eng", 2));
        var trashed = EpisodeWith(seed.One, 2, PartWith(Track("eng")), missingSince: Drawn);
        await AddAsync(cancellationToken, trashed);

        await DoAsync(r => r.DeleteMediaItemAsync(trashed.Id));
        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();

        await DoAsync(r => r.DeleteMediaItemAsync(seed.First.Id));
        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, seed.One.Id]);
    }

    [Fact]
    public async Task Deleting_the_only_dual_language_season_sends_the_show_poster_back()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken, Track("ger"), Track("eng", 2));

        await DoAsync(r => r.DeleteMediaItemAsync(seed.One.Id));

        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id]);
    }

    [Fact]
    public async Task Deleting_an_english_only_episode_of_an_english_only_show_redraws_nothing()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);

        await DoAsync(r => r.DeleteMediaItemAsync(seed.Second.Id));

        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task Deleting_the_dual_language_copy_of_an_episode_takes_the_tag_off_its_season()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken, Track("ger"), Track("eng", 2));
        var englishCopy = new MediaPart { FilePath = "/shows/dark-s01e01-2160p.mkv", MediaItemId = seed.First.Id, AudioTracks = [Track("eng")] };
        await AddAsync(cancellationToken, englishCopy);

        Guid? changed;
        await using (var db = database.NewContext())
        {
            var dedupe = new MediaDedupeRepository(db);
            var dualCopy = await dedupe.GetMediaPartByIdAsync(seed.FirstPart.Id);
            changed = await dedupe.DeleteMediaPartAsync(dualCopy.Should().NotBeNull().And.Subject.As<MediaPart>());
        }

        changed.Should().Be(seed.One.Id);
        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, seed.One.Id]);
    }

    [Fact]
    public async Task Deleting_a_copy_with_the_same_languages_changes_no_poster()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken, Track("ger"), Track("eng", 2));
        var otherCopy = new MediaPart { FilePath = "/shows/dark-s01e01-720p.mkv", MediaItemId = seed.First.Id, AudioTracks = [Track("deu"), Track("en", 2)] };
        await AddAsync(cancellationToken, otherCopy);

        Guid? changed;
        await using (var db = database.NewContext())
        {
            var dedupe = new MediaDedupeRepository(db);
            var copy = await dedupe.GetMediaPartByIdAsync(otherCopy.Id);
            changed = await dedupe.DeleteMediaPartAsync(copy.Should().NotBeNull().And.Subject.As<MediaPart>());
        }

        changed.Should().BeNull();
        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_scan_removing_the_dual_language_copy_of_an_episode_takes_the_tag_off_its_season()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken, Track("ger"), Track("eng", 2));
        await AddAsync(cancellationToken, new MediaPart { FilePath = "/shows/dark-s01e01-2160p.mkv", MediaItemId = seed.First.Id, AudioTracks = [Track("eng")] });

        await DoAsync(r => r.DeleteMediaByFilePathAsync(seed.FirstPart.FilePath));

        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, seed.One.Id]);
    }

    [Fact]
    public async Task A_poster_with_no_artwork_is_not_awaiting_a_redraw()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.Id == seed.One.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.PosterUrl, (string?)null).SetProperty(m => m.LastOverlayGeneratedAt, (DateTime?)null), cancellationToken);
            await db.MediaItems.Where(m => m.Id == seed.Two.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastOverlayGeneratedAt, (DateTime?)null), cancellationToken);
        }

        (await UseAsync(r => r.GetSeriesPostersAwaitingOverlayAsync(seed.Show.Id))).Should().BeEquivalentTo([new SeriesPoster(seed.Two.Id, seed.Library.Id, false)]);
    }
}
