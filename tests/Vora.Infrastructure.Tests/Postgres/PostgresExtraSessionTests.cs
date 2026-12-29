using Microsoft.EntityFrameworkCore;
using Vora.Application.SmartLists.Dtos;
using Vora.Application.Streaming;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresExtraSessionTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private sealed class World
    {
        public string Tag { get; } = Guid.NewGuid().ToString("N")[..8];
        public MediaLibrary Library { get; }
        public User Account { get; }
        public UserProfile Profile { get; }
        public ClientDevice Device { get; }
        public Movie Watched { get; }
        public Movie TrailerOnly { get; }

        public World()
        {
            Library = new MediaLibrary { Name = "Movies " + Tag, Type = LibraryType.Movie, FolderPaths = ["/movies"] };
            Account = new User { Email = $"{Tag}@example.com", DisplayName = "Andy" };
            Profile = new UserProfile { Name = "Andy", UserId = Account.Id };
            Device = new ClientDevice { DeviceId = "web-" + Tag, ClientName = "Vora Web", DeviceName = "Web Browser" };
            Watched = new Movie { Title = "Arrival " + Tag, LibraryId = Library.Id };
            TrailerOnly = new Movie { Title = "Dune " + Tag, LibraryId = Library.Id };
        }

        public StreamSession Play(MediaItem item, Guid? extraId, DateTime? endedAt, DateTime? lastPingAt = null) => new()
        {
            MediaItemId = item.Id,
            MediaPartId = Guid.NewGuid(),
            ExtraId = extraId,
            UserId = Account.Id,
            UserProfileId = Profile.Id,
            ClientDeviceId = Device.Id,
            Strategy = "DirectPlay",
            VideoStrategy = "DirectPlay",
            AudioStrategy = "DirectPlay",
            SubtitleStrategy = "None",
            StartedAt = (lastPingAt ?? DateTime.UtcNow).AddMinutes(-2),
            LastPingAt = lastPingAt ?? DateTime.UtcNow,
            EndedAt = endedAt,
        };
    }

    [Fact]
    public async Task A_trailer_playing_now_is_in_no_history_and_no_play_count()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = new World();
        await using (var seed = database.NewContext())
        {
            seed.AddRange(world.Library, world.Account, world.Profile, world.Device, world.Watched, world.TrailerOnly);
            seed.AddRange(
                world.Play(world.Watched, null, DateTime.UtcNow.AddHours(-1)),
                world.Play(world.Watched, Guid.NewGuid(), null),
                world.Play(world.TrailerOnly, Guid.NewGuid(), null));
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        var (adminHistory, _) = await new StreamRepository(db).GetGroupedHistoryAsync(new StreamHistoryQuery(1, 25, world.Tag, world.Profile.Id, TimeZoneInfo.Utc, [], []));
        var (ownHistory, _) = await new UserRepository(db).GetUserPlayHistoryAsync(world.Account.Id, world.Profile.Id, 1, 25, string.Empty, string.Empty);
        var mostWatched = await new SmartListRepository(db).GetSmartListItemsAsync(
            world.Profile.Id, [world.Library.Id], new SmartListRulesDto { MediaTypes = ["Movie"] }, SmartListSortBy.MostWatched, 10);

        adminHistory.Select(row => row.Title).Should().Equal(world.Watched.Title);
        adminHistory.Single().IsGrouped.Should().BeFalse();
        ownHistory.Select(row => row.Title).Should().Equal(world.Watched.Title);
        ownHistory.Single().IsGrouped.Should().BeFalse();
        mostWatched.Select(item => item.Id).Should().Equal(world.Watched.Id);
    }

    [Fact]
    public async Task A_trailer_is_forgotten_when_the_device_plays_something_else_or_stops_answering()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = new World();
        var otherDevice = new ClientDevice { DeviceId = "tv-" + world.Tag, ClientName = "Vora Android", DeviceName = "Shield" };
        var playing = world.Play(world.Watched, Guid.NewGuid(), null);
        var silent = world.Play(world.TrailerOnly, Guid.NewGuid(), null, DateTime.UtcNow.AddMinutes(-10));
        silent.ClientDeviceId = otherDevice.Id;
        var movie = world.Play(world.Watched, null, null);
        await using (var seed = database.NewContext())
        {
            seed.AddRange(world.Library, world.Account, world.Profile, world.Device, otherDevice, world.Watched, world.TrailerOnly, playing, silent, movie);
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        var repository = new StreamRepository(db);
        var ended = await repository.EndDeadSessionsAsync();
        var nowPlaying = await repository.GetNowPlayingSessionsAsync(DateTime.UtcNow.AddMinutes(-1));

        ended.Should().NotContain([silent.Id, playing.Id, movie.Id]);

        nowPlaying.Where(s => s.SessionId == playing.Id).Should().ContainSingle().Which.IsExtra.Should().BeTrue();
        nowPlaying.Where(s => s.SessionId == movie.Id).Should().ContainSingle().Which.IsExtra.Should().BeFalse();
        (await db.StreamSessions.AnyAsync(s => s.Id == silent.Id, cancellationToken)).Should().BeFalse();

        await repository.EndActiveSessionsForDeviceAsync(world.Device.Id);

        (await db.StreamSessions.AnyAsync(s => s.Id == playing.Id, cancellationToken)).Should().BeFalse();
        (await db.StreamSessions.AsNoTracking().SingleAsync(s => s.Id == movie.Id, cancellationToken)).EndedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task A_preview_forgets_the_devices_earlier_trailer_but_leaves_its_title_playing()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = new World();
        var trailer = world.Play(world.TrailerOnly, Guid.NewGuid(), null);
        var movie = world.Play(world.Watched, null, null);
        await using (var seed = database.NewContext())
        {
            seed.AddRange(world.Library, world.Account, world.Profile, world.Device, world.Watched, world.TrailerOnly, trailer, movie);
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        await new StreamRepository(db).EndActiveExtraSessionsForDeviceAsync(world.Device.Id);

        (await db.StreamSessions.AnyAsync(s => s.Id == trailer.Id, cancellationToken)).Should().BeFalse();
        (await db.StreamSessions.AsNoTracking().SingleAsync(s => s.Id == movie.Id, cancellationToken)).EndedAt.Should().BeNull();
    }

    [Fact]
    public async Task Ending_dead_sessions_returns_each_silent_title_once_and_never_a_trailer()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = new World();
        var silentMovie = world.Play(world.Watched, null, null, DateTime.UtcNow.AddMinutes(-10));
        var silentTrailer = world.Play(world.TrailerOnly, Guid.NewGuid(), null, DateTime.UtcNow.AddMinutes(-10));
        var playing = world.Play(world.TrailerOnly, null, null);
        await using (var seed = database.NewContext())
        {
            seed.AddRange(world.Library, world.Account, world.Profile, world.Device, world.Watched, world.TrailerOnly, silentMovie, silentTrailer, playing);
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        var repository = new StreamRepository(db);
        var first = await repository.EndDeadSessionsAsync();
        var second = await repository.EndDeadSessionsAsync();

        first.Should().Contain(silentMovie.Id).And.NotContain([silentTrailer.Id, playing.Id]);
        second.Should().NotContain(silentMovie.Id);
        var ended = await db.StreamSessions.AsNoTracking().SingleAsync(s => s.Id == silentMovie.Id, cancellationToken);
        ended.EndedAt.Should().BeCloseTo(silentMovie.LastPingAt, TimeSpan.FromMilliseconds(1));
        (await db.StreamSessions.AsNoTracking().SingleAsync(s => s.Id == playing.Id, cancellationToken)).EndedAt.Should().BeNull();
    }

    [Fact]
    public async Task History_keeps_plays_since_a_time_and_pages_by_offset()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = new World();
        var old = world.Play(world.Watched, null, DateTime.UtcNow.AddDays(-3), DateTime.UtcNow.AddDays(-3));
        var recent = world.Play(world.TrailerOnly, null, DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(-1));
        await using (var seed = database.NewContext())
        {
            seed.AddRange(world.Library, world.Account, world.Profile, world.Device, world.Watched, world.TrailerOnly, old, recent);
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        var repository = new StreamRepository(db);
        var (since, sinceTotal) = await repository.GetGroupedHistoryAsync(new StreamHistoryQuery(1, 25, world.Tag, world.Profile.Id, TimeZoneInfo.Utc, [], [], Since: DateTime.UtcNow.AddDays(-1)));
        var (secondPage, total) = await repository.GetGroupedHistoryAsync(new StreamHistoryQuery(1, 1, world.Tag, world.Profile.Id, TimeZoneInfo.Utc, [], [], Offset: 1));

        since.Select(row => row.Title).Should().Equal(world.TrailerOnly.Title);
        sinceTotal.Should().Be(1);
        secondPage.Select(row => row.Title).Should().Equal(world.Watched.Title);
        total.Should().Be(2);
    }
}
