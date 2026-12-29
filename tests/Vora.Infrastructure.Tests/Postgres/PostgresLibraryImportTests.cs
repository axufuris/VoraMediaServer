using Microsoft.EntityFrameworkCore;
using Vora.Application.LibraryMigration;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresLibraryImportTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly DateTime WatchedOnPlexLongAgo = new(2019, 4, 4, 18, 43, 45, DateTimeKind.Utc);
    private static readonly DateTime WatchedInVora = new DateTime(2026, 12, 9, 7, 21, 2, DateTimeKind.Utc).AddTicks(3461100);

    private sealed record World(Guid ProfileId, Episode Imported, Episode WatchedHere, Episode Untouched);

    private async Task<World> SeedAsync(CancellationToken cancellationToken)
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var library = new MediaLibrary { Name = "Shows " + tag, Type = LibraryType.TvShow, FolderPaths = ["/tv/" + tag] };
        var show = new TvShow { Title = "Brooklyn Nine-Nine " + tag, LibraryId = library.Id };
        var season = new Season { Title = "Season 2", SeasonNumber = 2, TvShowId = show.Id, LibraryId = library.Id };
        var imported = new Episode { Title = "Captain Peralta", EpisodeNumber = 18, SeasonId = season.Id, LibraryId = library.Id };
        var watchedHere = new Episode { Title = "Windbreaker City", EpisodeNumber = 15, SeasonId = season.Id, LibraryId = library.Id };
        var untouched = new Episode { Title = "Sabotage", EpisodeNumber = 19, SeasonId = season.Id, LibraryId = library.Id };
        var account = new User { Email = $"{tag}@example.com", DisplayName = "Andy " + tag };
        var profile = new UserProfile { Name = "Andy", UserId = account.Id };

        await using var db = database.NewContext();
        db.AddRange(library, show, season, imported, watchedHere, untouched, account, profile);
        db.UserMediaStates.AddRange(
            new UserMediaState { ProfileId = profile.Id, MediaItemId = imported.Id, IsPlayed = true, LastPlayedAt = WatchedOnPlexLongAgo },
            new UserMediaState { ProfileId = profile.Id, MediaItemId = watchedHere.Id, IsPlayed = true, LastPlayedAt = WatchedInVora });
        await db.SaveChangesAsync(cancellationToken);
        return new World(profile.Id, imported, watchedHere, untouched);
    }

    private static Task<UserMediaState?> StateAsync(VoraDbContext db, Guid profileId, Guid mediaItemId, CancellationToken cancellationToken) =>
        db.UserMediaStates.AsNoTracking().SingleOrDefaultAsync(s => s.ProfileId == profileId && s.MediaItemId == mediaItemId, cancellationToken);

    [Fact]
    public async Task A_reimport_clears_what_an_earlier_import_marked_watched_and_keeps_what_was_watched_in_Vora()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await SeedAsync(cancellationToken);

        int cleared;
        await using (var db = database.NewContext())
        {
            cleared = (await new LibraryMigrationRepository(db).ClearImportedWatchStatesAsync(world.ProfileId, [world.Imported.Id, world.WatchedHere.Id, world.Untouched.Id])).Cleared;
        }

        await using var after = database.NewContext();
        cleared.Should().Be(1);
        (await StateAsync(after, world.ProfileId, world.Imported.Id, cancellationToken)).Should().BeNull();
        ((await StateAsync(after, world.ProfileId, world.WatchedHere.Id, cancellationToken))?.IsPlayed).Should().BeTrue();
    }

    [Fact]
    public async Task A_reimport_keeps_a_Vora_watch_newer_than_Plex_and_takes_Plex_for_one_an_import_wrote()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await SeedAsync(cancellationToken);
        var partWayOnPlex = new DateTime(2026, 12, 9, 6, 42, 38, DateTimeKind.Utc);

        await using (var db = database.NewContext())
        {
            await new LibraryMigrationRepository(db).BulkUpsertWatchStatesAsync(world.ProfileId,
            [
                new WatchStateUpsert { MediaItemId = world.WatchedHere.Id, IsPlayed = false, ResumePositionSeconds = 345, LastPlayedAt = new DateTime(2026, 12, 9, 6, 0, 0, DateTimeKind.Utc) },
                new WatchStateUpsert { MediaItemId = world.Imported.Id, IsPlayed = false, ResumePositionSeconds = 600, LastPlayedAt = partWayOnPlex },
                new WatchStateUpsert { MediaItemId = world.Untouched.Id, IsPlayed = true, ResumePositionSeconds = 0, LastPlayedAt = null },
            ]);
        }

        await using var after = database.NewContext();
        var watchedHere = await StateAsync(after, world.ProfileId, world.WatchedHere.Id, cancellationToken);
        var imported = await StateAsync(after, world.ProfileId, world.Imported.Id, cancellationToken);
        var untouched = await StateAsync(after, world.ProfileId, world.Untouched.Id, cancellationToken);
        (watchedHere?.IsPlayed).Should().BeTrue();
        (watchedHere?.LastPlayedAt).Should().Be(WatchedInVora);
        (imported?.IsPlayed).Should().BeFalse();
        (imported?.ResumePositionSeconds).Should().Be(600);
        (untouched?.LastPlayedAt is DateTime at && ImportedWatchStates.CameFromAnImport(at)).Should().BeTrue();
    }
}
