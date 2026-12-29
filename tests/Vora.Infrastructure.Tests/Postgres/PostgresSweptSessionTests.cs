using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Devices;
using Vora.Application.Integrations;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresSweptSessionTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private const double Duration = 3600;

    private readonly IPlaybackWebhooks _webhooks = Substitute.For<IPlaybackWebhooks>();

    private sealed class World
    {
        public string Tag { get; } = Guid.NewGuid().ToString("N")[..8];
        public MediaLibrary Library { get; }
        public User Account { get; }
        public UserProfile Profile { get; }
        public ClientDevice Device { get; }
        public ClientDevice OtherDevice { get; }
        public Movie Movie { get; }

        public World()
        {
            Library = new MediaLibrary { Name = "Movies " + Tag, Type = LibraryType.Movie, FolderPaths = ["/movies"] };
            Account = new User { Email = $"{Tag}@example.com", DisplayName = "Andy" };
            Profile = new UserProfile { Name = "Andy", UserId = Account.Id };
            Device = new ClientDevice { DeviceId = "phone-" + Tag, ClientName = "Vora iOS", DeviceName = "iPhone" };
            OtherDevice = new ClientDevice { DeviceId = "tv-" + Tag, ClientName = "Vora Android", DeviceName = "Shield" };
            Movie = new Movie { Title = "Arrival " + Tag, LibraryId = Library.Id };
        }

        public StreamSession Play(DateTime lastPingAt, ClientDevice? device = null, Guid? extraId = null, DateTime? startedAt = null, bool paused = false) => new()
        {
            MediaItemId = Movie.Id,
            MediaPartId = Guid.NewGuid(),
            ExtraId = extraId,
            UserId = Account.Id,
            UserProfileId = Profile.Id,
            ClientDeviceId = (device ?? Device).Id,
            Strategy = "DirectPlay",
            VideoStrategy = "DirectPlay",
            AudioStrategy = "DirectPlay",
            SubtitleStrategy = "None",
            StartedAt = startedAt ?? lastPingAt.AddMinutes(-20),
            LastPingAt = lastPingAt,
            CurrentPosition = 600,
            IsPaused = paused
        };
    }

    private async Task<World> SeedAsync()
    {
        var world = new World();
        await using var seed = database.NewContext();
        seed.AddRange(world.Library, world.Account, world.Profile, world.Device, world.OtherDevice, world.Movie);
        await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        return world;
    }

    private static async Task AddAsync(PostgresDatabase database, params StreamSession[] sessions)
    {
        await using var seed = database.NewContext();
        seed.AddRange(sessions);
        await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private StreamManager Manager(VoraDbContext db)
    {
        var settings = Substitute.For<ISystemSettingsRepository>();
        return new StreamManager(
            new StreamRepository(db),
            Substitute.For<IBestPathDecisionManager>(),
            settings,
            Substitute.For<IStreamingTokenSigner>(),
            Substitute.For<IClientNotifier>(),
            Substitute.For<ITranscodeService>(),
            Options.Create(new StoragePathsOptions()),
            Substitute.For<IClientLocationResolver>(),
            Substitute.For<IMediaAnalyzerService>(),
            Substitute.For<IHardwareCapabilityService>(),
            Substitute.For<IWatchlistManager>(),
            Substitute.For<IPartResolutionManager>(),
            playbackWebhooks: _webhooks);
    }

    private async Task<StreamSession> ReadAsync(Guid id)
    {
        await using var db = database.NewContext();
        return await db.StreamSessions.AsNoTracking().SingleAsync(s => s.Id == id, TestContext.Current.CancellationToken);
    }

    private async Task<UserMediaState?> StateAsync(World world)
    {
        await using var db = database.NewContext();
        return await db.UserMediaStates.AsNoTracking().SingleOrDefaultAsync(s => s.ProfileId == world.Profile.Id && s.MediaItemId == world.Movie.Id, TestContext.Current.CancellationToken);
    }

    private async Task PingAsync(Guid sessionId, double position, bool paused = false)
    {
        await using var db = database.NewContext();
        await Manager(db).PingSessionAsync(sessionId, position, Duration, paused);
    }

    private async Task SweepAsync()
    {
        await using var db = database.NewContext();
        await Manager(db).EndDeadSessionsAsync();
    }

    [Fact]
    public async Task A_session_swept_at_its_last_ping_comes_back_on_its_next_ping_and_records_progress()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var backgrounded = world.Play(DateTime.UtcNow.AddMinutes(-12), paused: true);
        await AddAsync(database, backgrounded);

        await SweepAsync();
        (await ReadAsync(backgrounded.Id)).EndedAt.Should().NotBeNull();
        await _webhooks.Received(1).StoppedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(backgrounded.Id)));

        await PingAsync(backgrounded.Id, 1800, paused: true);

        var back = await ReadAsync(backgrounded.Id);
        back.EndedAt.Should().BeNull();
        back.CurrentPosition.Should().Be(1800);
        back.LastPingAt.Should().BeAfter(DateTime.UtcNow.AddMinutes(-1));
        back.TotalPausedDuration.Should().BeGreaterThan(11 * 60);
        var state = await StateAsync(world);
        state.Should().NotBeNull();
        state?.ResumePositionSeconds.Should().Be(1800);
        await _webhooks.Received(1).StartedAsync(backgrounded.Id);
        await _webhooks.Received(1).PauseChangedAsync(backgrounded.Id, true);
    }

    [Fact]
    public async Task An_explicitly_stopped_session_stays_ended_on_a_late_ping()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var closed = world.Play(DateTime.UtcNow);
        await AddAsync(database, closed);

        await using (var db = database.NewContext())
        {
            await Manager(db).StopSessionAsync(closed.Id);
        }
        var stopped = await ReadAsync(closed.Id);
        await PingAsync(closed.Id, 1800);

        stopped.EndedAt.Should().NotBeNull();
        stopped.EndedAt.Should().NotBe(stopped.LastPingAt);
        var after = await ReadAsync(closed.Id);
        after.EndedAt.Should().Be(stopped.EndedAt);
        after.CurrentPosition.Should().Be(600);
        (await StateAsync(world)).Should().BeNull();
        await _webhooks.Received(1).StoppedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == closed.Id));
        await _webhooks.DidNotReceive().StartedAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task A_swept_session_the_player_then_closed_stays_ended_and_is_not_announced_twice()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var swept = world.Play(DateTime.UtcNow.AddMinutes(-12));
        await AddAsync(database, swept);

        await SweepAsync();
        await using (var db = database.NewContext())
        {
            await Manager(db).StopSessionAsync(swept.Id);
        }
        await PingAsync(swept.Id, 1800);

        var after = await ReadAsync(swept.Id);
        after.EndedAt.Should().NotBeNull();
        after.EndedAt.Should().BeAfter(after.LastPingAt);
        after.EndedAt.Should().BeBefore(after.LastPingAt.AddSeconds(1));
        await _webhooks.Received(1).StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
        await _webhooks.DidNotReceive().StartedAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task A_swept_session_replaced_by_a_newer_one_on_its_device_stays_ended()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var swept = world.Play(DateTime.UtcNow.AddMinutes(-12));
        var elsewhere = world.Play(DateTime.UtcNow.AddMinutes(-12), world.OtherDevice);
        await AddAsync(database, swept, elsewhere);
        await SweepAsync();
        await AddAsync(database, world.Play(DateTime.UtcNow, startedAt: DateTime.UtcNow.AddMinutes(-1)));

        await PingAsync(swept.Id, 1800);
        await PingAsync(elsewhere.Id, 1200);

        (await ReadAsync(swept.Id)).EndedAt.Should().NotBeNull();
        (await ReadAsync(elsewhere.Id)).EndedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_ping_for_a_trailer_that_was_forgotten_does_nothing()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var trailer = world.Play(DateTime.UtcNow.AddMinutes(-12), extraId: Guid.NewGuid());
        await AddAsync(database, trailer);

        await SweepAsync();
        await PingAsync(trailer.Id, 30);

        await using var db = database.NewContext();
        (await db.StreamSessions.AnyAsync(s => s.Id == trailer.Id, TestContext.Current.CancellationToken)).Should().BeFalse();
        (await StateAsync(world)).Should().BeNull();
        await _webhooks.DidNotReceiveWithAnyArgs().StartedAsync(default);
    }

    [Fact]
    public async Task Ending_a_devices_sessions_answers_only_the_ones_it_ended()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var playing = world.Play(DateTime.UtcNow);
        var trailer = world.Play(DateTime.UtcNow, extraId: Guid.NewGuid());
        var swept = world.Play(DateTime.UtcNow.AddMinutes(-12));
        var otherDevice = world.Play(DateTime.UtcNow, world.OtherDevice);
        await AddAsync(database, playing, trailer, swept, otherDevice);
        await SweepAsync();

        await using var db = database.NewContext();
        var repository = new StreamRepository(db);
        var first = await repository.EndActiveSessionsForDeviceAsync(world.Device.Id);
        var second = await repository.EndActiveSessionsForDeviceAsync(world.Device.Id);

        first.Should().Equal(playing.Id);
        second.Should().BeEmpty();
        var ended = await ReadAsync(playing.Id);
        ended.EndedAt.Should().BeAfter(ended.LastPingAt);
        (await db.StreamSessions.AnyAsync(s => s.Id == trailer.Id, TestContext.Current.CancellationToken)).Should().BeFalse();
        (await ReadAsync(otherDevice.Id)).EndedAt.Should().BeNull();
    }

    [Fact]
    public async Task Stopping_a_session_says_it_was_playing_only_the_first_time_and_the_sweep_then_skips_it()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var silent = world.Play(DateTime.UtcNow.AddMinutes(-12));
        await AddAsync(database, silent);

        await using var db = database.NewContext();
        var repository = new StreamRepository(db);
        var first = await repository.StopVideoSessionAsync(silent.Id);
        var second = await repository.StopVideoSessionAsync(silent.Id);
        var swept = await repository.EndDeadSessionsAsync();

        first.Should().BeTrue();
        second.Should().BeFalse();
        swept.Should().NotContain(silent.Id);
    }
}
