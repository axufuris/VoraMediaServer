using Microsoft.EntityFrameworkCore;
using Vora.Application.Media.ViewModels;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresViewingHistoryClearTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private sealed record World(Guid Sam, Guid Andy);

    private async Task<World> SeedAsync(CancellationToken cancellationToken)
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var library = new MediaLibrary { Name = "Movies " + tag, Type = LibraryType.Movie, FolderPaths = ["/movies/" + tag] };
        var movies = Enumerable.Range(1, 8).Select(n => new Movie { Title = $"Movie {n} {tag}", LibraryId = library.Id }).ToList();
        var account = new User { Email = $"{tag}@example.com", DisplayName = "Andy " + tag };
        var sam = new UserProfile { Name = "Sam", UserId = account.Id };
        var andy = new UserProfile { Name = "Andy", UserId = account.Id };

        await using var db = database.NewContext();
        db.AddRange(library, account, sam, andy);
        db.AddRange(movies);
        db.UserMediaStates.AddRange(
            State(sam.Id, movies[0].Id, isPlayed: true, position: 0),
            State(sam.Id, movies[1].Id, isPlayed: true, position: 0),
            State(sam.Id, movies[2].Id, isPlayed: false, position: 1620),
            State(sam.Id, movies[3].Id, isPlayed: false, position: 0),
            State(andy.Id, movies[0].Id, isPlayed: true, position: 0));
        db.UserMediaRatings.AddRange(
            Rating(sam.Id, movies[4].Id, 8m),
            Rating(sam.Id, movies[5].Id, 6.5m),
            Rating(andy.Id, movies[4].Id, 9m));
        db.PreservedUserMediaData.AddRange(
            new PreservedUserMediaData { ProfileId = sam.Id, ContentKey = "both", HasState = true, IsPlayed = true, LastPlayedAt = DateTime.UtcNow, StateChangedAt = DateTime.UtcNow, Rating = 7m, RatedAt = DateTime.UtcNow },
            new PreservedUserMediaData { ProfileId = sam.Id, ContentKey = "watched", HasState = true, ResumePositionSeconds = 300, LastPlayedAt = DateTime.UtcNow },
            new PreservedUserMediaData { ProfileId = sam.Id, ContentKey = "rated", Rating = 5m, RatedAt = DateTime.UtcNow },
            new PreservedUserMediaData { ProfileId = andy.Id, ContentKey = "both", HasState = true, IsPlayed = true, Rating = 9m });
        await db.SaveChangesAsync(cancellationToken);
        return new World(sam.Id, andy.Id);
    }

    private static UserMediaState State(Guid profileId, Guid mediaItemId, bool isPlayed, double position) =>
        new() { ProfileId = profileId, MediaItemId = mediaItemId, IsPlayed = isPlayed, ResumePositionSeconds = position };

    private static UserMediaRating Rating(Guid profileId, Guid mediaItemId, decimal rating) =>
        new() { ProfileId = profileId, MediaItemId = mediaItemId, Rating = rating };

    private async Task<ClearedViewingHistoryVM?> ClearAsync(Guid profileId, bool watchHistory, bool ratings)
    {
        await using var db = database.NewContext();
        return (await new UserMediaStateRepository(db).ClearViewingHistoryAsync(profileId, watchHistory, ratings))?.Removed;
    }

    [Fact]
    public async Task Counts_what_a_profile_has_watched_has_part_watched_and_has_rated()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync(TestContext.Current.CancellationToken);
        await using var db = database.NewContext();

        var history = await new UserMediaStateRepository(db).GetViewingHistoryAsync(world.Sam);

        history.Should().BeEquivalentTo(new { WatchedCount = 2, InProgressCount = 1, RatingCount = 2 });
    }

    [Fact]
    public async Task Clearing_both_removes_the_profiles_watch_states_ratings_and_archived_copies()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await SeedAsync(cancellationToken);

        var cleared = await ClearAsync(world.Sam, watchHistory: true, ratings: true);

        await using var db = database.NewContext();
        cleared.Should().BeEquivalentTo(new { WatchStatesRemoved = 4, RatingsRemoved = 2 });
        (await db.UserMediaStates.CountAsync(s => s.ProfileId == world.Sam, cancellationToken)).Should().Be(0);
        (await db.UserMediaRatings.CountAsync(r => r.ProfileId == world.Sam, cancellationToken)).Should().Be(0);
        (await db.PreservedUserMediaData.CountAsync(p => p.ProfileId == world.Sam, cancellationToken)).Should().Be(0);
    }

    [Fact]
    public async Task Another_profile_keeps_everything()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await SeedAsync(cancellationToken);

        await ClearAsync(world.Sam, watchHistory: true, ratings: true);

        await using var db = database.NewContext();
        (await db.UserMediaStates.CountAsync(s => s.ProfileId == world.Andy, cancellationToken)).Should().Be(1);
        (await db.UserMediaRatings.CountAsync(r => r.ProfileId == world.Andy, cancellationToken)).Should().Be(1);
        (await db.PreservedUserMediaData.SingleAsync(p => p.ProfileId == world.Andy, cancellationToken)).Should().BeEquivalentTo(new { HasState = true, IsPlayed = true, Rating = 9m });
    }

    [Fact]
    public async Task Clearing_the_watch_history_keeps_the_ratings()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await SeedAsync(cancellationToken);

        var cleared = await ClearAsync(world.Sam, watchHistory: true, ratings: false);

        await using var db = database.NewContext();
        cleared.Should().BeEquivalentTo(new { WatchStatesRemoved = 4, RatingsRemoved = 0 });
        (await db.UserMediaStates.CountAsync(s => s.ProfileId == world.Sam, cancellationToken)).Should().Be(0);
        (await db.UserMediaRatings.CountAsync(r => r.ProfileId == world.Sam, cancellationToken)).Should().Be(2);
        var archived = await db.PreservedUserMediaData.Where(p => p.ProfileId == world.Sam).OrderBy(p => p.ContentKey).ToListAsync(cancellationToken);
        archived.Select(p => (p.ContentKey, p.HasState, p.IsPlayed, p.LastPlayedAt, p.StateChangedAt, p.Rating)).Should().Equal(
            ("both", false, false, (DateTime?)null, (DateTime?)null, (decimal?)7m),
            ("rated", false, false, (DateTime?)null, (DateTime?)null, (decimal?)5m));
    }

    [Fact]
    public async Task Clearing_the_ratings_keeps_the_watch_history()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await SeedAsync(cancellationToken);

        var cleared = await ClearAsync(world.Sam, watchHistory: false, ratings: true);

        await using var db = database.NewContext();
        cleared.Should().BeEquivalentTo(new { WatchStatesRemoved = 0, RatingsRemoved = 2 });
        (await db.UserMediaStates.CountAsync(s => s.ProfileId == world.Sam, cancellationToken)).Should().Be(4);
        (await db.UserMediaRatings.CountAsync(r => r.ProfileId == world.Sam, cancellationToken)).Should().Be(0);
        var archived = await db.PreservedUserMediaData.Where(p => p.ProfileId == world.Sam).OrderBy(p => p.ContentKey).ToListAsync(cancellationToken);
        archived.Select(p => (p.ContentKey, p.HasState, p.Rating, p.RatedAt)).Should().Equal(
            ("both", true, (decimal?)null, (DateTime?)null),
            ("watched", true, (decimal?)null, (DateTime?)null));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Clearing_either_drops_the_profiles_stored_for_you_rows(bool watchHistory, bool ratings)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await SeedAsync(cancellationToken);
        await using (var seed = database.NewContext())
        {
            seed.RecommendationSnapshots.AddRange(
                new RecommendationSnapshot { ProfileId = world.Sam, LibraryScope = RecommendationSnapshot.AllLibraries, ProviderId = "local_recommendations", Rows = "[]", GeneratedAt = DateTime.UtcNow },
                new RecommendationSnapshot { ProfileId = world.Sam, LibraryScope = Guid.NewGuid(), ProviderId = "openai_recommendations", Rows = "[]", GeneratedAt = DateTime.UtcNow },
                new RecommendationSnapshot { ProfileId = world.Andy, LibraryScope = RecommendationSnapshot.AllLibraries, ProviderId = "local_recommendations", Rows = "[]", GeneratedAt = DateTime.UtcNow });
            await seed.SaveChangesAsync(cancellationToken);
        }

        await ClearAsync(world.Sam, watchHistory, ratings);

        await using var db = database.NewContext();
        (await db.RecommendationSnapshots.CountAsync(s => s.ProfileId == world.Sam, cancellationToken)).Should().Be(0);
        (await db.RecommendationSnapshots.CountAsync(s => s.ProfileId == world.Andy, cancellationToken)).Should().Be(1);
    }

    [Fact]
    public async Task An_unknown_profile_is_not_found()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var repository = new UserMediaStateRepository(db);

        (await repository.GetViewingHistoryAsync(Guid.NewGuid())).Should().BeNull();
        (await repository.ClearViewingHistoryAsync(Guid.NewGuid(), watchHistory: true, ratings: true)).Should().BeNull();
    }
}
