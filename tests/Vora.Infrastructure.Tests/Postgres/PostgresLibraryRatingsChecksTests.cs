using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Vora.Application.Posters;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresLibraryRatingsChecksTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly DateTime Checked = new(2026, 11, 15, 7, 40, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Forgetting_a_librarys_ratings_checks_resets_its_movies_and_shows_but_not_episodes_or_other_libraries()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;

        var library = new MediaLibrary { Name = "Mixed " + Guid.NewGuid().ToString("N")[..6], Type = LibraryType.Movie, FolderPaths = ["/mixed"] };
        var otherLibrary = new MediaLibrary { Name = "Other " + Guid.NewGuid().ToString("N")[..6], Type = LibraryType.Movie, FolderPaths = ["/other"] };
        var movie = new Movie { Title = "Apollo 13", LibraryId = library.Id, RatingsCheckedAt = Checked };
        var show = new TvShow { Title = "Chuck", LibraryId = library.Id, RatingsCheckedAt = Checked };
        var season = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = library.Id, RatingsCheckedAt = Checked };
        var episode = new Episode { Title = "Pilot", EpisodeNumber = 1, SeasonId = season.Id, LibraryId = library.Id, RatingsCheckedAt = Checked };
        var elsewhere = new Movie { Title = "Contact", LibraryId = otherLibrary.Id, RatingsCheckedAt = Checked };
        await using (var seed = database.NewContext())
        {
            seed.AddRange(library, otherLibrary, movie, show, season, episode, elsewhere);
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using (var db = database.NewContext())
        {
            await new LibraryRepository(db, Substitute.For<IOverlaySweepService>()).ForgetRatingsChecksAsync(library.Id);
        }

        await using var read = database.NewContext();
        var checkedAt = await read.MediaItems
            .Where(m => m.LibraryId == library.Id || m.LibraryId == otherLibrary.Id)
            .ToDictionaryAsync(m => m.Id, m => m.RatingsCheckedAt, cancellationToken);
        checkedAt[movie.Id].Should().BeNull();
        checkedAt[show.Id].Should().BeNull();
        checkedAt[season.Id].Should().Be(Checked);
        checkedAt[episode.Id].Should().Be(Checked);
        checkedAt[elsewhere.Id].Should().Be(Checked);
    }

    [Fact]
    public async Task Forgetting_a_librarys_online_marker_checks_resets_its_movies_and_episodes_and_no_other_library()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;

        var library = new MediaLibrary { Name = "Marked " + Guid.NewGuid().ToString("N")[..6], Type = LibraryType.TvShow, FolderPaths = ["/marked"], MarkerSource = MarkerSource.OnlinePreferred };
        var otherLibrary = new MediaLibrary { Name = "Other " + Guid.NewGuid().ToString("N")[..6], Type = LibraryType.Movie, FolderPaths = ["/other"], MarkerSource = MarkerSource.OnlinePreferred };
        var show = new TvShow { Title = "Chuck", LibraryId = library.Id };
        var season = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = library.Id };
        var episode = new Episode { Title = "Pilot", EpisodeNumber = 1, SeasonId = season.Id, LibraryId = library.Id, OnlineMarkersCheckedAt = Checked };
        var elsewhere = new Movie { Title = "Contact", LibraryId = otherLibrary.Id, OnlineMarkersCheckedAt = Checked };
        await using (var seed = database.NewContext())
        {
            seed.AddRange(library, otherLibrary, show, season, episode, elsewhere);
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using (var db = database.NewContext())
        {
            await new LibraryRepository(db, Substitute.For<IOverlaySweepService>()).ForgetOnlineMarkerChecksAsync(library.Id);
        }

        await using var read = database.NewContext();
        var checkedAt = await read.MediaItems
            .Where(m => m.Id == episode.Id || m.Id == elsewhere.Id)
            .ToDictionaryAsync(m => m.Id, m => m.OnlineMarkersCheckedAt, cancellationToken);
        checkedAt[episode.Id].Should().BeNull();
        checkedAt[elsewhere.Id].Should().Be(Checked);
    }
}
