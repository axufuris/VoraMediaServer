using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Vora.Application.Artwork;
using Vora.Application.Metadata;
using Vora.Application.Metadata.Local;
using Vora.Application.Posters;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;
using Vora.Plugins.Interfaces;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresSeasonRatingsTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private const string Imdb = "Internet Movie Database";
    private static readonly DateTime Drawn = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Checked = new(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc);

    private readonly ITaskQueueManager _queue = Substitute.For<ITaskQueueManager>();

    private static IRatingsProvider Provider(string id, string source, string? scoreComesWithMetadataFrom = null)
    {
        var provider = Substitute.For<IRatingsProvider>();
        provider.Id.Returns(id);
        provider.RatingSourceName.Returns(source);
        provider.ScoreComesWithMetadataFrom.Returns(scoreComesWithMetadataFrom);
        return provider;
    }

    private SeasonRatingsRefresher Refresher(Vora.Infrastructure.Persistence.VoraDbContext db)
    {
        var fetch = new MetadataFetchService(
            [],
            [Provider("omdb_imdb", Imdb), Provider("tmdb_rating", "TMDB", scoreComesWithMetadataFrom: "tmdb_metadata")],
            [],
            Substitute.For<ILocalMediaReader>(),
            Substitute.For<IVideoFrameArtworkService>(),
            Substitute.For<Vora.Application.Settings.ISystemSettingsRepository>());
        return new SeasonRatingsRefresher(
            new LibraryRepository(db, Substitute.For<IOverlaySweepService>()),
            new MediaRepository(NullLogger<MediaRepository>.Instance, db),
            fetch,
            _queue,
            NullLogger<SeasonRatingsRefresher>.Instance);
    }

    private async Task RefreshAllAsync()
    {
        await using var db = database.NewContext();
        await Refresher(db).RefreshAllAsync();
    }

    private async Task<(decimal?, string?, decimal?, string?, DateTime?)> ReadAsync(Season season)
    {
        await using var db = database.NewContext();
        var read = await db.Set<Season>().AsNoTracking().SingleAsync(s => s.Id == season.Id, TestContext.Current.CancellationToken);
        return (read.ThirdPartyRating1, read.ThirdPartyRating1Name, read.ThirdPartyRating2, read.ThirdPartyRating2Name, read.LastOverlayGeneratedAt);
    }

    private static Season SeasonOf(TvShow show, int number, decimal score, (decimal?, string?) slot1 = default, (decimal?, string?) slot2 = default, bool fromTmdb = true) => new()
    {
        Title = $"Season {number}", SeasonNumber = number, TvShowId = show.Id, LibraryId = show.LibraryId, VoteAverage = score,
        TmdbId = fromTmdb ? $"{3600 + number}" : null, TvdbId = fromTmdb ? null : $"{7200 + number}",
        ThirdPartyRating1 = slot1.Item1, ThirdPartyRating1Name = slot1.Item2, ThirdPartyRating2 = slot2.Item1, ThirdPartyRating2Name = slot2.Item2,
        LastOverlayGeneratedAt = Drawn, RatingsCheckedAt = Checked
    };

    [Fact]
    public async Task Startup_sets_every_seasons_slots_from_its_own_score_once()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);

        var library = new MediaLibrary
        {
            Name = "Shows", Type = LibraryType.TvShow, FolderPaths = ["/shows"],
            MetadataProviderId = "tmdb_metadata", ThirdPartyRating1ProviderId = "omdb_imdb", ThirdPartyRating2ProviderId = "tmdb_rating"
        };
        var show = new TvShow { Title = "Severance", LibraryId = library.Id };
        var unmatched = new TvShow { Title = "Home Movies", LibraryId = library.Id };
        unmatched.LockField(MediaMatchManager.UnmatchedLock);

        var inTheImdbSlot = SeasonOf(show, 1, 7.9m, slot1: (7.9m, "TMDB"));
        var anotherShows = SeasonOf(show, 2, 8.4m, slot2: (6.3m, "TMDB"));
        var right = SeasonOf(show, 3, 8.8m, slot2: (8.8m, "TMDB"));
        var locked = SeasonOf(show, 4, 9.1m, slot1: (9m, Imdb));
        locked.LockField(nameof(Season.ThirdPartyRating1));
        var local = SeasonOf(unmatched, 1, 7m, slot2: (7m, "TMDB"));
        var fromTvdb = SeasonOf(show, 5, 51234m, slot1: (51234m, "TVDB"), fromTmdb: false);

        await using (var seed = database.NewContext())
        {
            seed.AddRange(library, show, unmatched, inTheImdbSlot, anotherShows, right, locked, local, fromTvdb);
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await RefreshAllAsync();

        (await ReadAsync(inTheImdbSlot)).Should().Be(((decimal?)null, (string?)null, (decimal?)7.9m, (string?)"TMDB", (DateTime?)null));
        (await ReadAsync(anotherShows)).Should().Be(((decimal?)null, (string?)null, (decimal?)8.4m, (string?)"TMDB", (DateTime?)null));
        (await ReadAsync(right)).Should().Be(((decimal?)null, (string?)null, (decimal?)8.8m, (string?)"TMDB", (DateTime?)Drawn));
        (await ReadAsync(locked)).Should().Be(((decimal?)9m, (string?)Imdb, (decimal?)9.1m, (string?)"TMDB", (DateTime?)null));
        (await ReadAsync(local)).Should().Be(((decimal?)null, (string?)null, (decimal?)null, (string?)null, (DateTime?)null));
        (await ReadAsync(fromTvdb)).Should().Be(((decimal?)null, (string?)null, (decimal?)null, (string?)null, (DateTime?)null));
        _queue.Received(1).QueueGenerateLibraryPosterOverlays(library.Id, "Shows");

        await RefreshAllAsync();

        _queue.ReceivedWithAnyArgs(1).QueueGenerateLibraryPosterOverlays(default);
        (await ReadAsync(right)).Item5.Should().Be(Drawn);
    }

    [Fact]
    public async Task A_librarys_swapped_rating_sources_move_every_seasons_score()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);

        var library = new MediaLibrary
        {
            Name = "Anime", Type = LibraryType.TvShow, FolderPaths = ["/anime"],
            MetadataProviderId = "tmdb_metadata", ThirdPartyRating1ProviderId = "omdb_imdb", ThirdPartyRating2ProviderId = "tmdb_rating"
        };
        var show = new TvShow { Title = "Frieren", LibraryId = library.Id };
        var first = SeasonOf(show, 1, 8.9m, slot2: (8.9m, "TMDB"));
        var second = SeasonOf(show, 2, 9.2m, slot2: (9.2m, "TMDB"));
        await using (var seed = database.NewContext())
        {
            seed.AddRange(library, show, first, second);
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using (var db = database.NewContext())
        {
            await db.MediaLibraries.Where(l => l.Id == library.Id).ExecuteUpdateAsync(set => set
                .SetProperty(l => l.ThirdPartyRating1ProviderId, "tmdb_rating")
                .SetProperty(l => l.ThirdPartyRating2ProviderId, "omdb_imdb"), TestContext.Current.CancellationToken);
            (await Refresher(db).RefreshLibraryAsync(library.Id)).Should().Be(2);
        }

        (await ReadAsync(first)).Should().Be(((decimal?)8.9m, (string?)"TMDB", (decimal?)null, (string?)null, (DateTime?)null));
        (await ReadAsync(second)).Should().Be(((decimal?)9.2m, (string?)"TMDB", (decimal?)null, (string?)null, (DateTime?)null));
        _queue.DidNotReceiveWithAnyArgs().QueueGenerateLibraryPosterOverlays(default);
    }
}
