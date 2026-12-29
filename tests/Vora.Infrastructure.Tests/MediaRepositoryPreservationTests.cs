using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;
using Xunit;

namespace Vora.Infrastructure.Tests;

public class MediaRepositoryPreservationTests
{
    private static VoraDbContext NewContext() =>
        new(new DbContextOptionsBuilder<VoraDbContext>()
            .UseInMemoryDatabase("preservation-tests-" + Guid.NewGuid().ToString("N"))
            .Options);

    private static (Guid LibraryId, Guid ProfileId) Seed(VoraDbContext db)
    {
        var libraryId = Guid.NewGuid();
        var profileId = Guid.NewGuid();
        db.Set<MediaLibrary>().Add(new MediaLibrary
        {
            Id = libraryId,
            Name = "Movies",
            Type = LibraryType.Movie,
            FolderPaths = new List<string> { "/media/movies" }
        });
        db.Set<UserProfile>().Add(new UserProfile { Id = profileId, Name = "Test", UserId = Guid.NewGuid() });
        db.SaveChanges();
        return (libraryId, profileId);
    }

    [Fact]
    public async Task DeleteThenReAdd_RestoresRatingAndWatchState_ByExternalId()
    {
        using var db = NewContext();
        var (libraryId, profileId) = Seed(db);
        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, db);

        var movie = new Movie { Title = "The Matrix", LibraryId = libraryId, TmdbId = "603" };
        await repo.AddMediaItemAsync(movie);

