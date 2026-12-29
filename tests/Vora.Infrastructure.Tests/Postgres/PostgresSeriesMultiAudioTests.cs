using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Media;
using Vora.Application.Posters;
using Vora.Application.Posters.Providers;
using Vora.Application.Settings;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Posters;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresSeriesMultiAudioTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly DateTime Drawn = new(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);
    private const string MultiAudioLayout = """[{"type":"multi_audio"}]""";
    private const string ResolutionLayout = """[{"type":"resolution"}]""";
    private static readonly SeriesCanvases Everywhere = new(Shows: true, Seasons: true);

    private ISeriesMultiAudioCanvases Templates => new StoredTemplates(database);

    private sealed class StoredTemplates(PostgresDatabase database) : ISeriesMultiAudioCanvases
    {
        public async Task<SeriesCanvases> InLibraryAsync(Guid libraryId)
        {
            await using var db = database.NewContext();
            return SeriesCanvases.InLibrary(await db.OverlayTemplates.AsNoTracking().ToListAsync(), libraryId);
        }

        public Task<bool> AnyAsync() => Task.FromResult(true);

        public void Forget()
        {
        }
    }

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

    private Task<Seed> SeedAsync(CancellationToken cancellationToken, params MediaAudioTrack[] firstEpisodeAudio) =>
        SeedAsync(cancellationToken, MultiAudioLayout, firstEpisodeAudio);

    private async Task<Seed> SeedAsync(CancellationToken cancellationToken, string seriesLayout, params MediaAudioTrack[] firstEpisodeAudio)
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
        db.AddRange(library, show, one, two, first, second, movie,
            new OverlayTemplate { Name = "Shows", TargetMediaType = "TvShow", TargetLibraryId = library.Id, ConfigurationJson = seriesLayout },
            new OverlayTemplate { Name = "Seasons", TargetMediaType = "Season", TargetLibraryId = library.Id, ConfigurationJson = seriesLayout });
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

    private Task SetAudioAsync(MediaPart part, params MediaAudioTrack[] tracks) => SetAudioOnAsync(Everywhere, part, tracks);

    private Task SetAudioOnAsync(SeriesCanvases canvases, MediaPart part, params MediaAudioTrack[] tracks) =>
        DoAsync(repository => repository.SyncMediaTracksAsync(part.Id, [], tracks.ToList(), [], canvases));

    private sealed class SeriesTrackReads : DbCommandInterceptor
    {
        public int Count;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("MediaAudioTracks", StringComparison.Ordinal) && command.CommandText.Contains("SeasonId", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref Count);
            }
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private Task<int> SeriesTrackReadsWhileAsync(SeriesCanvases canvases, MediaPart part, params MediaAudioTrack[] tracks) =>
        SeriesTrackReadsWhileAsync(repository => repository.SyncMediaTracksAsync(part.Id, [], tracks.ToList(), [], canvases));

    private async Task<int> SeriesTrackReadsWhileAsync(Func<MediaRepository, Task> use)
    {
        var reads = new SeriesTrackReads();
        await using var db = database.NewContext(reads);
        await use(new MediaRepository(NullLogger<MediaRepository>.Instance, db));
        return reads.Count;
    }

    private async Task ClearStampsAsync(Seed seed, CancellationToken cancellationToken)
    {
        await using var db = database.NewContext();
        await db.MediaItems.Where(m => m.Id == seed.Show.Id || m.Id == seed.One.Id || m.Id == seed.Two.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastOverlayGeneratedAt, (DateTime?)null), cancellationToken);
    }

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
        (await UseAsync(r => r.GetSeriesPostersAwaitingOverlayAsync(seed.Show.Id))).Should().BeEquivalentTo(
            [new SeriesPoster(seed.Show.Id, seed.Library.Id, true), new SeriesPoster(seed.One.Id, seed.Library.Id, false)]);
        (await UseAsync(r => r.GetShowWithPostersAwaitingOverlayAsync(seed.First.Id, Templates))).Should().Be(seed.Show.Id);
        (await UseAsync(r => r.GetShowWithPostersAwaitingOverlayAsync(seed.One.Id, Templates))).Should().Be(seed.Show.Id);
        (await UseAsync(r => r.GetShowWithPostersAwaitingOverlayAsync(seed.Show.Id, Templates))).Should().Be(seed.Show.Id);
        (await UseAsync(r => r.GetShowWithPostersAwaitingOverlayAsync(seed.Movie.Id, Templates))).Should().BeNull();
        (await UseAsync(r => r.GetShowWithPostersAwaitingOverlayAsync(seed.Second.Id, Templates))).Should().Be(seed.Show.Id);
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
    public async Task An_episode_whose_file_goes_missing_sends_its_season_and_show_back_and_names_its_show()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken, Track("ger"), Track("eng", 2));

        var missing = await UseAsync(r => r.MarkMediaMissingByFilePathAsync(seed.FirstPart.FilePath, Templates));

        missing.ShowId.Should().Be(seed.Show.Id);
        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, seed.One.Id]);
    }

    [Fact]
    public async Task A_folder_going_missing_sends_back_the_posters_whose_verdict_changed()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken, Track("ger"), Track("eng", 2));

        var missing = await UseAsync(r => r.MarkMediaMissingUnderPathAsync(seed.Folder, Templates));

        missing.Shows.Should().BeEquivalentTo([seed.Show.Id]);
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

        (await UseAsync(r => r.RestoreMissingMediaAsync(trashed.Id, Templates))).Should().Be(seed.Show.Id);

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

        (await UseAsync(r => r.DeleteMediaItemAsync(trashed.Id, Templates))).Should().BeNull();
        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();

        (await UseAsync(r => r.DeleteMediaItemAsync(seed.First.Id, Templates))).Should().Be(seed.Show.Id);
        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, seed.One.Id]);
    }

    [Fact]
    public async Task Deleting_the_only_dual_language_season_sends_the_show_poster_back()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken, Track("ger"), Track("eng", 2));

        await DoAsync(r => r.DeleteMediaItemAsync(seed.One.Id, Templates));

        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id]);
    }

    [Fact]
    public async Task Deleting_an_english_only_episode_of_an_english_only_show_redraws_nothing()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);

        await DoAsync(r => r.DeleteMediaItemAsync(seed.Second.Id, Templates));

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

        RemovedPart changed;
        await using (var db = database.NewContext())
        {
            var dedupe = new MediaDedupeRepository(db);
            var dualCopy = await dedupe.GetMediaPartByIdAsync(seed.FirstPart.Id);
            changed = await dedupe.DeleteMediaPartAsync(dualCopy.Should().NotBeNull().And.Subject.As<MediaPart>(), Templates);
        }

        changed.ShowId.Should().Be(seed.Show.Id);
        changed.PosterToRedraw.Should().Be(seed.First.Id);
        (await StampOfAsync(seed.First.Id, cancellationToken)).Should().BeNull();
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

        RemovedPart changed;
        await using (var db = database.NewContext())
        {
            var dedupe = new MediaDedupeRepository(db);
            var copy = await dedupe.GetMediaPartByIdAsync(otherCopy.Id);
            changed = await dedupe.DeleteMediaPartAsync(copy.Should().NotBeNull().And.Subject.As<MediaPart>(), Templates);
        }

        changed.Should().Be(RemovedPart.None);
        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_scan_removing_the_dual_language_copy_of_an_episode_takes_the_tag_off_its_season()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken, Track("ger"), Track("eng", 2));
        await AddAsync(cancellationToken, new MediaPart { FilePath = "/shows/dark-s01e01-2160p.mkv", MediaItemId = seed.First.Id, AudioTracks = [Track("eng")] });

        var removed = await UseAsync(r => r.DeleteMediaByFilePathAsync(seed.FirstPart.FilePath, Templates));

        removed.Should().Be(new RemovedPart(seed.Show.Id, seed.First.Id));
        (await StampOfAsync(seed.First.Id, cancellationToken)).Should().BeNull();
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

    [Fact]
    public async Task A_first_scan_of_a_show_whose_posters_are_not_drawn_yet_reads_no_series_tracks()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        await ClearStampsAsync(seed, cancellationToken);
        var episode = EpisodeWith(seed.One, 2);
        var part = new MediaPart { FilePath = "/shows/dark-s01e02.mkv", MediaItemId = episode.Id };
        await AddAsync(cancellationToken, episode, part);

        (await SeriesTrackReadsWhileAsync(Everywhere, part, Track("ger"), Track("eng", 2))).Should().Be(0);
    }

    [Fact]
    public async Task Tracks_on_a_canvas_without_the_tag_read_nothing_and_send_nothing_back()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);

        (await SeriesTrackReadsWhileAsync(SeriesCanvases.None, seed.FirstPart, Track("ger"), Track("eng", 2))).Should().Be(0);

        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task Audio_that_flips_no_season_reads_only_its_own_seasons_tracks_before_and_after()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);

        (await SeriesTrackReadsWhileAsync(Everywhere, seed.FirstPart, Track("fre"))).Should().Be(2);

        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_season_that_flips_reads_the_shows_other_seasons_once_to_settle_the_show()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);

        (await SeriesTrackReadsWhileAsync(Everywhere, seed.FirstPart, Track("ger"), Track("eng", 2))).Should().Be(3);

        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, seed.One.Id]);
    }

    [Fact]
    public async Task A_season_that_flips_on_a_show_already_tagged_by_another_season_leaves_the_show_alone()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        await SetAudioAsync(seed.SecondPart, Track("eng"), Track("jpn", 2));
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.Id == seed.Show.Id || m.Id == seed.Two.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastOverlayGeneratedAt, Drawn), cancellationToken);
        }

        await SetAudioAsync(seed.FirstPart, Track("ger"), Track("eng", 2));

        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.One.Id]);
    }

    [Fact]
    public async Task Only_the_canvas_that_draws_the_tag_is_sent_back_and_the_other_seasons_are_not_read()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);

        (await SeriesTrackReadsWhileAsync(new SeriesCanvases(Shows: false, Seasons: true), seed.FirstPart, Track("ger"), Track("eng", 2))).Should().Be(2);

        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.One.Id]);
    }

    [Fact]
    public async Task An_episode_going_from_a_library_whose_series_templates_lack_the_tag_sends_nothing_back()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken, ResolutionLayout, Track("ger"), Track("eng", 2));

        (await UseAsync(r => r.DeleteMediaItemAsync(seed.First.Id, Templates))).Should().BeNull();

        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task An_overlay_write_changes_only_the_overlay_columns_of_the_row()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        var loaded = await UseAsync(r => r.GetForPosterOverlayAsync(seed.One.Id));
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.Id == seed.One.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.Title, "Season One"), cancellationToken);
        }
        var state = PosterOverlayState.Of(loaded.Should().NotBeNull().And.Subject.As<MediaItem>());
        var drawn = new PosterOverlayState("/api/artwork/custom/one_overlay_1.jpg", state.PosterUrl, PosterOverlayState.StampNow(), 7);

        (await UseAsync(r => r.SetPosterOverlayAsync(new PosterOverlayWrite(seed.One.Id, state, drawn)))).Should().BeTrue();

        await using var check = database.NewContext();
        var row = await check.MediaItems.AsNoTracking().SingleAsync(m => m.Id == seed.One.Id, cancellationToken);
        row.Title.Should().Be("Season One");
        row.PosterUrl.Should().Be("/api/artwork/custom/one_overlay_1.jpg");
        row.OriginalPosterUrl.Should().Be(seed.One.PosterUrl);
        row.LastOverlayGeneratedAt.Should().Be(drawn.LastOverlayGeneratedAt);
        row.OverlayLayoutVersion.Should().Be(7);
        (await UseAsync(r => r.SetPosterOverlayAsync(new PosterOverlayWrite(seed.One.Id, drawn, drawn with { LastOverlayGeneratedAt = null })))).Should().BeTrue();
        (await UseAsync(r => r.GetForPosterOverlayAsync(seed.One.Id))).Should().NotBeNull().And.Subject.As<MediaItem>().LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task An_overlay_write_matches_a_row_with_no_poster_or_original_and_refuses_one_marked_stale_since_it_was_loaded()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.Id == seed.Two.Id).ExecuteUpdateAsync(s => s
                .SetProperty(m => m.PosterUrl, (string?)null)
                .SetProperty(m => m.OriginalPosterUrl, (string?)null)
                .SetProperty(m => m.OverlayLayoutVersion, 7), cancellationToken);
            await db.MediaItems.Where(m => m.Id == seed.One.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.OverlayLayoutVersion, 7), cancellationToken);
        }
        var empty = PosterOverlayState.Of((await UseAsync(r => r.GetForPosterOverlayAsync(seed.Two.Id))).Should().NotBeNull().And.Subject.As<MediaItem>());
        var drawn = new PosterOverlayState("/api/artwork/custom/two_overlay_1.jpg", "https://image.tmdb.org/t/p/w500/two.jpg", PosterOverlayState.StampNow(), 7);
        var loadedWithAPoster = PosterOverlayState.Of((await UseAsync(r => r.GetForPosterOverlayAsync(seed.One.Id))).Should().NotBeNull().And.Subject.As<MediaItem>());

        (await UseAsync(r => r.SetPosterOverlayAsync(new PosterOverlayWrite(seed.Two.Id, empty, drawn)))).Should().BeTrue();
        await DoAsync(r => r.MarkOverlaysStaleAsync(seed.Library.Id, ["Season"]));
        (await UseAsync(r => r.SetPosterOverlayAsync(new PosterOverlayWrite(seed.One.Id, loadedWithAPoster, drawn)))).Should().BeFalse();

        await using var check = database.NewContext();
        var two = await check.MediaItems.AsNoTracking().SingleAsync(m => m.Id == seed.Two.Id, cancellationToken);
        two.PosterUrl.Should().Be(drawn.PosterUrl);
        two.LastOverlayGeneratedAt.Should().Be(drawn.LastOverlayGeneratedAt);
        two.OverlayLayoutVersion.Should().Be(PosterOverlayState.MarkedStaleLayoutVersion);
    }

    [Fact]
    public async Task An_overlay_write_over_a_poster_sent_back_since_it_was_loaded_is_refused()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        var loaded = PosterOverlayState.Of((await UseAsync(r => r.GetForPosterOverlayAsync(seed.One.Id))).Should().NotBeNull().And.Subject.As<MediaItem>());

        await SetAudioAsync(seed.FirstPart, Track("ger"), Track("eng", 2));
        var drawn = new PosterOverlayState("/api/artwork/custom/one_overlay_1.jpg", loaded.PosterUrl, PosterOverlayState.StampNow(), 7);

        (await UseAsync(r => r.SetPosterOverlayAsync(new PosterOverlayWrite(seed.One.Id, loaded, drawn)))).Should().BeFalse();

        await using var check = database.NewContext();
        var row = await check.MediaItems.AsNoTracking().SingleAsync(m => m.Id == seed.One.Id, cancellationToken);
        row.PosterUrl.Should().Be(seed.One.PosterUrl);
        row.LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_scan_restoring_a_trashed_dual_language_episode_with_a_file_sends_its_posters_back()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        var three = SeasonOf(seed.Show, 3);
        var trashed = EpisodeWith(three, 1, PartWith(Track("eng"), Track("fre", 2)), missingSince: Drawn);
        await AddAsync(cancellationToken, three, trashed);

        (await UseAsync(r => r.RestoreTrashedTitlesWithFilesAsync(seed.Library.Id, Templates))).Should().Be(1);

        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, three.Id]);
    }

    [Fact]
    public async Task A_scan_removing_the_only_file_of_a_dual_language_episode_deletes_it_and_sends_its_posters_back()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken, Track("ger"), Track("eng", 2));

        await DoAsync(r => r.DeleteMediaByFilePathAsync(seed.FirstPart.FilePath, Templates));

        await using (var db = database.NewContext())
        {
            (await db.Set<Episode>().AnyAsync(e => e.Id == seed.First.Id, cancellationToken)).Should().BeFalse();
        }
        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, seed.One.Id]);
    }

    [Fact]
    public async Task A_folder_holding_two_shows_reads_their_tracks_in_one_query_before_and_one_after()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken, Track("ger"), Track("eng", 2));
        var other = new TvShow { Title = "Babylon Berlin", LibraryId = seed.Library.Id, LastOverlayGeneratedAt = Drawn, PosterUrl = "https://image.tmdb.org/t/p/w500/babylon.jpg" };
        var otherSeason = SeasonOf(other, 1);
        var otherPart = PartWith(Track("ger"), Track("eng", 2));
        otherPart.FilePath = Path.Combine(seed.Folder, "Babylon Berlin", "S01E01.mkv");
        await AddAsync(cancellationToken, other, otherSeason, EpisodeWith(otherSeason, 1, otherPart));

        MissingUnderPath? missing = null;
        var reads = await SeriesTrackReadsWhileAsync(async r => missing = await r.MarkMediaMissingUnderPathAsync(seed.Folder, Templates));

        reads.Should().Be(2);
        missing.Should().NotBeNull().And.Subject.As<MissingUnderPath>().Shows.Should().BeEquivalentTo([seed.Show.Id, other.Id]);
        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, seed.One.Id]);
    }

    [Fact]
    public async Task A_show_with_nothing_awaiting_a_redraw_is_not_named()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);

        (await UseAsync(r => r.GetShowWithPostersAwaitingOverlayAsync(seed.First.Id, Templates))).Should().BeNull();
        (await UseAsync(r => r.GetShowWithPostersAwaitingOverlayAsync(Guid.NewGuid(), Templates))).Should().BeNull();
    }

    [Fact]
    public async Task Taking_an_overlay_off_changes_only_the_overlay_columns_and_an_episodes_matching_backdrop()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        const string overlay = "/api/artwork/custom/first_overlay_1.jpg";
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.Id == seed.First.Id).ExecuteUpdateAsync(s => s
                .SetProperty(m => m.OriginalPosterUrl, "https://image.tmdb.org/t/p/w500/still.jpg")
                .SetProperty(m => m.PosterUrl, overlay)
                .SetProperty(m => m.BackgroundUrl, overlay)
                .SetProperty(m => m.OverlayLayoutVersion, 7), cancellationToken);
        }
        var loaded = PosterOverlayState.Of((await UseAsync(r => r.GetForPosterOverlayAsync(seed.First.Id))).Should().NotBeNull().And.Subject.As<MediaItem>());
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.Id == seed.First.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.Title, "Secrets"), cancellationToken);
        }

        (await UseAsync(r => r.RevertPosterOverlayAsync(new PosterOverlayRevert(seed.First.Id, loaded with { PosterUrl = "/api/artwork/custom/other_overlay_1.jpg" })))).Should().BeFalse();
        (await UseAsync(r => r.RevertPosterOverlayAsync(new PosterOverlayRevert(seed.First.Id, loaded with { OverlayLayoutVersion = null })))).Should().BeFalse();
        (await UseAsync(r => r.RevertPosterOverlayAsync(new PosterOverlayRevert(seed.First.Id, loaded)))).Should().BeTrue();

        await using var check = database.NewContext();
        var row = await check.MediaItems.AsNoTracking().SingleAsync(m => m.Id == seed.First.Id, cancellationToken);
        row.Title.Should().Be("Secrets");
        row.PosterUrl.Should().Be("https://image.tmdb.org/t/p/w500/still.jpg");
        row.BackgroundUrl.Should().BeNull();
        row.LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task Taking_an_overlay_off_keeps_a_backdrop_of_its_own()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.Id == seed.Second.Id).ExecuteUpdateAsync(s => s
                .SetProperty(m => m.OriginalPosterUrl, "https://image.tmdb.org/t/p/w500/still2.jpg")
                .SetProperty(m => m.PosterUrl, "/api/artwork/custom/second_overlay_1.jpg")
                .SetProperty(m => m.BackgroundUrl, "https://image.tmdb.org/t/p/w500/backdrop.jpg")
                .SetProperty(m => m.LastOverlayGeneratedAt, Drawn), cancellationToken);
        }
        var loaded = PosterOverlayState.Of((await UseAsync(r => r.GetForPosterOverlayAsync(seed.Second.Id))).Should().NotBeNull().And.Subject.As<MediaItem>());

        (await UseAsync(r => r.RevertPosterOverlayAsync(new PosterOverlayRevert(seed.Second.Id, loaded)))).Should().BeTrue();

        await using var check = database.NewContext();
        var row = await check.MediaItems.AsNoTracking().SingleAsync(m => m.Id == seed.Second.Id, cancellationToken);
        row.PosterUrl.Should().Be("https://image.tmdb.org/t/p/w500/still2.jpg");
        row.BackgroundUrl.Should().Be("https://image.tmdb.org/t/p/w500/backdrop.jpg");
    }

    [Fact]
    public async Task Marking_a_librarys_overlays_stale_leaves_their_stamps_and_other_libraries_alone()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        var elsewhere = await SeedAsync(cancellationToken);
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.LibraryId == seed.Library.Id || m.LibraryId == elsewhere.Library.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.OverlayLayoutVersion, 7), cancellationToken);
        }

        await DoAsync(r => r.MarkOverlaysStaleAsync(seed.Library.Id, OverlayLayouts.MediaTypes));

        await using var check = database.NewContext();
        var rows = await check.MediaItems.AsNoTracking()
            .Where(m => m.LibraryId == seed.Library.Id || m.LibraryId == elsewhere.Library.Id)
            .Select(m => new { m.LibraryId, m.LastOverlayGeneratedAt, m.OverlayLayoutVersion })
            .ToListAsync(cancellationToken);
        rows.Where(r => r.LibraryId == seed.Library.Id && r.LastOverlayGeneratedAt != null).Should().OnlyContain(r => r.OverlayLayoutVersion == PosterOverlayState.MarkedStaleLayoutVersion);
        rows.Where(r => r.LibraryId == seed.Library.Id && r.LastOverlayGeneratedAt != null).Should().OnlyContain(r => r.LastOverlayGeneratedAt == Drawn);
        rows.Where(r => r.LibraryId == elsewhere.Library.Id).Should().OnlyContain(r => r.OverlayLayoutVersion == 7);
    }

    [Fact]
    public async Task After_a_merge_a_trashed_keeper_episode_that_now_has_a_file_is_revived()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var added = new DateTime(2026, 9, 14, 20, 8, 21, DateTimeKind.Utc);
        var library = new MediaLibrary { Name = "Shows " + Guid.NewGuid().ToString("N")[..6], Type = LibraryType.TvShow, FolderPaths = ["/tv"] };
        var show = new TvShow { Title = "The Walking Dead: Dead City", LibraryId = library.Id, MissingSince = added };
        var season = SeasonOf(show, 3);
        season.MissingSince = added;
        var keeper = EpisodeWith(season, 8, PartWith(Track("eng")), missingSince: added);
        keeper.AddedAt = added;
        await AddAsync(cancellationToken, library, show, season, keeper);

        await DoAsync(r => r.RefreshShowStateAsync(show.Id));

        await using var db = database.NewContext();
        (await db.Set<Episode>().AsNoTracking().SingleAsync(e => e.Id == keeper.Id, cancellationToken)).MissingSince.Should().BeNull();
        var refreshed = await db.Set<Season>().AsNoTracking().SingleAsync(s => s.Id == season.Id, cancellationToken);
        refreshed.MissingSince.Should().BeNull();
        refreshed.LastContentAddedAt.Should().Be(added);
        refreshed.LastOverlayGeneratedAt.Should().BeNull();
    }

    private async Task<DateTime?> StampOfAsync(Guid mediaItemId, CancellationToken cancellationToken)
    {
        await using var db = database.NewContext();
        return await db.MediaItems.AsNoTracking().Where(m => m.Id == mediaItemId).Select(m => m.LastOverlayGeneratedAt).SingleAsync(cancellationToken);
    }

    private async Task<Movie> DualCopyMovieAsync(Seed seed, CancellationToken cancellationToken)
    {
        var movie = new Movie
        {
            Title = "Das Boot", LibraryId = seed.Library.Id, LastOverlayGeneratedAt = Drawn, PosterUrl = "/api/artwork/custom/boot_overlay_1.jpg", OriginalPosterUrl = "https://image.tmdb.org/t/p/w500/boot.jpg",
            MediaParts =
            [
                new MediaPart { FilePath = Path.Combine(seed.Folder, "Das Boot (1981) - German.mkv"), AudioTracks = [Track("ger")] },
                new MediaPart { FilePath = Path.Combine(seed.Folder, "Das Boot (1981) - English.mkv"), AudioTracks = [Track("eng")] },
            ],
        };
        await AddAsync(cancellationToken, movie);
        return movie;
    }

    [Fact]
    public async Task A_movie_losing_its_german_copy_to_the_trash_check_sends_its_own_poster_back()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        var movie = await DualCopyMovieAsync(seed, cancellationToken);

        var missing = await UseAsync(r => r.MarkMediaMissingByFilePathAsync(movie.MediaParts.First().FilePath, Templates));

        missing.PosterToRedraw.Should().Be(movie.Id);
        (await StampOfAsync(movie.Id, cancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task A_movie_losing_its_german_copy_to_the_duplicate_cleanup_sends_its_own_poster_back()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        var movie = await DualCopyMovieAsync(seed, cancellationToken);

        RemovedPart removed;
        await using (var db = database.NewContext())
        {
            var dedupe = new MediaDedupeRepository(db);
            var german = await dedupe.GetMediaPartByIdAsync(movie.MediaParts.First().Id);
            removed = await dedupe.DeleteMediaPartAsync(german.Should().NotBeNull().And.Subject.As<MediaPart>(), Templates);
        }

        removed.Should().Be(new RemovedPart(null, movie.Id));
        (await StampOfAsync(movie.Id, cancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task A_movie_losing_a_copy_that_changes_none_of_its_badges_keeps_its_stamp()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        var movie = new Movie
        {
            Title = "Heat", LibraryId = seed.Library.Id, LastOverlayGeneratedAt = Drawn, PosterUrl = "/api/artwork/custom/heat_overlay_1.jpg",
            MediaParts =
            [
                new MediaPart { FilePath = Path.Combine(seed.Folder, "Heat (1995).mkv"), AudioTracks = [Track("eng")] },
                new MediaPart { FilePath = Path.Combine(seed.Folder, "Heat (1995) - copy.mkv"), AudioTracks = [Track("eng")] },
            ],
        };
        await AddAsync(cancellationToken, movie);

        var removed = await UseAsync(r => r.DeleteMediaByFilePathAsync(movie.MediaParts.Last().FilePath, Templates));

        removed.Should().Be(RemovedPart.None);
        (await StampOfAsync(movie.Id, cancellationToken)).Should().Be(Drawn);
    }

    [Fact]
    public async Task A_season_drawn_while_its_episode_changes_language_is_sent_back_once_the_change_is_saved()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        await ClearStampsAsync(seed, cancellationToken);
        var drawnMeanwhile = new StampWhenTracksAreWritten(database, [seed.Show.Id, seed.One.Id]);

        await using (var db = database.NewContext(drawnMeanwhile))
        {
            await new MediaRepository(NullLogger<MediaRepository>.Instance, db).SyncMediaTracksAsync(seed.FirstPart.Id, [], [Track("ger"), Track("eng", 2)], [], Everywhere);
        }

        drawnMeanwhile.Stamped.Should().BeTrue();
        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, seed.One.Id, seed.Two.Id]);
    }

    private sealed class StampWhenTracksAreWritten(PostgresDatabase database, IReadOnlyCollection<Guid> posters) : DbCommandInterceptor
    {
        public bool Stamped;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            await StampBeforeTheTracksAsync(command, cancellationToken);
            return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await StampBeforeTheTracksAsync(command, cancellationToken);
            return await base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        private async Task StampBeforeTheTracksAsync(DbCommand command, CancellationToken cancellationToken)
        {
            if (Stamped || !command.CommandText.Contains("INSERT INTO \"MediaAudioTracks\"", StringComparison.Ordinal)) return;

            Stamped = true;
            await using var db = database.NewContext();
            await db.MediaItems.Where(m => posters.Contains(m.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastOverlayGeneratedAt, Drawn), cancellationToken);
        }
    }

    [Fact]
    public async Task A_show_is_named_only_for_a_poster_awaiting_on_a_canvas_that_draws_the_tag()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        await using (var db = database.NewContext())
        {
            await db.OverlayTemplates.Where(t => t.TargetLibraryId == seed.Library.Id && t.TargetMediaType == "TvShow")
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.ConfigurationJson, ResolutionLayout), cancellationToken);
            await db.MediaItems.Where(m => m.Id == seed.Show.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastOverlayGeneratedAt, (DateTime?)null), cancellationToken);
        }

        (await UseAsync(r => r.GetShowWithPostersAwaitingOverlayAsync(seed.First.Id, Templates))).Should().BeNull();

        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.Id == seed.One.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastOverlayGeneratedAt, (DateTime?)null), cancellationToken);
        }

        (await UseAsync(r => r.GetShowWithPostersAwaitingOverlayAsync(seed.First.Id, Templates))).Should().Be(seed.Show.Id);
    }

    [Fact]
    public async Task Marking_a_librarys_overlays_stale_touches_only_the_types_named()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.LibraryId == seed.Library.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.OverlayLayoutVersion, 7), cancellationToken);
        }

        await DoAsync(r => r.MarkOverlaysStaleAsync(seed.Library.Id, ["Season"]));

        await using var check = database.NewContext();
        var rows = await check.MediaItems.AsNoTracking().Where(m => m.LibraryId == seed.Library.Id && m.LastOverlayGeneratedAt != null)
            .Select(m => new { IsSeason = m is Season, m.OverlayLayoutVersion }).ToListAsync(cancellationToken);
        rows.Where(r => r.IsSeason).Should().NotBeEmpty().And.OnlyContain(r => r.OverlayLayoutVersion == PosterOverlayState.MarkedStaleLayoutVersion);
        rows.Where(r => !r.IsSeason).Should().NotBeEmpty().And.OnlyContain(r => r.OverlayLayoutVersion == 7);
        var everyTemplateOlder = TemplatesFor(Drawn.AddDays(-1), "TvShow", "Season", "Episode");
        (await UseAsync(r => r.GetItemsPendingOverlayGenerationAsync(seed.Library.Id, everyTemplateOlder, 7))).Select(m => m.Id).Should().BeEquivalentTo([seed.One.Id, seed.Two.Id]);
    }

    private async Task GiveOverlaysAsync(CancellationToken cancellationToken, params Guid[] mediaItemIds)
    {
        await using var db = database.NewContext();
        foreach (var id in mediaItemIds)
        {
            await db.MediaItems.Where(m => m.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(m => m.OriginalPosterUrl, $"https://image.tmdb.org/t/p/w500/{id:N}.jpg")
                .SetProperty(m => m.PosterUrl, $"/api/artwork/custom/{id:N}_overlay_1.jpg"), cancellationToken);
        }
    }

    private static Dictionary<string, DateTime> TemplatesFor(DateTime updatedAt, params string[] types) =>
        types.ToDictionary(type => type, _ => updatedAt);

    [Fact]
    public async Task The_pending_overlays_of_a_library_are_those_of_the_types_it_is_given_and_the_overlays_left_without_a_template()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.LibraryId == seed.Library.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.OverlayLayoutVersion, 7), cancellationToken);
        }
        await ClearStampsAsync(seed, cancellationToken);
        await GiveOverlaysAsync(cancellationToken, seed.First.Id, seed.One.Id);

        var seasonsAndEpisodes = await UseAsync(r => r.GetItemsPendingOverlayGenerationAsync(seed.Library.Id, TemplatesFor(Drawn, "Season", "Episode"), 7));
        var showsOnly = await UseAsync(r => r.GetItemsPendingOverlayGenerationAsync(seed.Library.Id, TemplatesFor(Drawn, "TvShow"), 7));
        var none = await UseAsync(r => r.GetItemsPendingOverlayGenerationAsync(seed.Library.Id, TemplatesFor(Drawn), 7));

        seasonsAndEpisodes.Select(m => m.Id).Should().BeEquivalentTo([seed.One.Id, seed.Two.Id]);
        showsOnly.Select(m => m.Id).Should().BeEquivalentTo([seed.Show.Id, seed.First.Id, seed.One.Id]);
        none.Select(m => m.Id).Should().BeEquivalentTo([seed.First.Id, seed.One.Id]);
    }

    [Fact]
    public async Task A_template_counts_as_changed_only_for_the_posters_of_its_own_type()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.LibraryId == seed.Library.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.OverlayLayoutVersion, 7), cancellationToken);
        }
        var templates = new Dictionary<string, DateTime> { ["TvShow"] = Drawn.AddDays(-1), ["Season"] = Drawn.AddDays(1), ["Episode"] = Drawn.AddDays(-1) };

        var pending = await UseAsync(r => r.GetItemsPendingOverlayGenerationAsync(seed.Library.Id, templates, 7));

        pending.Select(m => m.Id).Should().BeEquivalentTo([seed.One.Id, seed.Two.Id]);
    }

    [Fact]
    public async Task A_title_in_media_trash_is_not_drawn()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.Id == seed.Second.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.MissingSince, Drawn), cancellationToken);
        }

        var pending = await UseAsync(r => r.GetItemsPendingOverlayGenerationAsync(seed.Library.Id, TemplatesFor(Drawn.AddDays(1), "Episode"), 7));

        pending.Select(m => m.Id).Should().BeEquivalentTo([seed.First.Id]);
    }

    [Fact]
    public async Task A_poster_sent_back_still_counts_as_overlaid_and_a_stamped_poster_without_an_overlay_does_not()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);

        (await UseAsync(r => r.AnyItemHasOverlayAppliedAsync(seed.Library.Id))).Should().BeFalse();

        await GiveOverlaysAsync(cancellationToken, seed.One.Id);
        await ClearStampsAsync(seed, cancellationToken);

        (await UseAsync(r => r.AnyItemHasOverlayAppliedAsync(seed.Library.Id))).Should().BeTrue();
    }

    [Fact]
    public async Task Marking_a_type_stale_reaches_a_poster_sent_back_with_its_overlay_on()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.LibraryId == seed.Library.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.OverlayLayoutVersion, 7), cancellationToken);
        }
        await GiveOverlaysAsync(cancellationToken, seed.One.Id);
        await ClearStampsAsync(seed, cancellationToken);

        await DoAsync(r => r.MarkOverlaysStaleAsync(seed.Library.Id, ["Season"]));

        await using var check = database.NewContext();
        var versions = await check.MediaItems.AsNoTracking().Where(m => m.Id == seed.One.Id || m.Id == seed.Two.Id)
            .ToDictionaryAsync(m => m.Id, m => m.OverlayLayoutVersion, cancellationToken);
        versions[seed.One.Id].Should().Be(PosterOverlayState.MarkedStaleLayoutVersion);
        versions[seed.Two.Id].Should().Be(7);
    }

    [Fact]
    public async Task Only_libraries_with_video_are_drawn_on()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        var music = new MediaLibrary { Name = "Music " + Guid.NewGuid().ToString("N")[..6], Type = LibraryType.Music, FolderPaths = ["/music"] };
        await AddAsync(cancellationToken, music);

        var libraries = await UseAsync(r => r.GetVideoLibraryIdsAsync());

        libraries.Should().Contain(seed.Library.Id).And.NotContain(music.Id);
    }

    private ServiceProvider OverlayServices(string root)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => database.NewContext());
        services.AddScoped<IMediaRepository>(sp => new MediaRepository(NullLogger<MediaRepository>.Instance, sp.GetRequiredService<Vora.Infrastructure.Persistence.VoraDbContext>()));
        services.AddScoped<IOverlayTemplateRepository>(sp => new OverlayTemplateRepository(sp.GetRequiredService<Vora.Infrastructure.Persistence.VoraDbContext>()));
        services.AddSingleton<Vora.Plugins.Interfaces.IOverlayProvider>(new LocalImageSharpOverlayProvider(NullLogger<LocalImageSharpOverlayProvider>.Instance));
        services.AddSingleton(Options.Create(new StoragePathsOptions { CustomArtwork = Path.Combine(root, "custom"), OriginalArtworkCache = Path.Combine(root, "original") }));
        services.AddSingleton(Substitute.For<IHttpClientFactory>());
        services.AddSingleton<Vora.Plugins.Interfaces.ITaskProgressReporter>(new Vora.Plugins.Interfaces.NullTaskProgressReporter());
        services.AddSingleton(Substitute.For<Vora.Application.Artwork.IArtworkThumbnailService>());
        services.AddSingleton(Substitute.For<Vora.Application.Artwork.ILocalArtworkLocator>());
        services.AddSingleton<IMemoryCache>(new MemoryCache(new MemoryCacheOptions()));
        services.AddSingleton<PosterOverlayGate>();
        services.AddSingleton(Substitute.For<Vora.Application.Tasks.ITaskQueueManager>());
        services.AddSingleton<Microsoft.Extensions.Logging.ILogger<PosterOverlayManager>>(NullLogger<PosterOverlayManager>.Instance);
        services.AddScoped<IPosterOverlayManager, PosterOverlayManager>();
        return services.BuildServiceProvider();
    }

    private async Task<Dictionary<Guid, string?>> PostersAsync(CancellationToken cancellationToken, params Guid[] mediaItemIds)
    {
        await using var db = database.NewContext();
        return await db.MediaItems.AsNoTracking().Where(m => mediaItemIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.PosterUrl, cancellationToken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Deleting_a_template_while_its_posters_are_sent_back_to_be_redrawn_takes_their_overlays_off(bool deleteEveryTemplate)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        var root = Directory.CreateTempSubdirectory("vora-overlay-revert-").FullName;
        using var services = OverlayServices(root);
        var layoutVersion = services.GetRequiredService<Vora.Plugins.Interfaces.IOverlayProvider>().LayoutVersion;
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.LibraryId == seed.Library.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.OverlayLayoutVersion, layoutVersion), cancellationToken);
            await db.OverlayTemplates.Where(t => t.TargetLibraryId == seed.Library.Id).ExecuteUpdateAsync(s => s.SetProperty(t => t.UpdatedAt, Drawn.AddDays(-1)), cancellationToken);
        }
        await GiveOverlaysAsync(cancellationToken, seed.One.Id, seed.Two.Id);
        await using (var db = database.NewContext())
        {
            await db.MediaItems.Where(m => m.Id == seed.One.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.LastOverlayGeneratedAt, (DateTime?)null), cancellationToken);
            await db.OverlayTemplates
                .Where(t => t.TargetLibraryId == seed.Library.Id && (deleteEveryTemplate || t.TargetMediaType == "Season"))
                .ExecuteDeleteAsync(cancellationToken);
        }

        using (var scope = services.CreateScope())
        {
            var overlays = scope.ServiceProvider.GetRequiredService<IPosterOverlayManager>();
            (await overlays.HasPendingOverlayWorkAsync(seed.Library.Id, cancellationToken)).Should().BeTrue();
            await overlays.RunLibraryOverlaySyncAsync(seed.Library.Id, cancellationToken);
        }

        var posters = await PostersAsync(cancellationToken, seed.One.Id, seed.Two.Id);
        posters[seed.One.Id].Should().Be($"https://image.tmdb.org/t/p/w500/{seed.One.Id:N}.jpg");
        posters[seed.Two.Id].Should().Be($"https://image.tmdb.org/t/p/w500/{seed.Two.Id:N}.jpg");
        if (deleteEveryTemplate) (await UseAsync(r => r.AnyItemHasOverlayAppliedAsync(seed.Library.Id))).Should().BeFalse();
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task A_movie_whose_every_copy_goes_missing_with_its_folder_is_trashed_and_not_redrawn()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        var movie = await DualCopyMovieAsync(seed, cancellationToken);

        var missing = await UseAsync(r => r.MarkMediaMissingUnderPathAsync(seed.Folder, Templates));

        missing.PostersToRedraw.Should().NotContain(movie.Id);
        await using var check = database.NewContext();
        (await check.MediaItems.AsNoTracking().Where(m => m.Id == movie.Id).Select(m => m.MissingSince).SingleAsync(cancellationToken)).Should().NotBeNull();
    }

    [Fact]
    public async Task Restored_templates_count_as_changed_after_every_overlay_drawn_before()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        await using (var db = database.NewContext())
        {
            await db.OverlayTemplates.Where(t => t.TargetLibraryId == seed.Library.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.UpdatedAt, Drawn.AddYears(-1)), cancellationToken);
            await new OverlayTemplateRepository(db).MarkAllTemplatesChangedAsync();
        }

        await using var check = database.NewContext();
        (await check.OverlayTemplates.AsNoTracking().Where(t => t.TargetLibraryId == seed.Library.Id).Select(t => t.UpdatedAt).ToListAsync(cancellationToken))
            .Should().HaveCount(2).And.OnlyContain(updated => updated > Drawn);
    }

    private static async Task<Season> RefreshedSeasonAsync(string customArtwork, Season stored, string? storedPoster, string? storedOriginal, string providerPoster)
    {
        var library = new MediaLibrary { Name = "TV" };
        var show = new TvShow { Title = "Dark", Library = library };
        var season = new Season { Id = stored.Id, Title = stored.Title, SeasonNumber = stored.SeasonNumber, TvShow = show, Library = library, PosterUrl = storedPoster, OriginalPosterUrl = storedOriginal };
        show.Seasons.Add(season);
        var pluginSettings = Substitute.For<Vora.Plugins.Interfaces.IPluginSettingsProvider>();
        pluginSettings.GetMetadataLanguageAsync().Returns("eng");
        var mapper = new Vora.Application.Metadata.MetadataMappingService(Substitute.For<IMediaRepository>(), Substitute.For<Vora.Application.Artwork.IMediaArtworkRepository>(),
            Substitute.For<Vora.Application.Actors.IActorRepository>(), Substitute.For<Vora.Application.Collections.ICollectionRepository>(), Substitute.For<Vora.Application.Metadata.IReferenceRepository>(),
            new Vora.Application.Metadata.ReferenceWriteGate(), Options.Create(new StoragePathsOptions { CustomArtwork = customArtwork }), pluginSettings, Substitute.For<Vora.Application.Metadata.IMetadataFetchService>());

        await mapper.ApplyTextMetadataAsync(show, new Vora.Plugins.Dtos.MetadataResult
        {
            Title = "Dark",
            Seasons = [new Vora.Plugins.Dtos.SeasonResult { Id = 11, SeasonNumber = stored.SeasonNumber, PosterUrl = providerPoster }]
        }, false, "tmdb_metadata", "TMDB");
        return season;
    }

    private async Task SavePosterAsync(Season season, CancellationToken cancellationToken)
    {
        await using var db = database.NewContext();
        await db.MediaItems.Where(m => m.Id == season.Id).ExecuteUpdateAsync(s => s
            .SetProperty(m => m.PosterUrl, season.PosterUrl)
            .SetProperty(m => m.OriginalPosterUrl, season.OriginalPosterUrl)
            .SetProperty(m => m.LastMetadataRefresh, season.LastMetadataRefresh), cancellationToken);
    }

    private async Task<(string? PosterUrl, string? OriginalPosterUrl)> PosterOfAsync(Guid mediaItemId, CancellationToken cancellationToken)
    {
        await using var db = database.NewContext();
        var row = await db.MediaItems.AsNoTracking().Where(m => m.Id == mediaItemId).Select(m => new { m.PosterUrl, m.OriginalPosterUrl }).SingleAsync(cancellationToken);
        return (row.PosterUrl, row.OriginalPosterUrl);
    }

    private static void PosterImage(string originalArtworkCache, string url, int width)
    {
        Directory.CreateDirectory(originalArtworkCache);
        using var image = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(width, width * 3 / 2);
        SixLabors.ImageSharp.ImageExtensions.SaveAsPng(image, Path.Combine(originalArtworkCache, PosterOverlayManager.OriginalArtworkCacheFileName(url) ?? "unnamed"));
    }

    [Fact]
    public async Task A_season_whose_provider_poster_changed_with_no_template_in_effect_has_no_overlay_work_and_is_not_reverted()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        var root = Directory.CreateTempSubdirectory("vora-season-poster-").FullName;
        using var services = OverlayServices(root);
        var stalePoster = "https://image.tmdb.org/t/p/w500/two-new.jpg";
        await using (var db = database.NewContext())
        {
            await db.OverlayTemplates.Where(t => t.TargetLibraryId == seed.Library.Id).ExecuteDeleteAsync(cancellationToken);
            await db.MediaItems.Where(m => m.Id == seed.One.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.OriginalPosterUrl, m => m.PosterUrl), cancellationToken);
            await db.MediaItems.Where(m => m.Id == seed.Two.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.OriginalPosterUrl, m => m.PosterUrl).SetProperty(m => m.PosterUrl, stalePoster), cancellationToken);
        }
        var newPoster = "https://image.tmdb.org/t/p/w500/one-new.jpg";
        await SavePosterAsync(await RefreshedSeasonAsync(Path.Combine(root, "custom"), seed.One, seed.One.PosterUrl, seed.One.PosterUrl, newPoster), cancellationToken);

        using (var scope = services.CreateScope())
        {
            var overlays = scope.ServiceProvider.GetRequiredService<IPosterOverlayManager>();
            (await overlays.HasPendingOverlayWorkAsync(seed.Library.Id, cancellationToken)).Should().BeFalse();
            await overlays.RunLibraryOverlaySyncAsync(seed.Library.Id, cancellationToken);
        }

        (await PosterOfAsync(seed.One.Id, cancellationToken)).Should().Be((newPoster, newPoster));
        (await PosterOfAsync(seed.Two.Id, cancellationToken)).Should().Be((stalePoster, seed.Two.PosterUrl));
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task A_season_whose_provider_poster_changed_under_a_season_template_is_drawn_on_the_new_poster()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(cancellationToken);
        var root = Directory.CreateTempSubdirectory("vora-season-poster-").FullName;
        using var services = OverlayServices(root);
        var layoutVersion = services.GetRequiredService<Vora.Plugins.Interfaces.IOverlayProvider>().LayoutVersion;
        var oldPoster = seed.One.PosterUrl ?? "";
        var newPoster = "https://image.tmdb.org/t/p/w500/one-new.jpg";
        PosterImage(Path.Combine(root, "original"), oldPoster, 200);
        PosterImage(Path.Combine(root, "original"), newPoster, 400);
        var oldOverlay = Path.Combine(root, "custom", $"{seed.One.Id:N}_overlay_old.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(oldOverlay) ?? root);
        File.WriteAllBytes(oldOverlay, [1]);
        await using (var db = database.NewContext())
        {
            await db.OverlayTemplates.Where(t => t.TargetLibraryId == seed.Library.Id).ExecuteUpdateAsync(s => s.SetProperty(t => t.UpdatedAt, Drawn.AddDays(-1)), cancellationToken);
            await db.MediaItems.Where(m => m.LibraryId == seed.Library.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.OverlayLayoutVersion, layoutVersion), cancellationToken);
            await db.MediaItems.Where(m => m.Id == seed.One.Id).ExecuteUpdateAsync(s => s
                .SetProperty(m => m.OriginalPosterUrl, oldPoster)
                .SetProperty(m => m.PosterUrl, $"/api/artwork/custom/{seed.One.Id:N}_overlay_old.jpg"), cancellationToken);
        }
        await SavePosterAsync(await RefreshedSeasonAsync(Path.Combine(root, "custom"), seed.One, $"/api/artwork/custom/{seed.One.Id:N}_overlay_old.jpg", oldPoster, newPoster), cancellationToken);

        using (var scope = services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IPosterOverlayManager>().RunLibraryOverlaySyncAsync(seed.Library.Id, cancellationToken);
        }

        var (posterUrl, originalPosterUrl) = await PosterOfAsync(seed.One.Id, cancellationToken);
        originalPosterUrl.Should().Be(newPoster);
        OverlayAddress.Is(posterUrl).Should().BeTrue();
        posterUrl.Should().NotEndWith("_overlay_old.jpg");
        File.Exists(oldOverlay).Should().BeFalse();
        var drawn = Path.Combine(root, "custom", (posterUrl ?? "")[OverlayAddress.Prefix.Length..]);
        SixLabors.ImageSharp.Image.Identify(drawn).Width.Should().Be(400);
        Directory.Delete(root, recursive: true);
    }
}
