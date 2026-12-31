using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Devices;
using Vora.Application.Integrations;
using Vora.Application.LibraryMigration;
using Vora.Application.Media;
using Vora.Application.Media.Requests;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Dtos;
using Vora.Application.Tasks;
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
    private readonly PlaybackAnnouncementGate _announcements = new(TimeProvider.System);
    private readonly PingsHeardAfterSilence _heardAfterSilence = new();
    private readonly SteppingClock _clock = new();

    private sealed class SteppingClock : TimeProvider
    {
        private TimeSpan _ahead;

        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + _ahead;

        public void Step(int seconds) => _ahead += TimeSpan.FromSeconds(seconds);
    }

    private sealed class World
    {
        public string Tag { get; } = Guid.NewGuid().ToString("N")[..8];
        public MediaLibrary Library { get; }
        public User Account { get; }
        public UserProfile Profile { get; }
        public ClientDevice Device { get; }
        public ClientDevice OtherDevice { get; }
        public Movie Movie { get; }
        public Movie OtherMovie { get; }

        public World()
        {
            Library = new MediaLibrary { Name = "Movies " + Tag, Type = LibraryType.Movie, FolderPaths = ["/movies"] };
            Account = new User { Email = $"{Tag}@example.com", DisplayName = "Andy" };
            Profile = new UserProfile { Name = "Andy", UserId = Account.Id };
            Device = new ClientDevice { DeviceId = "phone-" + Tag, ClientName = "Vora iOS", DeviceName = "iPhone" };
            OtherDevice = new ClientDevice { DeviceId = "tv-" + Tag, ClientName = "Vora Android", DeviceName = "Shield" };
            Movie = new Movie { Title = "Arrival " + Tag, LibraryId = Library.Id };
            OtherMovie = new Movie { Title = "Sicario " + Tag, LibraryId = Library.Id };
        }

        public StreamSession Play(DateTime lastPingAt, ClientDevice? device = null, Guid? extraId = null, DateTime? startedAt = null, bool paused = false, Movie? movie = null, double position = 600) => new()
        {
            MediaItemId = (movie ?? Movie).Id,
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
            CurrentPosition = position,
            IsPaused = paused
        };
    }

    private async Task<World> SeedAsync()
    {
        var world = new World();
        await using var seed = database.NewContext();
        seed.AddRange(world.Library, world.Account, world.Profile, world.Device, world.OtherDevice, world.Movie, world.OtherMovie);
        await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        return world;
    }

    private static async Task AddAsync(PostgresDatabase database, params StreamSession[] sessions)
    {
        await using var seed = database.NewContext();
        seed.AddRange(sessions);
        await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private StreamManager Manager(VoraDbContext db, PingsHeardAfterSilence? heardAfterSilence = null)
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
            _announcements,
            playbackWebhooks: _webhooks,
            heardAfterSilence: heardAfterSilence ?? _heardAfterSilence,
            clock: _clock);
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

    private async Task PingAsync(World world, Guid sessionId, double position, bool paused = false, PingsHeardAfterSilence? heardAfterSilence = null, int secondsLater = 0)
    {
        _clock.Step(secondsLater);
        await using var db = database.NewContext();
        await Manager(db, heardAfterSilence).PingSessionAsync(sessionId, world.Account.Id, position, Duration, paused);
    }

    private StreamCommandManager Commands(VoraDbContext db, IClientNotifier notifier) => new(new StreamRepository(db), notifier, _webhooks, _announcements);

    private async Task StartOnTheDeviceAsync(World world, StreamSession next)
    {
        await using (var db = database.NewContext())
        {
            await new StreamRepository(db).EndActiveSessionsForDeviceAsync(world.Device.Id);
        }
        await AddAsync(database, next);
    }

    private async Task SweepAsync()
    {
        await using var db = database.NewContext();
        await Manager(db).EndDeadSessionsAsync();
    }

    private async Task StopAsync(Guid sessionId)
    {
        await using var db = database.NewContext();
        await Manager(db).StopSessionAsync(sessionId);
    }

    [Fact]
    public async Task A_session_swept_at_its_last_ping_comes_back_on_its_next_ping_and_records_progress()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var backgrounded = world.Play(DateTime.UtcNow.AddMinutes(-12), paused: true);
        await AddAsync(database, backgrounded);
        await SeedStateAsync(world, 600, backgrounded.LastPingAt);

        await SweepAsync();
        (await ReadAsync(backgrounded.Id)).EndedAt.Should().NotBeNull();
        await _webhooks.Received(1).StoppedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(backgrounded.Id)));

        await PingAsync(world, backgrounded.Id, 1800, paused: true);

        var back = await ReadAsync(backgrounded.Id);
        back.EndedAt.Should().BeNull();
        back.CurrentPosition.Should().Be(1800);
        back.LastPingAt.Should().BeAfter(DateTime.UtcNow.AddMinutes(-1));
        back.TotalPausedDuration.Should().BeGreaterThan(11 * 60);
        var state = await StateAsync(world);
        state.Should().NotBeNull();
        state?.ResumePositionSeconds.Should().Be(1800);
        await _webhooks.Received(1).StartedAsync(backgrounded.Id, Arg.Any<DateTime?>());
        await _webhooks.Received(1).PauseChangedAsync(backgrounded.Id, true, Arg.Any<HeldPause?>(), Arg.Any<DateTime?>());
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
        await PingAsync(world, closed.Id, 1800);

        stopped.EndedAt.Should().NotBeNull();
        stopped.EndedAt.Should().NotBe(stopped.LastPingAt);
        var after = await ReadAsync(closed.Id);
        after.EndedAt.Should().Be(stopped.EndedAt);
        after.CurrentPosition.Should().Be(600);
        (await StateAsync(world)).Should().BeNull();
        await _webhooks.Received(1).StoppedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == closed.Id));
        await _webhooks.DidNotReceive().StartedAsync(Arg.Any<Guid>(), Arg.Any<DateTime?>());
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
        await PingAsync(world, swept.Id, 1800);

        var after = await ReadAsync(swept.Id);
        after.EndedAt.Should().NotBeNull();
        after.EndedAt.Should().BeAfter(after.LastPingAt);
        after.EndedAt.Should().BeBefore(after.LastPingAt.AddSeconds(1));
        await _webhooks.Received(1).StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
        await _webhooks.DidNotReceive().StartedAsync(Arg.Any<Guid>(), Arg.Any<DateTime?>());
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
        await StartOnTheDeviceAsync(world, world.Play(DateTime.UtcNow, startedAt: DateTime.UtcNow.AddMinutes(-1), movie: world.OtherMovie));

        await PingAsync(world, swept.Id, 1800);
        await PingAsync(world, elsewhere.Id, 1200);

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
        await PingAsync(world, trailer.Id, 30);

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
        var sealedOff = await ReadAsync(swept.Id);
        sealedOff.EndedAt.Should().BeAfter(sealedOff.LastPingAt);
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

    [Fact]
    public async Task A_playing_ping_that_brings_a_session_back_counts_the_silence_as_paused_not_watched()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var lastPing = DateTime.UtcNow.AddMinutes(-12);
        var backgrounded = world.Play(lastPing, startedAt: lastPing.AddMinutes(-20));
        await AddAsync(database, backgrounded);

        await SweepAsync();
        await PingAsync(world, backgrounded.Id, 1800);

        var back = await ReadAsync(backgrounded.Id);
        back.EndedAt.Should().BeNull();
        back.IsPaused.Should().BeFalse();
        back.TotalPausedDuration.Should().BeInRange(11.5 * 60, 13 * 60);
        WatchProgress.WatchedSeconds(back.StartedAt, back.LastPingAt, back.TotalPausedDuration).Should().BeInRange(19.5 * 60, 20.5 * 60);
        await _webhooks.Received(1).StartedAsync(backgrounded.Id, Arg.Any<DateTime?>());
        await _webhooks.DidNotReceiveWithAnyArgs().PauseChangedAsync(default, default);
    }

    [Fact]
    public async Task Pings_racing_to_bring_a_session_back_start_it_once_and_are_all_recorded()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var swept = world.Play(DateTime.UtcNow.AddMinutes(-12));
        await AddAsync(database, swept);
        await using (var seed = database.NewContext())
        {
            seed.UserMediaStates.Add(new UserMediaState { ProfileId = world.Profile.Id, MediaItemId = world.Movie.Id, ResumePositionSeconds = 600, LastPlayedAt = swept.LastPingAt });
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await SweepAsync();

        await Task.WhenAll(Enumerable.Range(0, 4).Select(i => Task.Run(() => PingAsync(world, swept.Id, 1800 + i), TestContext.Current.CancellationToken)));

        var back = await ReadAsync(swept.Id);
        back.EndedAt.Should().BeNull();
        back.CurrentPosition.Should().BeInRange(1800, 1803);
        await _webhooks.Received(1).StartedAsync(swept.Id, Arg.Any<DateTime?>());
        await _webhooks.DidNotReceiveWithAnyArgs().PauseChangedAsync(default, default);
    }

    [Fact]
    public async Task Only_one_revival_wins_and_the_loser_records_its_ping_against_what_the_winner_wrote()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var swept = world.Play(DateTime.UtcNow.AddMinutes(-12));
        await AddAsync(database, swept);
        await SweepAsync();

        await using var db = database.NewContext();
        var repository = new StreamRepository(db);
        var now = DateTime.UtcNow;
        var won = await repository.RecordPingAfterSilenceAsync(new StreamPing(swept.Id, 1800, true, now), null);
        var lost = await repository.RecordPingAfterSilenceAsync(new StreamPing(swept.Id, 1805, false, now.AddSeconds(5)), null);
        var recorded = await repository.RecordPingAsync(new StreamPing(swept.Id, 1805, false, now.AddSeconds(5)));

        won.Should().Be(AfterSilence.Revived);
        lost.Should().BeNull();
        recorded.Should().Be(new RecordedPing(WasPaused: true));
        var back = await ReadAsync(swept.Id);
        back.EndedAt.Should().BeNull();
        back.CurrentPosition.Should().Be(1805);
        back.IsPaused.Should().BeFalse();
    }

    [Fact]
    public async Task An_older_ping_that_lands_after_a_newer_one_changes_nothing_so_the_session_can_still_come_back()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var start = DateTime.UtcNow.AddMinutes(-20);
        var playing = world.Play(start);
        await AddAsync(database, playing);

        await using (var db = database.NewContext())
        {
            var repository = new StreamRepository(db);
            var newer = await repository.RecordPingAsync(new StreamPing(playing.Id, 700, false, start.AddMinutes(4)));
            var older = await repository.RecordPingAsync(new StreamPing(playing.Id, 650, true, start.AddMinutes(4).AddSeconds(-2)));
            await repository.UpdateUserMediaStateAsync(world.Profile.Id, world.Movie.Id, 700, Duration, start.AddMinutes(4), start.AddMinutes(4), heardLive: true, PingMovement.Played, start);

            newer.Should().Be(new RecordedPing(WasPaused: false));
            older.Should().Be(new RecordedPing(WasPaused: false, Outdated: true));
        }
        var after = await ReadAsync(playing.Id);
        after.LastPingAt.Should().BeCloseTo(start.AddMinutes(4), TimeSpan.FromMilliseconds(1));
        after.CurrentPosition.Should().Be(700);
        after.IsPaused.Should().BeFalse();
        after.TotalPausedDuration.Should().Be(0);

        await SweepAsync();
        await using (var db = database.NewContext())
        {
            (await new StreamRepository(db).RecordPingAfterSilenceAsync(new StreamPing(playing.Id, 650, true, start.AddMinutes(4).AddSeconds(-2)), null)).Should().BeNull();
        }
        await PingAsync(world, playing.Id, 1800);

        (await ReadAsync(playing.Id)).EndedAt.Should().BeNull();
        await _webhooks.Received(1).StartedAsync(playing.Id, Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task A_ping_counts_the_time_since_the_last_one_as_paused_only_when_it_says_paused()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var lastPing = DateTime.UtcNow.AddSeconds(-30);
        var playing = world.Play(lastPing);
        await AddAsync(database, playing);

        await using var db = database.NewContext();
        var repository = new StreamRepository(db);
        var first = await repository.RecordPingAsync(new StreamPing(playing.Id, 630, false, lastPing.AddSeconds(10)));
        var second = await repository.RecordPingAsync(new StreamPing(playing.Id, 630, true, lastPing.AddSeconds(30)));

        first.Should().Be(new RecordedPing(WasPaused: false));
        second.Should().Be(new RecordedPing(WasPaused: false));
        var after = await ReadAsync(playing.Id);
        after.TotalPausedDuration.Should().BeApproximately(20, 0.01);
        after.IsPaused.Should().BeTrue();
    }

    [Fact]
    public async Task An_admin_stop_ends_a_live_session_for_good_and_is_announced_once()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var live = world.Play(DateTime.UtcNow);
        await AddAsync(database, live);
        var notifier = Substitute.For<IClientNotifier>();

        bool first;
        bool second;
        await using (var db = database.NewContext())
        {
            first = await Commands(db, notifier).SendAsync(live.Id, StreamCommandManager.Stop, "Bed time");
        }
        await using (var db = database.NewContext())
        {
            second = await Commands(db, notifier).SendAsync(live.Id, StreamCommandManager.Stop, null);
        }
        var stopped = await ReadAsync(live.Id);
        await SweepAsync();
        await PingAsync(world, live.Id, 1800);
        await using (var db = database.NewContext())
        {
            await Manager(db).StopSessionAsync(live.Id);
        }

        first.Should().BeTrue();
        second.Should().BeFalse();
        stopped.EndedAt.Should().BeAfter(stopped.LastPingAt);
        var after = await ReadAsync(live.Id);
        after.EndedAt.Should().Be(stopped.EndedAt);
        after.CurrentPosition.Should().Be(600);
        await _webhooks.Received(1).StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
        await _webhooks.DidNotReceive().StartedAsync(Arg.Any<Guid>(), Arg.Any<DateTime?>());
        await notifier.Received(2).NotifyStreamCommandAsync(world.Account.Id, world.Profile.Id, Arg.Is<StreamCommandMessage>(m => m.SessionId == live.Id.ToString() && m.Command == StreamCommandManager.Stop));
    }

    private async Task SeedStateAsync(World world, double resumeAt, DateTime lastPlayedAt)
    {
        await using var seed = database.NewContext();
        seed.UserMediaStates.Add(new UserMediaState { ProfileId = world.Profile.Id, MediaItemId = world.Movie.Id, ResumePositionSeconds = resumeAt, LastPlayedAt = lastPlayedAt });
        await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_stale_device_stays_ended_over_a_title_finished_on_another_device_until_it_actually_plays_on()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), startedAt: DateTime.UtcNow.AddMinutes(-70), paused: true, position: 2400);
        await AddAsync(database, phone);
        await SeedStateAsync(world, 2400, phone.LastPingAt);
        await SweepAsync();
        var tv = world.Play(DateTime.UtcNow, world.OtherDevice, startedAt: DateTime.UtcNow.AddMinutes(-20), position: 2400);
        await AddAsync(database, tv);
        await PingAsync(world, tv.Id, 3500);
        await StopAsync(tv.Id);
        var finished = await StateAsync(world);
        _webhooks.ClearReceivedCalls();

        await PingAsync(world, phone.Id, 2400, paused: true, secondsLater: 10);
        await PingAsync(world, phone.Id, 2900, paused: true, secondsLater: 10);
        await PingAsync(world, phone.Id, 2400.5, secondsLater: 10);
        await PingAsync(world, phone.Id, 2410);

        var stale = await ReadAsync(phone.Id);
        stale.EndedAt.Should().Be(stale.LastPingAt);
        stale.CurrentPosition.Should().Be(2400);
        finished.Should().BeEquivalentTo(new { IsPlayed = true, ResumePositionSeconds = 0.0 });
        (await StateAsync(world)).Should().BeEquivalentTo(finished);
        await _webhooks.DidNotReceiveWithAnyArgs().StartedAsync(default);
        await _webhooks.DidNotReceiveWithAnyArgs().PauseChangedAsync(default, default);

        await PingAsync(world, phone.Id, 2420, secondsLater: 10);
        await PingAsync(world, phone.Id, 2430, secondsLater: 10);

        var playing = await ReadAsync(phone.Id);
        playing.EndedAt.Should().BeNull();
        playing.CurrentPosition.Should().Be(2430);
        (await StateAsync(world)).Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 2430.0 });
        await _webhooks.Received(1).StartedAsync(phone.Id, Arg.Any<DateTime?>());
        await _webhooks.DidNotReceive().StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
    }

    [Fact]
    public async Task A_stale_device_does_not_come_back_over_progress_written_after_it_went_quiet_by_a_stream_that_started_before()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), startedAt: DateTime.UtcNow.AddMinutes(-70), position: 2400);
        var tv = world.Play(DateTime.UtcNow, world.OtherDevice, startedAt: DateTime.UtcNow.AddMinutes(-45), position: 3000);
        await AddAsync(database, phone, tv);
        await SeedStateAsync(world, 2400, phone.LastPingAt);
        await SweepAsync();
        await PingAsync(world, tv.Id, 3100);

        await PingAsync(world, phone.Id, 2400);

        (await ReadAsync(phone.Id)).EndedAt.Should().NotBeNull();
        (await StateAsync(world))?.ResumePositionSeconds.Should().Be(3100);
        await _webhooks.DidNotReceive().StartedAsync(phone.Id, Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task A_stale_device_still_comes_back_when_nothing_was_watched_since_its_own_last_ping()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), startedAt: DateTime.UtcNow.AddMinutes(-70), paused: true, position: 2400);
        await AddAsync(database, phone, world.Play(DateTime.UtcNow, world.OtherDevice, movie: world.OtherMovie));
        await SeedStateAsync(world, 2400, phone.LastPingAt);
        await SweepAsync();

        await PingAsync(world, phone.Id, 2400, paused: true);

        (await ReadAsync(phone.Id)).EndedAt.Should().BeNull();
        var state = await StateAsync(world);
        state?.ResumePositionSeconds.Should().Be(2400);
        state?.LastPlayedAt.Should().BeAfter(phone.LastPingAt);
        await _webhooks.Received(1).StartedAsync(phone.Id, Arg.Any<DateTime?>());
    }

    private async Task ChangeByHandAsync(World world, string change, Guid mediaItemId)
    {
        await using var db = database.NewContext();
        var states = new UserMediaStateRepository(db);
        switch (change)
        {
            case "watched":
                await states.SetMediaPlayedStateAsync(mediaItemId, world.Profile.Id, true);
                break;
            case "unwatched":
                await states.SetMediaPlayedStateAsync(mediaItemId, world.Profile.Id, false);
                break;
            case "hidden":
                await states.HideFromContinueWatchingAsync(world.Profile.Id, mediaItemId);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(change), change, null);
        }
    }

    [Theory]
    [InlineData("watched", true)]
    [InlineData("watched", false)]
    [InlineData("unwatched", true)]
    [InlineData("unwatched", false)]
    [InlineData("hidden", true)]
    [InlineData("hidden", false)]
    public async Task A_quiet_device_that_comes_back_paused_keeps_a_state_changed_by_hand_after_its_last_ping_until_it_plays_on(string change, bool swept)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), startedAt: DateTime.UtcNow.AddMinutes(-70), paused: true, position: 2400);
        await AddAsync(database, phone);
        await SeedStateAsync(world, 2400, phone.LastPingAt);
        if (swept) await SweepAsync();
        await ChangeByHandAsync(world, change, world.Movie.Id);
        var changed = await StateAsync(world);
        _webhooks.ClearReceivedCalls();

        await PingAsync(world, phone.Id, 2400, paused: true);
        await PingAsync(world, phone.Id, 2400, paused: true);

        var heard = await ReadAsync(phone.Id);
        heard.EndedAt.Should().BeNull();
        heard.LastPingAt.Should().BeAfter(phone.LastPingAt);
        var state = await StateAsync(world);
        state.Should().BeEquivalentTo(changed);
        state?.StateChangedAt.Should().BeAfter(phone.LastPingAt);
        await _webhooks.DidNotReceive().StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
        await _webhooks.Received(swept ? 1 : 0).StartedAsync(phone.Id, Arg.Any<DateTime?>());

        await PingAsync(world, phone.Id, 2410);

        (await StateAsync(world)).Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 2410.0, IsHiddenFromContinueWatching = false, StateChangedAt = changed?.StateChangedAt });
    }

    [Theory]
    [InlineData("watched", true)]
    [InlineData("watched", false)]
    [InlineData("unwatched", true)]
    [InlineData("unwatched", false)]
    [InlineData("hidden", true)]
    [InlineData("hidden", false)]
    public async Task A_phone_locked_for_more_than_five_minutes_saves_its_playback_after_the_title_is_changed_by_hand_on_the_tv(string change, bool swept)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-8), startedAt: DateTime.UtcNow.AddMinutes(-50), position: 2400);
        await AddAsync(database, phone);
        await SeedStateAsync(world, 2400, phone.LastPingAt);
        if (swept) await SweepAsync();
        await ChangeByHandAsync(world, change, world.Movie.Id);
        var changed = await StateAsync(world);
        _webhooks.ClearReceivedCalls();

        await PingAsync(world, phone.Id, 2410);

        (await StateAsync(world)).Should().BeEquivalentTo(changed);

        await PingAsync(world, phone.Id, 2420);
        await PingAsync(world, phone.Id, 2430);

        var playing = await ReadAsync(phone.Id);
        playing.EndedAt.Should().BeNull();
        playing.CurrentPosition.Should().Be(2430);
        var state = await StateAsync(world);
        state.Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 2430.0, IsHiddenFromContinueWatching = false, StateChangedAt = changed?.StateChangedAt });
        state?.LastPlayedAt.Should().BeAfter(changed?.StateChangedAt ?? DateTime.MaxValue);
        await _webhooks.Received(swept ? 1 : 0).StartedAsync(phone.Id, Arg.Any<DateTime?>());
        await _webhooks.DidNotReceive().StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
    }

    [Fact]
    public async Task A_swept_episode_that_comes_back_paused_keeps_its_season_marked_watched_by_hand()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var shows = new MediaLibrary { Name = "Shows " + world.Tag, Type = LibraryType.TvShow, FolderPaths = ["/shows"] };
        var show = new TvShow { Title = "Severance " + world.Tag, LibraryId = shows.Id };
        var season = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = shows.Id };
        var episode = new Episode { Title = "Good News About Hell", EpisodeNumber = 1, SeasonId = season.Id, LibraryId = shows.Id };
        var later = new Episode { Title = "Half Loop", EpisodeNumber = 2, SeasonId = season.Id, LibraryId = shows.Id };
        await using (var seed = database.NewContext())
        {
            seed.AddRange(shows, show, season, episode, later);
            seed.UserMediaStates.Add(new UserMediaState { ProfileId = world.Profile.Id, MediaItemId = episode.Id, ResumePositionSeconds = 1500, LastPlayedAt = DateTime.UtcNow.AddMinutes(-30) });
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), paused: true, position: 1500);
        phone.MediaItemId = episode.Id;
        await AddAsync(database, phone);
        await SweepAsync();
        await ChangeByHandAsync(world, "watched", season.Id);
        _webhooks.ClearReceivedCalls();

        await PingAsync(world, phone.Id, 1500, paused: true);
        await PingAsync(world, phone.Id, 1500, paused: true);

        (await ReadAsync(phone.Id)).EndedAt.Should().BeNull();
        await using var db = database.NewContext();
        var states = await db.UserMediaStates.AsNoTracking().Where(s => s.ProfileId == world.Profile.Id && s.MediaItem is Episode).ToListAsync(TestContext.Current.CancellationToken);
        states.Should().HaveCount(2).And.OnlyContain(s => s.IsPlayed && s.ResumePositionSeconds == 0 && s.StateChangedAt > phone.LastPingAt);
        await _webhooks.Received(1).StartedAsync(phone.Id, Arg.Any<DateTime?>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_quiet_device_still_goes_on_when_the_state_was_last_changed_by_hand_before_its_last_ping(bool swept)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), startedAt: DateTime.UtcNow.AddMinutes(-70), paused: true, position: 2400);
        await AddAsync(database, phone);
        await using (var seed = database.NewContext())
        {
            seed.UserMediaStates.Add(new UserMediaState { ProfileId = world.Profile.Id, MediaItemId = world.Movie.Id, ResumePositionSeconds = 2400, LastPlayedAt = phone.LastPingAt, StateChangedAt = phone.StartedAt.AddMinutes(-5) });
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        if (swept) await SweepAsync();

        await PingAsync(world, phone.Id, 2410);

        var back = await ReadAsync(phone.Id);
        back.EndedAt.Should().BeNull();
        back.CurrentPosition.Should().Be(2410);
        (await StateAsync(world))?.ResumePositionSeconds.Should().Be(2410);
        await _webhooks.Received(swept ? 1 : 0).StartedAsync(phone.Id, Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task A_swept_session_silent_for_longer_than_its_stream_addresses_last_never_comes_back()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var forgotten = world.Play(DateTime.UtcNow - StreamManager.SweptSessionsComeBackWithin - TimeSpan.FromMinutes(1));
        var recent = world.Play(DateTime.UtcNow - StreamManager.SweptSessionsComeBackWithin + TimeSpan.FromMinutes(5), world.OtherDevice, movie: world.OtherMovie);
        await AddAsync(database, forgotten, recent);
        await SweepAsync();

        await PingAsync(world, forgotten.Id, 1800);
        await PingAsync(world, recent.Id, 1800);

        (await ReadAsync(forgotten.Id)).EndedAt.Should().NotBeNull();
        (await StateAsync(world)).Should().BeNull();
        (await ReadAsync(recent.Id)).EndedAt.Should().BeNull();
        await _webhooks.DidNotReceive().StartedAsync(forgotten.Id, Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task A_new_play_on_the_device_seals_its_swept_session_before_a_late_ping_can_bring_it_back()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var swept = world.Play(DateTime.UtcNow.AddMinutes(-12));
        await AddAsync(database, swept);
        await SweepAsync();

        List<Guid> announced;
        await using (var db = database.NewContext())
        {
            announced = await new StreamRepository(db).EndActiveSessionsForDeviceAsync(world.Device.Id);
        }
        await PingAsync(world, swept.Id, 1800);

        announced.Should().BeEmpty();
        var after = await ReadAsync(swept.Id);
        after.EndedAt.Should().BeAfter(after.LastPingAt);
        after.CurrentPosition.Should().Be(600);
        (await StateAsync(world)).Should().BeNull();
        await _webhooks.DidNotReceive().StartedAsync(swept.Id, Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task A_trailer_played_on_the_device_after_a_swept_session_keeps_it_from_coming_back()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var swept = world.Play(DateTime.UtcNow.AddMinutes(-12));
        await AddAsync(database, swept);
        await SweepAsync();
        await StartOnTheDeviceAsync(world, world.Play(DateTime.UtcNow, extraId: Guid.NewGuid(), startedAt: DateTime.UtcNow.AddMinutes(-1)));

        await PingAsync(world, swept.Id, 1800);

        (await ReadAsync(swept.Id)).EndedAt.Should().NotBeNull();
        (await StateAsync(world)).Should().BeNull();
        await _webhooks.DidNotReceive().StartedAsync(swept.Id, Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task A_trailer_preview_on_the_device_after_a_swept_session_leaves_it_free_to_come_back()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var swept = world.Play(DateTime.UtcNow.AddMinutes(-12));
        await AddAsync(database, swept);
        await SweepAsync();
        await AddAsync(database, world.Play(DateTime.UtcNow, extraId: Guid.NewGuid(), startedAt: DateTime.UtcNow.AddMinutes(-1)));

        await PingAsync(world, swept.Id, 1800);

        (await ReadAsync(swept.Id)).EndedAt.Should().BeNull();
        (await StateAsync(world))?.ResumePositionSeconds.Should().Be(1800);
        await _webhooks.Received(1).StartedAsync(swept.Id, Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task After_the_server_clock_steps_back_an_hour_pings_are_still_recorded()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var playing = world.Play(DateTime.UtcNow.AddHours(1));
        await AddAsync(database, playing);

        await PingAsync(world, playing.Id, 1800, paused: true);
        await PingAsync(world, playing.Id, 1810);

        var after = await ReadAsync(playing.Id);
        after.EndedAt.Should().BeNull();
        after.CurrentPosition.Should().Be(1810);
        after.IsPaused.Should().BeFalse();
        after.LastPingAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        after.TotalPausedDuration.Should().BeLessThan(60);
        (await StateAsync(world))?.ResumePositionSeconds.Should().Be(1810);
    }

    [Fact]
    public async Task A_ping_two_seconds_older_than_the_last_one_written_is_ignored()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var lastPing = DateTime.UtcNow;
        var playing = world.Play(lastPing);
        await AddAsync(database, playing);

        await using (var db = database.NewContext())
        {
            (await new StreamRepository(db).RecordPingAsync(new StreamPing(playing.Id, 590, true, lastPing.AddSeconds(-2))))
                .Should().Be(new RecordedPing(WasPaused: false, Outdated: true));
        }

        var after = await ReadAsync(playing.Id);
        after.CurrentPosition.Should().Be(600);
        after.IsPaused.Should().BeFalse();
        after.LastPingAt.Should().BeCloseTo(lastPing, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task A_session_last_pinged_before_the_clock_stepped_back_is_brought_to_now_by_the_sweep_and_plays_on_silently()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var stranded = world.Play(DateTime.UtcNow.AddHours(1));
        await AddAsync(database, stranded);

        List<NowPlayingSessionDto> nowPlaying;
        await using (var db = database.NewContext())
        {
            nowPlaying = await Manager(db).GetNowPlayingSessionsAsync();
        }

        nowPlaying.Should().Contain(s => s.SessionId == stranded.Id);
        var clamped = await ReadAsync(stranded.Id);
        clamped.EndedAt.Should().BeNull();
        clamped.LastPingAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));

        await PingAsync(world, stranded.Id, 1800);

        var after = await ReadAsync(stranded.Id);
        after.EndedAt.Should().BeNull();
        after.CurrentPosition.Should().Be(1800);
        after.TotalPausedDuration.Should().BeLessThan(60);
        await _webhooks.DidNotReceive().StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
        await _webhooks.DidNotReceiveWithAnyArgs().StartedAsync(default);
    }

    [Fact]
    public async Task A_stranded_session_whose_player_has_gone_is_swept_after_the_usual_silence_with_a_sane_end()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var stranded = world.Play(DateTime.UtcNow.AddHours(1));
        await AddAsync(database, stranded);

        await SweepAsync();
        var lastHeard = (await ReadAsync(stranded.Id)).LastPingAt - StreamManager.QuietSessionsEndAfter - TimeSpan.FromMinutes(1);
        await using (var db = database.NewContext())
        {
            await db.StreamSessions.Where(s => s.Id == stranded.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.LastPingAt, lastHeard), TestContext.Current.CancellationToken);
        }
        await SweepAsync();

        var swept = await ReadAsync(stranded.Id);
        swept.EndedAt.Should().Be(swept.LastPingAt);
        swept.EndedAt.Should().BeCloseTo(lastHeard, TimeSpan.FromMilliseconds(1));
        await _webhooks.Received(1).StoppedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(stranded.Id)));
    }

    [Theory]
    [InlineData(10, false)]
    [InlineData(120, true)]
    public async Task An_open_session_pinged_further_ahead_of_the_clock_than_pings_cross_is_brought_to_now_by_the_sweep(int aheadSeconds, bool broughtToNow)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var stranded = world.Play(DateTime.UtcNow.AddSeconds(aheadSeconds));
        await AddAsync(database, stranded);

        await SweepAsync();

        var after = await ReadAsync(stranded.Id);
        after.EndedAt.Should().BeNull();
        if (broughtToNow) after.LastPingAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(30));
        else after.LastPingAt.Should().BeCloseTo(stranded.LastPingAt, TimeSpan.FromMilliseconds(1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_swept_session_last_pinged_before_the_clock_stepped_back_is_brought_to_now_so_later_plays_keep_it_ended(bool playedSince)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddHours(1), paused: true, position: 2400);
        phone.EndedAt = phone.LastPingAt;
        await AddAsync(database, phone);
        await SeedStateAsync(world, 2400, phone.LastPingAt);

        await SweepAsync();

        var clamped = await ReadAsync(phone.Id);
        clamped.EndedAt.Should().Be(clamped.LastPingAt);
        clamped.LastPingAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        (await StateAsync(world))?.LastPlayedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        var passed = TimeSpan.FromMinutes(2);
        await using (var db = database.NewContext())
        {
            await db.StreamSessions.Where(s => s.Id == phone.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.LastPingAt, s => s.LastPingAt - passed).SetProperty(s => s.EndedAt, s => s.EndedAt - passed), TestContext.Current.CancellationToken);
            await db.UserMediaStates.Where(s => s.ProfileId == world.Profile.Id && s.MediaItemId == world.Movie.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.LastPlayedAt, s => s.LastPlayedAt - passed), TestContext.Current.CancellationToken);
        }
        if (playedSince)
        {
            var tv = world.Play(DateTime.UtcNow, world.OtherDevice, startedAt: DateTime.UtcNow.AddMinutes(-1), position: 3000);
            await AddAsync(database, tv);
            await PingAsync(world, tv.Id, 3100);
        }
        _webhooks.ClearReceivedCalls();

        await PingAsync(world, phone.Id, 2400, paused: true);

        var after = await ReadAsync(phone.Id);
        if (playedSince)
        {
            after.EndedAt.Should().Be(after.LastPingAt);
            (await StateAsync(world))?.ResumePositionSeconds.Should().Be(3100);
        }
        else
        {
            after.EndedAt.Should().BeNull();
            after.LastPingAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
            (await StateAsync(world)).Should().BeEquivalentTo(new { ResumePositionSeconds = 2400.0 });
            (await StateAsync(world))?.LastPlayedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(30));
        }
        await _webhooks.Received(playedSince ? 0 : 1).StartedAsync(phone.Id, Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task A_quiet_device_is_ended_over_a_title_finished_on_another_device_even_when_no_sweep_ran_and_comes_back_once_it_plays_on()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), startedAt: DateTime.UtcNow.AddMinutes(-70), paused: true, position: 2400);
        await AddAsync(database, phone);
        await SeedStateAsync(world, 2400, phone.LastPingAt);
        var tv = world.Play(DateTime.UtcNow, world.OtherDevice, startedAt: DateTime.UtcNow.AddMinutes(-20), position: 2400);
        await AddAsync(database, tv);
        await PingAsync(world, tv.Id, 3500);
        await StopAsync(tv.Id);
        _webhooks.ClearReceivedCalls();

        await PingAsync(world, phone.Id, 2400, paused: true, secondsLater: 10);
        await PingAsync(world, phone.Id, 2400, secondsLater: 10);

        var ended = await ReadAsync(phone.Id);
        ended.EndedAt.Should().Be(ended.LastPingAt);
        ended.CurrentPosition.Should().Be(2400);
        var state = await StateAsync(world);
        state?.IsPlayed.Should().BeTrue();
        state?.ResumePositionSeconds.Should().Be(0);
        await _webhooks.Received(1).StoppedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == phone.Id));
        await _webhooks.DidNotReceiveWithAnyArgs().StartedAsync(default);
        await _webhooks.DidNotReceiveWithAnyArgs().PauseChangedAsync(default, default);

        await PingAsync(world, phone.Id, 2410, secondsLater: 10);

        (await ReadAsync(phone.Id)).EndedAt.Should().BeNull();
        (await StateAsync(world)).Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 2410.0 });
        Received.InOrder(() =>
        {
            _webhooks.StoppedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == phone.Id));
            _webhooks.StartedAsync(phone.Id, Arg.Any<DateTime?>());
        });
        await _webhooks.Received(1).StartedAsync(phone.Id, Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task A_quiet_device_with_nothing_played_since_records_its_ping_with_the_silence_counted_as_paused()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), startedAt: DateTime.UtcNow.AddMinutes(-70), paused: true, position: 2400);
        await AddAsync(database, phone, world.Play(DateTime.UtcNow, world.OtherDevice, movie: world.OtherMovie));
        await SeedStateAsync(world, 2400, phone.LastPingAt);

        await PingAsync(world, phone.Id, 2410);

        var back = await ReadAsync(phone.Id);
        back.EndedAt.Should().BeNull();
        back.CurrentPosition.Should().Be(2410);
        back.IsPaused.Should().BeFalse();
        back.TotalPausedDuration.Should().BeInRange(29.5 * 60, 31 * 60);
        (await StateAsync(world))?.ResumePositionSeconds.Should().Be(2410);
        await _webhooks.Received(1).PauseChangedAsync(phone.Id, Arg.Is(false), Arg.Any<HeldPause?>(), Arg.Any<DateTime?>());
        await _webhooks.DidNotReceive().StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
        await _webhooks.DidNotReceiveWithAnyArgs().StartedAsync(default);
    }

    [Fact]
    public async Task A_device_quiet_for_longer_than_its_stream_addresses_last_is_ended_on_its_next_ping()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var forgotten = world.Play(DateTime.UtcNow - StreamManager.SweptSessionsComeBackWithin - TimeSpan.FromMinutes(1));
        await AddAsync(database, forgotten);

        await PingAsync(world, forgotten.Id, 1800);
        await PingAsync(world, forgotten.Id, 1810);

        var ended = await ReadAsync(forgotten.Id);
        ended.EndedAt.Should().Be(ended.LastPingAt);
        ended.CurrentPosition.Should().Be(600);
        (await StateAsync(world)).Should().BeNull();
        await _webhooks.Received(1).StoppedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == forgotten.Id));
    }

    [Fact]
    public async Task A_new_play_leaves_swept_sessions_too_old_to_come_back_as_they_were()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var old = world.Play(DateTime.UtcNow - StreamManager.SweptSessionsComeBackWithin - TimeSpan.FromMinutes(30));
        var recent = world.Play(DateTime.UtcNow.AddMinutes(-12), movie: world.OtherMovie);
        await AddAsync(database, old, recent);
        await SweepAsync();

        await using (var db = database.NewContext())
        {
            (await new StreamRepository(db).EndActiveSessionsForDeviceAsync(world.Device.Id)).Should().BeEmpty();
        }

        var untouched = await ReadAsync(old.Id);
        untouched.EndedAt.Should().Be(untouched.LastPingAt);
        var sealedOff = await ReadAsync(recent.Id);
        sealedOff.EndedAt.Should().BeAfter(sealedOff.LastPingAt);
    }

    private async Task ShiftBackAsync(World world, Guid sessionId, TimeSpan by)
    {
        await using var db = database.NewContext();
        await db.StreamSessions.Where(s => s.Id == sessionId)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.LastPingAt, s => s.LastPingAt - by), TestContext.Current.CancellationToken);
        await db.UserMediaStates.Where(s => s.ProfileId == world.Profile.Id && s.MediaItemId == world.Movie.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.LastPlayedAt, s => s.LastPlayedAt - by), TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_session_brought_to_now_after_a_clock_step_that_then_goes_quiet_comes_back_on_its_next_ping(bool sweptWhileQuiet)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var stranded = world.Play(DateTime.UtcNow.AddHours(1), paused: true);
        await AddAsync(database, stranded);
        await SeedStateAsync(world, 600, stranded.LastPingAt);

        await SweepAsync();
        (await StateAsync(world))?.LastPlayedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        await ShiftBackAsync(world, stranded.Id, StreamManager.QuietSessionsEndAfter + TimeSpan.FromMinutes(1));
        if (sweptWhileQuiet) await SweepAsync();

        await PingAsync(world, stranded.Id, 1800);

        var back = await ReadAsync(stranded.Id);
        back.EndedAt.Should().BeNull();
        back.CurrentPosition.Should().Be(1800);
        (await StateAsync(world))?.ResumePositionSeconds.Should().Be(1800);
        await _webhooks.Received(sweptWhileQuiet ? 1 : 0).StartedAsync(stranded.Id, Arg.Any<DateTime?>());
    }

    [Theory]
    [InlineData(200, true)]
    [InlineData(2000, false)]
    public async Task Progress_stamped_a_moment_after_the_last_ping_by_the_version_before_this_one_does_not_keep_a_quiet_session_from_going_on(int stampedAfterMs, bool goesOn)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), startedAt: DateTime.UtcNow.AddMinutes(-70), paused: true, position: 2400);
        await AddAsync(database, phone);
        await SeedStateAsync(world, 2400, phone.LastPingAt.AddMilliseconds(stampedAfterMs));

        await PingAsync(world, phone.Id, 2400);

        var after = await ReadAsync(phone.Id);
        if (goesOn)
        {
            after.EndedAt.Should().BeNull();
            after.LastPingAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        }
        else
        {
            after.EndedAt.Should().Be(after.LastPingAt);
            after.LastPingAt.Should().BeCloseTo(phone.LastPingAt, TimeSpan.FromMilliseconds(1));
        }
        await _webhooks.Received(goesOn ? 0 : 1).StoppedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(phone.Id)));
    }

    [Fact]
    public async Task A_trailer_quiet_for_longer_than_the_sweep_waits_that_no_sweep_ended_still_records_its_ping()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var trailer = world.Play(DateTime.UtcNow - StreamManager.QuietSessionsEndAfter - TimeSpan.FromMinutes(5), extraId: Guid.NewGuid(), position: 30);
        await AddAsync(database, trailer);

        await PingAsync(world, trailer.Id, 45);

        var after = await ReadAsync(trailer.Id);
        after.EndedAt.Should().BeNull();
        after.CurrentPosition.Should().Be(45);
        after.LastPingAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        (await StateAsync(world)).Should().BeNull();
        await _webhooks.DidNotReceive().StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
        await _webhooks.DidNotReceiveWithAnyArgs().StartedAsync(default);
    }

    private async Task PingWhileTheRowIsLockedAsync(World world, Guid sessionId, double position, Func<StreamRepository, Task> lockingWrite)
    {
        await using var db = database.NewContext();
        await using var transaction = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await lockingWrite(new StreamRepository(db));

        var ping = PingAsync(world, sessionId, position);
        await WaitForAPingWaitingOnTheRowAsync();
        ping.IsCompleted.Should().BeFalse();
        await transaction.CommitAsync(TestContext.Current.CancellationToken);
        await ping.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }

    private async Task WaitForAPingWaitingOnTheRowAsync()
    {
        await using var probe = database.NewContext();
        for (var i = 0; i < 1500; i++)
        {
            var waiting = await probe.Database
                .SqlQuery<int>($@"SELECT count(*)::int AS ""Value"" FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid() AND wait_event_type = 'Lock' AND query LIKE '%WITH quiet AS%'")
                .ToListAsync(TestContext.Current.CancellationToken);
            if (waiting is [> 0]) return;
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
        throw new TimeoutException("The ping never waited for the row.");
    }

    [Fact]
    public async Task A_ping_to_a_quiet_session_that_waits_for_a_ping_writing_it_is_recorded_after_it_as_an_ordinary_one()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var quiet = world.Play(DateTime.UtcNow.AddMinutes(-12));
        await AddAsync(database, quiet);

        AfterSilence? first = null;
        await PingWhileTheRowIsLockedAsync(world, quiet.Id, 1800, async repository =>
            first = await repository.RecordPingAfterSilenceAsync(new StreamPing(quiet.Id, 1700, false, DateTime.UtcNow), null));

        first.Should().Be(AfterSilence.WasPlaying);
        var after = await ReadAsync(quiet.Id);
        after.EndedAt.Should().BeNull();
        after.CurrentPosition.Should().Be(1800);
        after.TotalPausedDuration.Should().BeInRange(11.5 * 60, 13 * 60);
        await _webhooks.DidNotReceive().StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
        await _webhooks.DidNotReceiveWithAnyArgs().StartedAsync(default);
    }

    [Fact]
    public async Task A_ping_to_a_quiet_session_that_waits_for_the_sweep_ending_it_brings_it_back_once_the_sweep_is_done()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var quiet = world.Play(DateTime.UtcNow.AddMinutes(-12));
        await AddAsync(database, quiet);

        List<Guid> ended = [];
        await PingWhileTheRowIsLockedAsync(world, quiet.Id, 1800, async repository => ended = await repository.EndDeadSessionsAsync());

        ended.Should().Contain(quiet.Id);
        var back = await ReadAsync(quiet.Id);
        back.EndedAt.Should().BeNull();
        back.CurrentPosition.Should().Be(1800);
        back.TotalPausedDuration.Should().BeInRange(11.5 * 60, 13 * 60);
        await _webhooks.Received(1).StartedAsync(quiet.Id, Arg.Any<DateTime?>());
        await _webhooks.DidNotReceive().StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
    }

    private UserMediaStateManager States(VoraDbContext db) => new(
        new UserMediaStateRepository(db),
        Substitute.For<IClientNotifier>(),
        Substitute.For<ITaskQueueManager>(),
        Substitute.For<IWatchlistManager>(),
        _announcements,
        Substitute.For<Vora.Application.Media.Related.IRelatedTitlesManager>(),
        _webhooks);

    private async Task SeedStatesAsync(params UserMediaState[] states)
    {
        await using var seed = database.NewContext();
        seed.UserMediaStates.AddRange(states);
        await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private async Task<(TvShow Show, Episode Episode)> SeedShowAsync(World world)
    {
        var shows = new MediaLibrary { Name = "Shows " + world.Tag, Type = LibraryType.TvShow, FolderPaths = ["/shows"] };
        var show = new TvShow { Title = "Severance " + world.Tag, LibraryId = shows.Id };
        var season = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = shows.Id };
        var episode = new Episode { Title = "Good News About Hell", EpisodeNumber = 1, SeasonId = season.Id, LibraryId = shows.Id };
        await using var seed = database.NewContext();
        seed.AddRange(shows, show, season, episode);
        await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        return (show, episode);
    }

    [Fact]
    public async Task Clearing_a_profiles_watch_history_ends_every_stream_that_could_bring_it_back_and_announces_the_quiet_ones_stopped()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), paused: true, position: 2400);
        await AddAsync(database, phone);
        await SweepAsync();
        var tablet = world.Play(DateTime.UtcNow.AddMinutes(-10), world.OtherDevice, paused: true, movie: world.OtherMovie, position: 1200);
        await AddAsync(database, tablet);
        await SeedStatesAsync(
            new UserMediaState { ProfileId = world.Profile.Id, MediaItemId = world.Movie.Id, ResumePositionSeconds = 2400, LastPlayedAt = phone.LastPingAt },
            new UserMediaState { ProfileId = world.Profile.Id, MediaItemId = world.OtherMovie.Id, ResumePositionSeconds = 1200, LastPlayedAt = tablet.LastPingAt });
        _webhooks.ClearReceivedCalls();

        await using (var db = database.NewContext())
        {
            await States(db).ClearViewingHistoryAsync(world.Profile.Id, new ClearViewingHistoryRequest { WatchHistory = true });
        }
        await PingAsync(world, phone.Id, 2400, paused: true);
        await PingAsync(world, tablet.Id, 1210);

        var sealedPhone = await ReadAsync(phone.Id);
        sealedPhone.EndedAt.Should().BeAfter(sealedPhone.LastPingAt);
        sealedPhone.CurrentPosition.Should().Be(2400);
        var endedTablet = await ReadAsync(tablet.Id);
        endedTablet.EndedAt.Should().BeAfter(endedTablet.LastPingAt);
        endedTablet.CurrentPosition.Should().Be(1200);
        await using var after = database.NewContext();
        (await after.UserMediaStates.CountAsync(s => s.ProfileId == world.Profile.Id, cancellationToken)).Should().Be(0);
        await _webhooks.Received(1).StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
        await _webhooks.Received(1).StoppedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(tablet.Id)));
        await _webhooks.DidNotReceiveWithAnyArgs().StartedAsync(default);
    }

    [Fact]
    public async Task Undoing_a_plex_import_ends_the_streams_of_the_titles_it_cleared_and_leaves_the_others_free_to_come_back()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), paused: true, position: 2400);
        var tv = world.Play(DateTime.UtcNow.AddMinutes(-30), world.OtherDevice, paused: true, movie: world.OtherMovie, position: 1200);
        await AddAsync(database, phone, tv);
        await SeedStatesAsync(
            new UserMediaState { ProfileId = world.Profile.Id, MediaItemId = world.Movie.Id, IsPlayed = true, LastPlayedAt = new DateTime(2019, 4, 4, 18, 43, 45, DateTimeKind.Utc) },
            new UserMediaState { ProfileId = world.Profile.Id, MediaItemId = world.OtherMovie.Id, IsPlayed = true, LastPlayedAt = new DateTime(2019, 4, 5, 20, 1, 7, DateTimeKind.Utc) });
        await SweepAsync();
        var tablet = new ClientDevice { DeviceId = "tablet-" + world.Tag, ClientName = "Vora Android", DeviceName = "Pixel Tablet" };
        var quiet = world.Play(DateTime.UtcNow.AddMinutes(-10), tablet, paused: true, position: 2400);
        await using (var seed = database.NewContext())
        {
            seed.ClientDevices.Add(tablet);
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await AddAsync(database, quiet);
        _webhooks.ClearReceivedCalls();

        ImportedWatchStatesCleared cleared;
        await using (var db = database.NewContext())
        {
            cleared = await new LibraryMigrationRepository(db).ClearImportedWatchStatesAsync(world.Profile.Id, [world.Movie.Id]);
        }
        await PingAsync(world, phone.Id, 2400, paused: true);
        await PingAsync(world, quiet.Id, 2410);
        await PingAsync(world, tv.Id, 1200, paused: true);

        cleared.Cleared.Should().Be(1);
        cleared.EndedSessionIds.Should().Equal(quiet.Id);
        var sealedPhone = await ReadAsync(phone.Id);
        sealedPhone.EndedAt.Should().BeAfter(sealedPhone.LastPingAt);
        var endedTablet = await ReadAsync(quiet.Id);
        endedTablet.EndedAt.Should().BeAfter(endedTablet.LastPingAt);
        endedTablet.CurrentPosition.Should().Be(2400);
        (await StateAsync(world)).Should().BeNull();
        (await ReadAsync(tv.Id)).EndedAt.Should().BeNull();
        await _webhooks.Received(1).StartedAsync(tv.Id, Arg.Any<DateTime?>());
        await _webhooks.DidNotReceive().StartedAsync(phone.Id, Arg.Any<DateTime?>());
        await _webhooks.DidNotReceive().StartedAsync(quiet.Id, Arg.Any<DateTime?>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_quiet_episode_that_comes_back_after_its_show_is_hidden_from_continue_watching_leaves_the_show_hidden(bool swept)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await SeedAsync();
        var (show, episode) = await SeedShowAsync(world);
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), paused: true, position: 1500);
        phone.MediaItemId = episode.Id;
        await AddAsync(database, phone);
        await SeedStatesAsync(new UserMediaState { ProfileId = world.Profile.Id, MediaItemId = episode.Id, ResumePositionSeconds = 1500, LastPlayedAt = phone.LastPingAt });
        if (swept) await SweepAsync();
        await ChangeByHandAsync(world, "hidden", show.Id);
        _webhooks.ClearReceivedCalls();

        await PingAsync(world, phone.Id, 1500, paused: true);
        await PingAsync(world, phone.Id, 1510);

        var back = await ReadAsync(phone.Id);
        back.EndedAt.Should().BeNull();
        back.CurrentPosition.Should().Be(1510);
        await using var db = database.NewContext();
        (await db.UserMediaStates.AsNoTracking().SingleAsync(s => s.ProfileId == world.Profile.Id && s.MediaItemId == episode.Id, cancellationToken)).ResumePositionSeconds.Should().Be(1510);
        (await db.UserMediaStates.AsNoTracking().SingleAsync(s => s.ProfileId == world.Profile.Id && s.MediaItemId == show.Id, cancellationToken)).IsHiddenFromContinueWatching.Should().BeTrue();
        await using (var reads = database.NewContext())
        {
            (await new UserMediaStateRepository(reads).GetContinueWatchingAsync(world.Profile.Id, MediaAccessFilter.Everything, 20)).Should().NotContain(c => c.Id == episode.Id || c.Id == show.Id);
        }
        await _webhooks.DidNotReceive().StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
        await _webhooks.Received(swept ? 1 : 0).StartedAsync(phone.Id, Arg.Any<DateTime?>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_change_by_hand_half_a_second_after_the_last_ping_is_kept_by_the_ping_that_comes_back_and_then_played_over(bool swept)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), startedAt: DateTime.UtcNow.AddMinutes(-70), paused: true, position: 2400);
        await AddAsync(database, phone);
        await SeedStatesAsync(new UserMediaState { ProfileId = world.Profile.Id, MediaItemId = world.Movie.Id, IsPlayed = true, LastPlayedAt = phone.LastPingAt, StateChangedAt = phone.LastPingAt.AddMilliseconds(500) });
        if (swept) await SweepAsync();
        _webhooks.ClearReceivedCalls();

        await PingAsync(world, phone.Id, 2410);

        var back = await ReadAsync(phone.Id);
        back.EndedAt.Should().BeNull();
        back.CurrentPosition.Should().Be(2410);
        (await StateAsync(world)).Should().BeEquivalentTo(new { IsPlayed = true, ResumePositionSeconds = 0.0 });
        await _webhooks.DidNotReceive().StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
        await _webhooks.Received(swept ? 1 : 0).StartedAsync(phone.Id, Arg.Any<DateTime?>());

        await PingAsync(world, phone.Id, 2420);

        (await StateAsync(world)).Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 2420.0 });
    }

    [Fact]
    public async Task A_mark_made_while_a_stream_comes_back_is_kept_by_the_progress_its_returning_ping_writes()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), startedAt: DateTime.UtcNow.AddMinutes(-70), paused: true, position: 2400);
        await AddAsync(database, phone);
        await SeedStateAsync(world, 2400, phone.LastPingAt);
        await SweepAsync();
        var ping = new StreamPing(phone.Id, 2410, false, DateTime.UtcNow);

        await using (var db = database.NewContext())
        {
            (await new StreamRepository(db).RecordPingAfterSilenceAsync(ping, null)).Should().Be(AfterSilence.Revived);
        }
        await ChangeByHandAsync(world, "watched", world.Movie.Id);
        var marked = await StateAsync(world);
        bool becamePlayed;
        await using (var db = database.NewContext())
        {
            becamePlayed = await new StreamRepository(db).UpdateUserMediaStateAsync(world.Profile.Id, world.Movie.Id, 2410, Duration, ping.At, phone.LastPingAt, heardLive: false, PingMovement.Played, phone.LastPingAt);
        }

        becamePlayed.Should().BeFalse();
        (await ReadAsync(phone.Id)).EndedAt.Should().BeNull();
        (await StateAsync(world)).Should().BeEquivalentTo(marked);
        marked.Should().BeEquivalentTo(new { IsPlayed = true, ResumePositionSeconds = 0.0 });
    }

    [Theory]
    [InlineData("watched")]
    [InlineData("unwatched")]
    [InlineData("hidden")]
    public async Task A_paused_device_pinging_where_it_stopped_keeps_a_change_made_by_hand_until_it_plays_on(string change)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddSeconds(-10), paused: true, position: 2400);
        await AddAsync(database, phone);
        await SeedStateAsync(world, 2400, phone.LastPingAt);
        await ChangeByHandAsync(world, change, world.Movie.Id);
        var changed = await StateAsync(world);

        await PingAsync(world, phone.Id, 2400, paused: true);
        await PingAsync(world, phone.Id, 2400.4, paused: true);

        var heard = await ReadAsync(phone.Id);
        heard.EndedAt.Should().BeNull();
        heard.LastPingAt.Should().BeAfter(phone.LastPingAt);
        (await StateAsync(world)).Should().BeEquivalentTo(changed);

        await PingAsync(world, phone.Id, 2405);

        var played = await StateAsync(world);
        played.Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 2405.0, IsHiddenFromContinueWatching = false });
        changed?.StateChangedAt.Should().NotBeNull();
        played?.LastPlayedAt.Should().BeAfter(changed?.StateChangedAt ?? DateTime.MaxValue);
    }

    [Fact]
    public async Task Clearing_the_watch_history_while_a_device_sits_paused_is_not_undone_by_its_next_ping_until_it_plays_on()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddSeconds(-10), paused: true, position: 2400);
        await AddAsync(database, phone);
        await SeedStateAsync(world, 2400, phone.LastPingAt);

        await using (var db = database.NewContext())
        {
            await States(db).ClearViewingHistoryAsync(world.Profile.Id, new ClearViewingHistoryRequest { WatchHistory = true });
        }
        await PingAsync(world, phone.Id, 2400, paused: true);
        await PingAsync(world, phone.Id, 2400);

        (await ReadAsync(phone.Id)).EndedAt.Should().BeNull();
        (await StateAsync(world)).Should().BeNull();

        await PingAsync(world, phone.Id, 2410);

        (await StateAsync(world)).Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 2410.0, StateChangedAt = (DateTime?)null });
    }

    [Fact]
    public async Task A_device_seeking_while_paused_keeps_a_change_made_by_hand_and_writes_once_it_plays_on()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddSeconds(-10), paused: true, position: 2400);
        await AddAsync(database, phone);
        await SeedStateAsync(world, 2400, phone.LastPingAt);
        await ChangeByHandAsync(world, "watched", world.Movie.Id);
        var changed = await StateAsync(world);

        await PingAsync(world, phone.Id, 3000, paused: true);
        await PingAsync(world, phone.Id, 3000);

        (await ReadAsync(phone.Id)).CurrentPosition.Should().Be(3000);
        (await StateAsync(world)).Should().BeEquivalentTo(changed);

        await PingAsync(world, phone.Id, 3010);

        (await StateAsync(world)).Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 3010.0, StateChangedAt = changed?.StateChangedAt });
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3600, true)]
    public async Task A_change_by_hand_stamped_ahead_of_a_live_ping_holds_off_its_write_only_when_the_clock_has_not_stepped_back(int aheadSeconds, bool written)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var now = DateTime.UtcNow;
        await SeedStatesAsync(new UserMediaState { ProfileId = world.Profile.Id, MediaItemId = world.Movie.Id, IsPlayed = true, LastPlayedAt = now.AddMinutes(-30), StateChangedAt = now.AddSeconds(aheadSeconds) });

        await using (var db = database.NewContext())
        {
            await new StreamRepository(db).UpdateUserMediaStateAsync(world.Profile.Id, world.Movie.Id, 1810, Duration, now, now, heardLive: true, PingMovement.Played, now);
        }

        var state = await StateAsync(world);
        if (written) state.Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 1810.0 });
        else state.Should().BeEquivalentTo(new { IsPlayed = true, ResumePositionSeconds = 0.0 });
        state?.LastPlayedAt.Should().BeCloseTo(written ? now : now.AddMinutes(-30), TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task A_ping_heard_after_silence_keeps_a_change_by_hand_stamped_ahead_of_the_clock()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var now = DateTime.UtcNow;
        await SeedStatesAsync(new UserMediaState { ProfileId = world.Profile.Id, MediaItemId = world.Movie.Id, IsPlayed = true, LastPlayedAt = now.AddMinutes(-30), StateChangedAt = now.AddHours(1) });

        await using (var db = database.NewContext())
        {
            (await new StreamRepository(db).UpdateUserMediaStateAsync(world.Profile.Id, world.Movie.Id, 1810, Duration, now, now.AddMinutes(-30), heardLive: false, PingMovement.Played, now.AddMinutes(-30))).Should().BeFalse();
        }

        (await StateAsync(world)).Should().BeEquivalentTo(new { IsPlayed = true, ResumePositionSeconds = 0.0 });
    }

    private async Task<StreamSession> PlayingPhoneOverAFilmFinishedOnTheTvAsync(World world, bool swept)
    {
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), startedAt: DateTime.UtcNow.AddMinutes(-70), position: 2400);
        await AddAsync(database, phone);
        await SeedStateAsync(world, 2400, phone.LastPingAt);
        if (swept) await SweepAsync();
        var tv = world.Play(DateTime.UtcNow, world.OtherDevice, startedAt: DateTime.UtcNow.AddMinutes(-20), position: 2400);
        await AddAsync(database, tv);
        await PingAsync(world, tv.Id, 3500);
        await StopAsync(tv.Id);
        _webhooks.ClearReceivedCalls();
        return phone;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_device_playing_when_it_went_quiet_that_pings_on_as_playing_stays_ended_over_a_film_finished_on_the_tv(bool swept)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = await PlayingPhoneOverAFilmFinishedOnTheTvAsync(world, swept);
        var finished = await StateAsync(world);

        await PingAsync(world, phone.Id, 2408);

        var stale = await ReadAsync(phone.Id);
        stale.EndedAt.Should().Be(stale.LastPingAt);
        stale.CurrentPosition.Should().Be(2400);
        finished.Should().BeEquivalentTo(new { IsPlayed = true, ResumePositionSeconds = 0.0 });
        (await StateAsync(world)).Should().BeEquivalentTo(finished);
        await _webhooks.DidNotReceiveWithAnyArgs().StartedAsync(default);
        await _webhooks.Received(swept ? 0 : 1).StoppedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == phone.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_device_that_then_plays_on_from_its_first_ping_back_comes_back_once_and_saves_its_playback(bool swept)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = await PlayingPhoneOverAFilmFinishedOnTheTvAsync(world, swept);

        await PingAsync(world, phone.Id, 2408, secondsLater: 10);
        await PingAsync(world, phone.Id, 2418, secondsLater: 10);
        await PingAsync(world, phone.Id, 2428, secondsLater: 10);

        var playing = await ReadAsync(phone.Id);
        playing.EndedAt.Should().BeNull();
        playing.CurrentPosition.Should().Be(2428);
        (await StateAsync(world)).Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 2428.0 });
        await _webhooks.Received(1).StartedAsync(phone.Id, Arg.Any<DateTime?>());
    }

    [Theory]
    [InlineData(2600)]
    [InlineData(2300)]
    public async Task A_seek_or_a_step_back_after_the_first_ping_back_does_not_bring_the_device_back(double position)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = await PlayingPhoneOverAFilmFinishedOnTheTvAsync(world, swept: true);
        var finished = await StateAsync(world);

        await PingAsync(world, phone.Id, 2408, secondsLater: 10);
        await PingAsync(world, phone.Id, position, secondsLater: 10);

        (await ReadAsync(phone.Id)).EndedAt.Should().NotBeNull();
        (await StateAsync(world)).Should().BeEquivalentTo(finished);
        await _webhooks.DidNotReceiveWithAnyArgs().StartedAsync(default);

        await PingAsync(world, phone.Id, position + 10, secondsLater: 10);

        (await ReadAsync(phone.Id)).EndedAt.Should().BeNull();
        (await StateAsync(world)).Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = position + 10 });
    }

    [Fact]
    public async Task A_paused_ping_after_the_first_ping_back_starts_the_wait_for_two_playing_pings_over()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = await PlayingPhoneOverAFilmFinishedOnTheTvAsync(world, swept: true);
        var finished = await StateAsync(world);

        await PingAsync(world, phone.Id, 2408, secondsLater: 10);
        await PingAsync(world, phone.Id, 2418, paused: true, secondsLater: 10);
        await PingAsync(world, phone.Id, 2428, secondsLater: 10);

        (await ReadAsync(phone.Id)).EndedAt.Should().NotBeNull();
        (await StateAsync(world)).Should().BeEquivalentTo(finished);
        await _webhooks.DidNotReceiveWithAnyArgs().StartedAsync(default);

        await PingAsync(world, phone.Id, 2438, secondsLater: 10);

        (await ReadAsync(phone.Id)).EndedAt.Should().BeNull();
        (await StateAsync(world)).Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 2438.0 });
    }

    [Fact]
    public async Task A_device_paused_when_it_went_quiet_that_wakes_playing_does_not_come_back_over_a_film_finished_on_the_tv_until_its_second_playing_ping()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), startedAt: DateTime.UtcNow.AddMinutes(-70), paused: true, position: 2400);
        await AddAsync(database, phone);
        await SeedStateAsync(world, 2400, phone.LastPingAt);
        await SweepAsync();
        var tv = world.Play(DateTime.UtcNow, world.OtherDevice, startedAt: DateTime.UtcNow.AddMinutes(-20), position: 2400);
        await AddAsync(database, tv);
        await PingAsync(world, tv.Id, 3500);
        await StopAsync(tv.Id);
        var finished = await StateAsync(world);
        _webhooks.ClearReceivedCalls();

        await PingAsync(world, phone.Id, 2410, secondsLater: 10);

        (await ReadAsync(phone.Id)).EndedAt.Should().NotBeNull();
        (await StateAsync(world)).Should().BeEquivalentTo(finished);
        await _webhooks.DidNotReceiveWithAnyArgs().StartedAsync(default);

        await PingAsync(world, phone.Id, 2420, secondsLater: 10);

        (await ReadAsync(phone.Id)).EndedAt.Should().BeNull();
        (await StateAsync(world)).Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 2420.0 });
        await _webhooks.Received(1).StartedAsync(phone.Id, Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task A_server_that_restarted_after_the_first_ping_back_takes_the_next_one_as_the_first_and_stays_ended()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = await PlayingPhoneOverAFilmFinishedOnTheTvAsync(world, swept: true);
        var finished = await StateAsync(world);
        var restarted = new PingsHeardAfterSilence();

        await PingAsync(world, phone.Id, 2408, secondsLater: 10);
        await PingAsync(world, phone.Id, 2418, heardAfterSilence: restarted, secondsLater: 10);

        (await ReadAsync(phone.Id)).EndedAt.Should().NotBeNull();
        (await StateAsync(world)).Should().BeEquivalentTo(finished);

        await PingAsync(world, phone.Id, 2428, heardAfterSilence: restarted, secondsLater: 10);

        (await ReadAsync(phone.Id)).EndedAt.Should().BeNull();
        (await StateAsync(world)).Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 2428.0 });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_device_does_not_come_back_while_a_later_stream_of_the_title_still_plays_on_another_device(bool pausedWhenItWentQuiet)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), startedAt: DateTime.UtcNow.AddMinutes(-70), paused: pausedWhenItWentQuiet, position: 2400);
        await AddAsync(database, phone);
        await SeedStateAsync(world, 2400, phone.LastPingAt);
        await SweepAsync();
        var tv = world.Play(DateTime.UtcNow, world.OtherDevice, startedAt: DateTime.UtcNow.AddMinutes(-20), position: 2400);
        await AddAsync(database, tv);
        await PingAsync(world, tv.Id, 3000);
        _webhooks.ClearReceivedCalls();

        await PingAsync(world, phone.Id, 2410, secondsLater: 10);
        await PingAsync(world, phone.Id, 2420, secondsLater: 10);

        (await ReadAsync(phone.Id)).EndedAt.Should().NotBeNull();
        (await StateAsync(world))?.ResumePositionSeconds.Should().Be(3000);
        await _webhooks.DidNotReceive().StartedAsync(phone.Id, Arg.Any<DateTime?>());

        await StopAsync(tv.Id);
        await PingAsync(world, phone.Id, 2430, secondsLater: 10);

        (await ReadAsync(phone.Id)).EndedAt.Should().BeNull();
        (await StateAsync(world)).Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 2430.0 });
        await _webhooks.Received(1).StartedAsync(phone.Id, Arg.Any<DateTime?>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_device_comes_back_once_it_plays_on_while_a_later_stream_of_the_title_sits_paused_and_the_paused_one_never_writes_over_it(bool pausedWhenItWentQuiet)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var phone = world.Play(DateTime.UtcNow.AddMinutes(-30), startedAt: DateTime.UtcNow.AddMinutes(-70), paused: pausedWhenItWentQuiet, position: 2400);
        await AddAsync(database, phone);
        await SeedStateAsync(world, 2400, phone.LastPingAt);
        await SweepAsync();
        var tv = world.Play(DateTime.UtcNow, world.OtherDevice, startedAt: DateTime.UtcNow.AddMinutes(-20), position: 2400);
        await AddAsync(database, tv);
        await PingAsync(world, tv.Id, 3000);
        await PingAsync(world, tv.Id, 3000, paused: true, secondsLater: 5);
        _webhooks.ClearReceivedCalls();

        await PingAsync(world, phone.Id, 2410, secondsLater: 5);

        (await ReadAsync(phone.Id)).EndedAt.Should().NotBeNull();
        (await StateAsync(world))?.ResumePositionSeconds.Should().Be(3000);

        await PingAsync(world, phone.Id, 2420, secondsLater: 10);

        (await ReadAsync(phone.Id)).EndedAt.Should().BeNull();
        (await StateAsync(world))?.ResumePositionSeconds.Should().Be(2420);
        await _webhooks.Received(1).StartedAsync(phone.Id, Arg.Any<DateTime?>());

        await PingAsync(world, tv.Id, 3000, paused: true, secondsLater: 5);
        await PingAsync(world, phone.Id, 2430, secondsLater: 5);
        await PingAsync(world, tv.Id, 3000, paused: true, secondsLater: 5);

        var pausedTv = await ReadAsync(tv.Id);
        pausedTv.EndedAt.Should().BeNull();
        pausedTv.IsPaused.Should().BeTrue();
        pausedTv.LastPingAt.Should().BeAfter((await ReadAsync(phone.Id)).LastPingAt);
        (await StateAsync(world)).Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 2430.0 });

        await PingAsync(world, tv.Id, 3010, secondsLater: 10);

        (await StateAsync(world))?.ResumePositionSeconds.Should().Be(3010);
    }

    [Fact]
    public async Task Seeking_an_unwatched_film_while_paused_and_closing_it_saves_where_it_stopped()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var opened = world.Play(DateTime.UtcNow.AddSeconds(-5), paused: true, position: 0);
        await AddAsync(database, opened);

        await PingAsync(world, opened.Id, 3000, paused: true);
        await StopAsync(opened.Id);

        (await StateAsync(world)).Should().BeEquivalentTo(new { IsPlayed = false, ResumePositionSeconds = 3000.0 });
    }

    [Fact]
    public async Task A_change_by_hand_made_after_a_live_ping_was_heard_is_kept_when_its_write_lands_late()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var world = await SeedAsync();
        var now = DateTime.UtcNow;
        var heard = now.AddMinutes(-1);
        await SeedStatesAsync(new UserMediaState { ProfileId = world.Profile.Id, MediaItemId = world.Movie.Id, IsPlayed = true, LastPlayedAt = now.AddMinutes(-30), StateChangedAt = now.AddSeconds(-10) });

        await using (var db = database.NewContext())
        {
            await new StreamRepository(db).UpdateUserMediaStateAsync(world.Profile.Id, world.Movie.Id, 1810, Duration, heard, heard, heardLive: true, PingMovement.Played, heard);
        }

        (await StateAsync(world)).Should().BeEquivalentTo(new { IsPlayed = true, ResumePositionSeconds = 0.0 });
    }
}
