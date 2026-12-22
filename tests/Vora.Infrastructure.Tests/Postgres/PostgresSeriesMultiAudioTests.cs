using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Posters;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

// A show or season poster draws the Multi-Audio tag when one of its episodes has
// audio in two languages, and is redrawn when an episode's audio changes.
public class PostgresSeriesMultiAudioTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly DateTime Drawn = new(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);
    private const string WithTag = """[{"type":"multi_audio"}]""";
    private const string WithoutTag = """[{"type":"resolution"}]""";

    private sealed record Seed(TvShow Show, Season One, Season Two, Episode First, Episode Second, MediaPart FirstPart, MediaPart SecondPart, Movie Movie);

    private static MediaAudioTrack Track(string? language, int index = 1) => new() { Language = language, StreamIndex = index, Codec = "eac3" };

    private static Episode EpisodeWith(Season season, MediaPart part) => new()
    {
        Title = "Episode", EpisodeNumber = 1, SeasonId = season.Id, LibraryId = season.LibraryId, LastOverlayGeneratedAt = Drawn, MediaParts = [part],
    };

    private static MediaPart PartWith(params MediaAudioTrack[] tracks) => new() { FilePath = $"/shows/{Guid.NewGuid():N}.mkv", AudioTracks = tracks.ToList() };

    private async Task<Seed> SeedAsync(string layout, CancellationToken cancellationToken)
    {
        var library = new MediaLibrary { Name = "Shows " + Guid.NewGuid().ToString("N")[..6], Type = LibraryType.TvShow, FolderPaths = ["/shows"] };
        var show = new TvShow { Title = "Dark", LibraryId = library.Id, LastOverlayGeneratedAt = Drawn };
        var one = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = library.Id, LastOverlayGeneratedAt = Drawn };
        var two = new Season { Title = "Season 2", SeasonNumber = 2, TvShowId = show.Id, LibraryId = library.Id, LastOverlayGeneratedAt = Drawn };
        var firstPart = PartWith(Track("ger"));
        var secondPart = PartWith(Track("eng"), Track("en-US", 2), Track("und", 3), Track(null, 4));
        var first = EpisodeWith(one, firstPart);
        var second = EpisodeWith(two, secondPart);
        var movie = new Movie { Title = "Heat", LibraryId = library.Id, LastOverlayGeneratedAt = null };

        await using var db = database.NewContext();
        await db.OverlayTemplates.ExecuteDeleteAsync(cancellationToken);
        db.AddRange(library, show, one, two, first, second, movie);
        db.AddRange(
            new OverlayTemplate { TargetMediaType = "TvShow", ConfigurationJson = layout },
            new OverlayTemplate { TargetMediaType = "Season", ConfigurationJson = layout });
        await db.SaveChangesAsync(cancellationToken);
        return new Seed(show, one, two, first, second, firstPart, secondPart, movie);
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

    [Fact]
    public async Task Only_two_languages_in_the_same_episode_count()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var seed = await SeedAsync(WithTag, TestContext.Current.CancellationToken);

        (await UseAsync(r => r.AnyEpisodeHasMultipleAudioAsync(seed.Show.Id))).Should().BeFalse();

        await SetAudioAsync(seed.FirstPart, Track("ger"), Track("eng", 2));

        (await UseAsync(r => r.AnyEpisodeHasMultipleAudioAsync(seed.Show.Id))).Should().BeTrue();
        (await UseAsync(r => r.AnyEpisodeHasMultipleAudioAsync(seed.One.Id))).Should().BeTrue();
        (await UseAsync(r => r.AnyEpisodeHasMultipleAudioAsync(seed.Two.Id))).Should().BeFalse();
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
        (await UseAsync(r => r.GetSeriesPostersAwaitingMultiAudioAsync(seed.Movie.Id))).Should().BeEmpty();
    }

    [Fact]
    public async Task An_episode_that_goes_missing_no_longer_counts_and_its_posters_are_redrawn()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(WithTag, cancellationToken);
        await using (var db = database.NewContext())
        {
            db.Add(new MediaAudioTrack { MediaPartId = seed.FirstPart.Id, Language = "eng", StreamIndex = 2 });
            await db.SaveChangesAsync(cancellationToken);
            await db.MediaItems.Where(m => m.Id == seed.First.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.MissingSince, Drawn), cancellationToken);
        }

        await UseAsync(async r => { await r.RefreshSeriesStateAsync(seed.One.Id, null); return true; });

        (await UseAsync(r => r.AnyEpisodeHasMultipleAudioAsync(seed.Show.Id))).Should().BeFalse();
        (await StaleAsync(seed, cancellationToken)).Should().BeEquivalentTo([seed.Show.Id, seed.One.Id]);
    }

    [Fact]
    public async Task Nothing_is_redrawn_when_neither_poster_type_has_the_tag()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seed = await SeedAsync(WithoutTag, cancellationToken);

        await SetAudioAsync(seed.FirstPart, Track("ger"), Track("eng", 2));

        (await StaleAsync(seed, cancellationToken)).Should().BeEmpty();
        (await UseAsync(r => r.GetSeriesPostersAwaitingMultiAudioAsync(seed.First.Id))).Should().BeEmpty();
    }
}
