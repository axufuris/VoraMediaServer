using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresMarkerRemovalTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static MediaItemMarker Marker(Guid mediaItemId, MarkerType type, int start, int end) =>
        new() { MediaItemId = mediaItemId, Type = type, Start = TimeSpan.FromSeconds(start), End = TimeSpan.FromSeconds(end) };

    [Fact]
    public async Task Removing_a_librarys_markers_clears_its_movies_and_episodes_and_keeps_hand_edited_ones_and_other_libraries()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var analyzedAt = DateTime.UtcNow.AddDays(-1);

        var shows = new MediaLibrary { Name = "Shows", Type = LibraryType.TvShow, FolderPaths = ["/tv"] };
        var show = new TvShow { Title = "The Office (US)", LibraryId = shows.Id };
        var season = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = shows.Id };
        var pilot = new Episode { Title = "Pilot", EpisodeNumber = 1, SeasonId = season.Id, LibraryId = shows.Id, MarkersAnalyzedAt = analyzedAt };
        var handEdited = new Episode { Title = "Diversity Day", EpisodeNumber = 2, SeasonId = season.Id, LibraryId = shows.Id, MarkersAnalyzedAt = analyzedAt, LockedFields = ["Markers"] };

        var movies = new MediaLibrary { Name = "Movies", Type = LibraryType.Movie, FolderPaths = ["/movies"] };
        var heat = new Movie { Title = "Heat", LibraryId = movies.Id, MarkersAnalyzedAt = analyzedAt };

        await using (var seed = database.NewContext())
        {
            seed.AddRange(shows, show, season, pilot, handEdited, movies, heat);
            seed.AddRange(
                Marker(pilot.Id, MarkerType.Intro, 30, 60),
                Marker(pilot.Id, MarkerType.Credits, 1300, 1320),
                Marker(handEdited.Id, MarkerType.Intro, 10, 40),
                Marker(heat.Id, MarkerType.Credits, 9500, 10200));
            await seed.SaveChangesAsync(cancellationToken);
        }

        int removed;
        await using (var db = database.NewContext())
        {
            removed = await new MediaRepository(NullLogger<MediaRepository>.Instance, db).RemoveLibraryMarkersAsync(shows.Id, cancellationToken);
        }

        await using var after = database.NewContext();
        removed.Should().Be(2);
        (await after.Set<MediaItemMarker>().CountAsync(m => m.MediaItemId == pilot.Id, cancellationToken)).Should().Be(0);
        (await after.Set<MediaItemMarker>().CountAsync(m => m.MediaItemId == handEdited.Id, cancellationToken)).Should().Be(1);
        (await after.Set<MediaItemMarker>().CountAsync(m => m.MediaItemId == heat.Id, cancellationToken)).Should().Be(1);
        (await after.MediaItems.Where(m => m.Id == pilot.Id).Select(m => m.MarkersAnalyzedAt).SingleAsync(cancellationToken)).Should().BeNull();
        (await after.MediaItems.Where(m => m.Id == handEdited.Id).Select(m => m.MarkersAnalyzedAt).SingleAsync(cancellationToken)).Should().NotBeNull();
        (await after.MediaItems.Where(m => m.Id == heat.Id).Select(m => m.MarkersAnalyzedAt).SingleAsync(cancellationToken)).Should().NotBeNull();
    }
}
