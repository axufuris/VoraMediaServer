using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresMultiEpisodeRepairTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly DateTime Cutoff = new(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc);

    private static Movie Movie(MediaLibrary library, string title, TimeSpan? itemLength, params TimeSpan?[] partLengths)
    {
        var movie = new Movie { Title = title, LibraryId = library.Id };
        foreach (var length in partLengths)
        {
            movie.MediaParts.Add(new MediaPart { FilePath = $"/movies/{title}/{Guid.NewGuid():N}.mkv", Duration = length });
        }
        if (itemLength != null) movie.Analysis = new MediaItemAnalysis { MediaItemId = movie.Id, Duration = itemLength };
        return movie;
    }

    private async Task<TimeSpan?> LengthOfAsync(MediaItem item)
    {
        await using var db = database.NewContext();
        return await db.MediaItemAnalysis.AsNoTracking()
            .Where(a => a.MediaItemId == item.Id)
            .Select(a => a.Duration)
            .SingleAsync(TestContext.Current.CancellationToken);
    }

    private async Task<int> RestoreAsync()
    {
        await using var db = database.NewContext();
        return await new MediaRepository(NullLogger<MediaRepository>.Instance, db).RestoreMeasuredLengthsAsync();
    }

    [Fact]
    public async Task A_length_a_metadata_runtime_replaced_goes_back_to_the_files_own()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);

        var library = new MediaLibrary { Name = "Movies", Type = LibraryType.Movie, FolderPaths = ["/movies"] };
        var replaced = Movie(library, "Replaced", TimeSpan.FromMinutes(120), TimeSpan.FromSeconds(7260));
        var right = Movie(library, "Right", TimeSpan.FromSeconds(5400.25), TimeSpan.FromSeconds(5400.25));
        var locked = Movie(library, "Locked", TimeSpan.FromMinutes(60), TimeSpan.FromSeconds(3000));
        locked.LockField("Duration");
        var unmeasured = Movie(library, "Unmeasured", TimeSpan.FromMinutes(90), (TimeSpan?)null);
        var twoVersions = Movie(library, "Two versions", TimeSpan.FromMinutes(120), TimeSpan.FromSeconds(7000), TimeSpan.FromSeconds(7300));
        var secondVersion = Movie(library, "Second version", TimeSpan.FromSeconds(7000), TimeSpan.FromSeconds(7300), TimeSpan.FromSeconds(7000));
        await using (var seed = database.NewContext())
        {
            seed.AddRange(library, replaced, right, locked, unmeasured, twoVersions, secondVersion);
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        (await RestoreAsync()).Should().BeGreaterThanOrEqualTo(2);

        (await LengthOfAsync(replaced)).Should().Be(TimeSpan.FromSeconds(7260));
        (await LengthOfAsync(right)).Should().Be(TimeSpan.FromSeconds(5400.25));
        (await LengthOfAsync(locked)).Should().Be(TimeSpan.FromMinutes(60));
        (await LengthOfAsync(unmeasured)).Should().Be(TimeSpan.FromMinutes(90));
        (await LengthOfAsync(twoVersions)).Should().Be(TimeSpan.FromSeconds(7300));
        (await LengthOfAsync(secondVersion)).Should().Be(TimeSpan.FromSeconds(7000));

        (await RestoreAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Files_holding_several_episodes_refreshed_before_the_merge_are_refreshed_once_more()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);

        var library = new MediaLibrary { Name = "Cartoons", Type = LibraryType.TvShow, FolderPaths = ["/cartoons"] };
        var other = new MediaLibrary { Name = "Other", Type = LibraryType.TvShow, FolderPaths = ["/other"] };
        var show = new TvShow { Title = "Aaahh!!! Real Monsters", LibraryId = library.Id };
        var season = new Season { Title = "Season 3", SeasonNumber = 3, TvShowId = show.Id, LibraryId = library.Id };
        Episode RangeEpisode(int number, int? end, DateTime? refreshed) => new()
        {
            Title = $"Episode {number}", EpisodeNumber = number, EndEpisodeNumber = end, SeasonId = season.Id, LibraryId = library.Id, LastMetadataRefresh = refreshed
        };
        var before = RangeEpisode(32, 33, Cutoff.AddDays(-3));
        var after = RangeEpisode(34, 35, Cutoff.AddHours(1));
        var single = RangeEpisode(36, null, Cutoff.AddDays(-3));
        var locked = RangeEpisode(37, 38, Cutoff.AddDays(-3));
        locked.LockField(nameof(MediaItem.Title));
        var gone = RangeEpisode(39, 40, Cutoff.AddDays(-3));
        gone.MissingSince = Cutoff.AddDays(-1);
        var never = RangeEpisode(41, 42, null);
        await using (var seed = database.NewContext())
        {
            seed.AddRange(library, other, show, season, before, after, single, locked, gone, never);
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var db = database.NewContext();
        var repository = new MediaRepository(NullLogger<MediaRepository>.Instance, db);

        (await repository.ForgetMetadataOfEpisodeRangesRefreshedBeforeAsync(Cutoff)).Should().Contain(library.Id).And.NotContain(other.Id);

        var refreshed = await db.Set<Episode>().AsNoTracking()
            .Where(e => e.SeasonId == season.Id)
            .OrderBy(e => e.EpisodeNumber)
            .Select(e => new { e.EpisodeNumber, e.LastMetadataRefresh })
            .ToListAsync(TestContext.Current.CancellationToken);
        refreshed.Where(e => e.LastMetadataRefresh == null).Select(e => e.EpisodeNumber).Should().Equal(32, 41);
        (await repository.ForgetMetadataOfEpisodeRangesRefreshedBeforeAsync(Cutoff)).Should().NotContain(library.Id);
    }

    [Fact]
    public async Task A_range_that_grows_is_looked_up_again()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);

        var library = new MediaLibrary { Name = "Specials", Type = LibraryType.TvShow, FolderPaths = ["/specials"] };
        var show = new TvShow { Title = "Doctor Who", LibraryId = library.Id };
        var season = new Season { Title = "Season 4", SeasonNumber = 4, TvShowId = show.Id, LibraryId = library.Id };
        var episode = new Episode { Title = "The Stolen Earth", EpisodeNumber = 12, SeasonId = season.Id, LibraryId = library.Id, LastMetadataRefresh = Cutoff };
        await using (var seed = database.NewContext())
        {
            seed.AddRange(library, show, season, episode);
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using (var db = database.NewContext())
        {
            await new MediaRepository(NullLogger<MediaRepository>.Instance, db).WidenEpisodeRangeAsync(episode.Id, 13);
        }

        await using var read = database.NewContext();
        var stored = await read.Set<Episode>().AsNoTracking().SingleAsync(e => e.Id == episode.Id, TestContext.Current.CancellationToken);
        stored.EndEpisodeNumber.Should().Be(13);
        stored.LastMetadataRefresh.Should().BeNull();
    }
}