        db.UserMediaRatings.Add(new UserMediaRating { ProfileId = profileId, MediaItemId = movie.Id, Rating = 9m, RatedAt = DateTime.UtcNow });
        db.UserMediaStates.Add(new UserMediaState { ProfileId = profileId, MediaItemId = movie.Id, ResumePositionSeconds = 1234, IsPlayed = false, LastPlayedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await repo.DeleteMediaItemAsync(movie.Id, NoSeriesCanvases.Instance);

        Assert.Equal(1, await db.PreservedUserMediaData.CountAsync(TestContext.Current.CancellationToken));

        var readded = new Movie { Title = "The Matrix", LibraryId = libraryId, TmdbId = "603" };
        await repo.AddMediaItemAsync(readded);

        var rating = await db.UserMediaRatings.FirstOrDefaultAsync(r => r.MediaItemId == readded.Id && r.ProfileId == profileId, TestContext.Current.CancellationToken);
        var state = await db.UserMediaStates.FirstOrDefaultAsync(s => s.MediaItemId == readded.Id && s.ProfileId == profileId, TestContext.Current.CancellationToken);

        Assert.NotNull(rating);
        Assert.Equal(9m, rating!.Rating);
        Assert.NotNull(state);
        Assert.Equal(1234, state!.ResumePositionSeconds);
        Assert.Equal(0, await db.PreservedUserMediaData.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DeleteThenReAdd_KeepsWhenTheWatchStateWasLastChangedByHand()
    {
        using var db = NewContext();
        var (libraryId, profileId) = Seed(db);
        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        var playedAt = new DateTime(2026, 12, 20, 21, 4, 0, DateTimeKind.Utc);
        var markedAt = playedAt.AddHours(2);

        var movie = new Movie { Title = "Arrival", LibraryId = libraryId, TmdbId = "329865" };
        await repo.AddMediaItemAsync(movie);
        db.UserMediaStates.Add(new UserMediaState { ProfileId = profileId, MediaItemId = movie.Id, IsPlayed = true, LastPlayedAt = playedAt, StateChangedAt = markedAt });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await repo.DeleteMediaItemAsync(movie.Id, NoSeriesCanvases.Instance);

        (await db.PreservedUserMediaData.SingleAsync(TestContext.Current.CancellationToken)).StateChangedAt.Should().Be(markedAt);

        var readded = new Movie { Title = "Arrival", LibraryId = libraryId, TmdbId = "329865" };
        await repo.AddMediaItemAsync(readded);

        var state = await db.UserMediaStates.SingleAsync(s => s.MediaItemId == readded.Id && s.ProfileId == profileId, TestContext.Current.CancellationToken);
        state.Should().BeEquivalentTo(new { IsPlayed = true, LastPlayedAt = playedAt, StateChangedAt = (DateTime?)markedAt });
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task DeletingTwoCopies_KeepsWhicheverWasChangedLast_AChangeByHandCountingAsAChange(bool markedCopyFirst, bool playedAfterTheMark)
    {
        using var db = NewContext();
        var (libraryId, profileId) = Seed(db);
        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        var markedAt = new DateTime(2026, 12, 20, 21, 4, 0, DateTimeKind.Utc);
        var playedAt = playedAfterTheMark ? markedAt.AddHours(1) : markedAt.AddHours(-1);

        var played = new Movie { Title = "Arrival", LibraryId = libraryId, TmdbId = "329865" };
        var marked = new Movie { Title = "Arrival", LibraryId = libraryId, TmdbId = "329865" };
        await repo.AddMediaItemAsync(played);
        await repo.AddMediaItemAsync(marked);
        db.UserMediaStates.Add(new UserMediaState { ProfileId = profileId, MediaItemId = played.Id, ResumePositionSeconds = 2400, LastPlayedAt = playedAt });
        db.UserMediaStates.Add(new UserMediaState { ProfileId = profileId, MediaItemId = marked.Id, IsPlayed = true, LastPlayedAt = markedAt.AddHours(-2), StateChangedAt = markedAt });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await repo.DeleteMediaItemAsync(markedCopyFirst ? marked.Id : played.Id, NoSeriesCanvases.Instance);
        await repo.DeleteMediaItemAsync(markedCopyFirst ? played.Id : marked.Id, NoSeriesCanvases.Instance);

        var archive = await db.PreservedUserMediaData.SingleAsync(TestContext.Current.CancellationToken);
        if (playedAfterTheMark) archive.Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 2400.0, LastPlayedAt = (DateTime?)playedAt, StateChangedAt = (DateTime?)null });
        else archive.Should().BeEquivalentTo(new { IsPlayed = true, ResumePositionSeconds = 0.0, StateChangedAt = (DateTime?)markedAt });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReAdd_OverAStateAlreadyThere_KeepsWhicheverWasChangedLast_AChangeByHandCountingAsAChange(bool playedAfterTheMark)
    {
        using var db = NewContext();
        var (libraryId, profileId) = Seed(db);
        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        var markedAt = new DateTime(2026, 12, 20, 21, 4, 0, DateTimeKind.Utc);
        var playedAt = playedAfterTheMark ? markedAt.AddHours(1) : markedAt.AddHours(-1);

        var movie = new Movie { Title = "Arrival", LibraryId = libraryId, TmdbId = "329865" };
        await repo.AddMediaItemAsync(movie);
        db.UserMediaStates.Add(new UserMediaState { ProfileId = profileId, MediaItemId = movie.Id, IsPlayed = true, LastPlayedAt = markedAt.AddHours(-2), StateChangedAt = markedAt });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await repo.DeleteMediaItemAsync(movie.Id, NoSeriesCanvases.Instance);

        var readded = new Movie { Title = "Arrival", LibraryId = libraryId, TmdbId = "329865" };
        db.UserMediaStates.Add(new UserMediaState { ProfileId = profileId, MediaItemId = readded.Id, ResumePositionSeconds = 2400, LastPlayedAt = playedAt });
        await repo.AddMediaItemAsync(readded);

        var state = await db.UserMediaStates.SingleAsync(s => s.MediaItemId == readded.Id && s.ProfileId == profileId, TestContext.Current.CancellationToken);
        if (playedAfterTheMark) state.Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 2400.0, LastPlayedAt = playedAt, StateChangedAt = (DateTime?)null });
        else state.Should().BeEquivalentTo(new { IsPlayed = true, ResumePositionSeconds = 0.0, StateChangedAt = (DateTime?)markedAt });
        (await db.PreservedUserMediaData.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    [Fact]
    public async Task ReAdd_WithDifferentExternalId_DoesNotRestore()
    {
        using var db = NewContext();
        var (libraryId, profileId) = Seed(db);
        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, db);

        var movie = new Movie { Title = "The Matrix", LibraryId = libraryId, TmdbId = "603" };
        await repo.AddMediaItemAsync(movie);
        db.UserMediaRatings.Add(new UserMediaRating { ProfileId = profileId, MediaItemId = movie.Id, Rating = 9m, RatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await repo.DeleteMediaItemAsync(movie.Id, NoSeriesCanvases.Instance);

        var unrelated = new Movie { Title = "Other", LibraryId = libraryId, TmdbId = "999" };
        await repo.AddMediaItemAsync(unrelated);

        Assert.False(await db.UserMediaRatings.AnyAsync(r => r.MediaItemId == unrelated.Id, TestContext.Current.CancellationToken));
        Assert.Equal(1, await db.PreservedUserMediaData.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SyncItemEditionFromParts_UsesBestResolutionPartsEdition()
    {
        using var db = NewContext();
        var (libraryId, _) = Seed(db);
        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, db);

        var movie = new Movie { Title = "Blade Runner", LibraryId = libraryId, TmdbId = "78" };
        await repo.AddMediaItemAsync(movie);

        db.MediaParts.Add(new MediaPart { FilePath = "/m/br-1080-dc.mkv", MediaItemId = movie.Id, Resolution = "1080p", Edition = "Director's Cut" });
        db.MediaParts.Add(new MediaPart { FilePath = "/m/br-2160-theatrical.mkv", MediaItemId = movie.Id, Resolution = "2160p", Edition = null });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await repo.SyncItemEditionFromPartsAsync(movie.Id);

        var refreshed = await db.MediaItems.FindAsync([movie.Id], TestContext.Current.CancellationToken);
        Assert.Null(refreshed!.Edition); // best (2160p) part has no edition
    }

    [Fact]
    public async Task SyncItemEditionFromParts_TakesEditionOfHighestResolutionPart()
    {
        using var db = NewContext();
        var (libraryId, _) = Seed(db);
        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, db);

        var movie = new Movie { Title = "Dune", LibraryId = libraryId, TmdbId = "438631" };
        await repo.AddMediaItemAsync(movie);

        db.MediaParts.Add(new MediaPart { FilePath = "/m/dune-1080.mkv", MediaItemId = movie.Id, Resolution = "1080p", Edition = null });
        db.MediaParts.Add(new MediaPart { FilePath = "/m/dune-2160-imax.mkv", MediaItemId = movie.Id, Resolution = "2160p", Edition = "IMAX" });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await repo.SyncItemEditionFromPartsAsync(movie.Id);

        var refreshed = await db.MediaItems.FindAsync([movie.Id], TestContext.Current.CancellationToken);
        Assert.Equal("IMAX", refreshed!.Edition);
    }

    [Fact]
    public async Task DeleteMovie_WithoutExternalId_DoesNotArchive()
    {
        using var db = NewContext();
        var (libraryId, profileId) = Seed(db);
        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, db);

        var movie = new Movie { Title = "Home Video", LibraryId = libraryId };
        await repo.AddMediaItemAsync(movie);
        db.UserMediaRatings.Add(new UserMediaRating { ProfileId = profileId, MediaItemId = movie.Id, Rating = 7m, RatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await repo.DeleteMediaItemAsync(movie.Id, NoSeriesCanvases.Instance);

        Assert.Equal(0, await db.PreservedUserMediaData.CountAsync(TestContext.Current.CancellationToken));
    }
}
