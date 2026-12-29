using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Devices;
using Vora.Application.Integrations;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Streaming;

namespace Vora.Application.Tests.Streaming;

public class WatchedWebhookTests
{
    private const double Duration = 3600;

    private readonly IStreamRepository _repository = Substitute.For<IStreamRepository>();
    private readonly IPlaybackWebhooks _webhooks = Substitute.For<IPlaybackWebhooks>();
    private readonly PlaybackAnnouncementGate _announcements = new(TimeProvider.System);
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Guid _mediaId = Guid.NewGuid();

    private StreamManager Manager()
    {
        var settings = Substitute.For<ISystemSettingsRepository>();
        return new StreamManager(
            _repository,
            new BestPathDecisionManager(settings),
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
            playbackWebhooks: _webhooks);
    }

    private StreamSession Session(Guid? extraId = null, DateTime? endedAt = null, bool paused = false)
    {
        var session = new StreamSession { UserId = _accountId, MediaItemId = _mediaId, UserProfileId = _profileId, CurrentPosition = Duration * 0.8, ExtraId = extraId, EndedAt = endedAt, IsPaused = paused };
        _repository.GetSessionAsync(session.Id).Returns(session);
        _repository.RecordPingAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id)).Returns(endedAt == null ? new RecordedPing(paused) : null);
        return session;
    }

    private Task<bool> PingAsync(Guid sessionId, double position, bool isPaused) =>
        Manager().PingSessionAsync(sessionId, _accountId, position, Duration, isPaused);

    [Fact]
    public async Task The_ping_that_makes_a_title_watched_announces_it()
    {
        var session = Session();
        _repository.UpdateUserMediaStateAsync(_profileId, _mediaId, Arg.Any<double>(), Duration, Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<bool>(), Arg.Any<PingMovement>(), Arg.Any<DateTime>()).Returns(true);

        await PingAsync(session.Id, Duration * 0.95, isPaused: false);

        await _webhooks.Received(1).WatchedAsync(session.Id);
    }

    [Fact]
    public async Task A_ping_on_a_title_already_watched_announces_nothing()
    {
        var session = Session();
        _repository.UpdateUserMediaStateAsync(_profileId, _mediaId, Arg.Any<double>(), Duration, Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<bool>(), Arg.Any<PingMovement>(), Arg.Any<DateTime>()).Returns(false);

        await PingAsync(session.Id, Duration * 0.95, isPaused: false);

        await _webhooks.DidNotReceive().WatchedAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task A_trailer_played_to_the_end_announces_nothing()
    {
        var session = Session(extraId: Guid.NewGuid());

        await PingAsync(session.Id, Duration * 0.95, isPaused: false);

        await _webhooks.DidNotReceive().WatchedAsync(Arg.Any<Guid>());
        await _repository.DidNotReceive().UpdateUserMediaStateAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<double>(), Arg.Any<double>(), Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<bool>(), Arg.Any<PingMovement>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task A_ping_that_pauses_or_plays_again_announces_the_change_once()
    {
        var session = Session();
        _repository.RecordPingAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id))
            .Returns(new RecordedPing(WasPaused: false), new RecordedPing(WasPaused: false), new RecordedPing(WasPaused: true), new RecordedPing(WasPaused: false));

        await PingAsync(session.Id, 100, isPaused: false);
        await PingAsync(session.Id, 100, isPaused: true);
        await PingAsync(session.Id, 100, isPaused: false);
        await PingAsync(session.Id, 100, isPaused: false);

        Received.InOrder(() =>
        {
            _webhooks.PauseChangedAsync(session.Id, true, Arg.Any<HeldPause?>(), Arg.Any<DateTime?>());
            _webhooks.PauseChangedAsync(session.Id, Arg.Is(false), Arg.Any<HeldPause?>(), Arg.Any<DateTime?>());
        });
        await _webhooks.ReceivedWithAnyArgs(2).PauseChangedAsync(default, default);
        await _webhooks.DidNotReceive().StartedAsync(Arg.Any<Guid>(), Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task A_pause_change_is_judged_by_what_the_session_held_when_the_ping_was_written()
    {
        var session = Session(paused: true);
        _repository.RecordPingAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id)).Returns(new RecordedPing(WasPaused: false));

        await PingAsync(session.Id, 100, isPaused: false);

        await _webhooks.DidNotReceiveWithAnyArgs().PauseChangedAsync(default, default);
    }

    [Fact]
    public async Task A_ping_older_than_the_one_already_written_changes_nothing_and_lets_go_of_its_hold()
    {
        var session = Session();
        _repository.RecordPingAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id)).Returns(new RecordedPing(WasPaused: false, Outdated: true));
        var held = new PlaybackPauseHold(TimeProvider.System).Reserve(session.Id);
        _webhooks.HoldPause(session.Id).Returns(held);

        var known = await PingAsync(session.Id, Duration * 0.95, isPaused: true);

        known.Should().BeTrue();
        _webhooks.Received(1).DropPause(held);
        await _repository.DidNotReceive().RecordPingAfterSilenceAsync(Arg.Any<StreamPing>(), Arg.Any<DateTime?>());
        await _repository.DidNotReceive().UpdateUserMediaStateAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<double>(), Arg.Any<double>(), Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<bool>(), Arg.Any<PingMovement>(), Arg.Any<DateTime>());
        await _webhooks.DidNotReceiveWithAnyArgs().PauseChangedAsync(default, default);
    }

    [Fact]
    public async Task A_pausing_ping_holds_the_pause_before_it_is_written_and_hands_the_hold_on()
    {
        var session = Session();
        var held = new PlaybackPauseHold(TimeProvider.System).Reserve(session.Id);
        _webhooks.HoldPause(session.Id).Returns(held);

        await PingAsync(session.Id, 100, isPaused: true);

        Received.InOrder(() =>
        {
            _webhooks.HoldPause(session.Id);
            _repository.RecordPingAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id && p.IsPaused));
            _webhooks.PauseChangedAsync(session.Id, true, held, Arg.Any<DateTime?>());
        });
        _webhooks.DidNotReceive().DropPause(Arg.Any<HeldPause>());
    }

    [Theory]
    [InlineData("playing")]
    [InlineData("swept")]
    public async Task A_pausing_ping_whose_write_fails_lets_go_of_its_hold(string state)
    {
        var session = Session(endedAt: state == "swept" ? DateTime.UtcNow.AddMinutes(-6) : null);
        _repository.RecordPingAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id)).Returns<Task<RecordedPing?>>(_ => throw new InvalidOperationException("The database went away."));
        _repository.RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id), Arg.Any<DateTime?>()).Returns<Task<AfterSilence?>>(_ => throw new InvalidOperationException("The database went away."));
        var held = new PlaybackPauseHold(TimeProvider.System).Reserve(session.Id);
        _webhooks.HoldPause(session.Id).Returns(held);

        var ping = () => PingAsync(session.Id, 100, isPaused: true);

        await ping.Should().ThrowAsync<InvalidOperationException>();
        _webhooks.Received(1).DropPause(held);
        await _webhooks.DidNotReceiveWithAnyArgs().PauseChangedAsync(default, default);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "stopped")]
    public async Task A_pausing_ping_that_changes_nothing_lets_go_of_its_hold(bool wasPaused, string? ended)
    {
        var session = Session(endedAt: ended == null ? null : DateTime.UtcNow);
        _repository.RecordPingAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id)).Returns(ended == null ? new RecordedPing(wasPaused) : null);
        var held = new PlaybackPauseHold(TimeProvider.System).Reserve(session.Id);
        _webhooks.HoldPause(session.Id).Returns(held);

        await PingAsync(session.Id, 100, isPaused: true);

        _webhooks.Received(1).DropPause(held);
        await _webhooks.DidNotReceiveWithAnyArgs().PauseChangedAsync(default, default);
    }

    [Fact]
    public async Task A_ping_already_paused_holds_nothing()
    {
        var session = Session(paused: true);

        await PingAsync(session.Id, 100, isPaused: true);

        _webhooks.DidNotReceive().HoldPause(Arg.Any<Guid>());
    }

    [Fact]
    public async Task A_ping_for_a_session_the_sweep_ended_brings_it_back_as_started_and_records_progress()
    {
        var session = Session(endedAt: DateTime.UtcNow.AddMinutes(-6), paused: true);
        _repository.RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id), Arg.Any<DateTime?>()).Returns(AfterSilence.Revived);

        await PingAsync(session.Id, 1800, isPaused: true);

        Received.InOrder(() =>
        {
            _webhooks.HoldPause(session.Id);
            _repository.RecordPingAfterSilenceAsync(Arg.Any<StreamPing>(), Arg.Any<DateTime?>());
            _webhooks.StartedAsync(session.Id, Arg.Any<DateTime?>());
            _webhooks.PauseChangedAsync(session.Id, true, Arg.Any<HeldPause?>(), Arg.Any<DateTime?>());
        });
        await _repository.Received(1).RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id && p.Position == 1800 && p.IsPaused), Arg.Any<DateTime?>());
        await _repository.DidNotReceive().RecordPingAsync(Arg.Any<StreamPing>());
        await _repository.Received(1).UpdateUserMediaStateAsync(_profileId, _mediaId, 1800, Duration, Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<bool>(), Arg.Any<PingMovement>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task A_playing_ping_that_brings_a_session_back_announces_only_its_start()
    {
        var session = Session(endedAt: DateTime.UtcNow.AddMinutes(-6), paused: true);
        _repository.RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id), Arg.Any<DateTime?>()).Returns(AfterSilence.Revived);

        await PingAsync(session.Id, 1800, isPaused: false);

        await _webhooks.Received(1).StartedAsync(session.Id, Arg.Any<DateTime?>());
        await _webhooks.DidNotReceiveWithAnyArgs().PauseChangedAsync(default, default);
        await _repository.Received(1).RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id && p.Position == 1800 && !p.IsPaused), Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task A_ping_that_loses_a_race_with_the_sweep_still_comes_back()
    {
        var session = Session();
        _repository.RecordPingAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id)).Returns((RecordedPing?)null);
        _repository.RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id), Arg.Any<DateTime?>()).Returns(AfterSilence.Revived);

        await PingAsync(session.Id, 1800, isPaused: false);

        await _webhooks.Received(1).StartedAsync(session.Id, Arg.Any<DateTime?>());
        await _repository.Received(1).RecordPingAsync(Arg.Any<StreamPing>());
        await _repository.Received(1).UpdateUserMediaStateAsync(_profileId, _mediaId, 1800, Duration, Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<bool>(), Arg.Any<PingMovement>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task A_ping_that_loses_the_revival_to_another_ping_is_still_recorded_and_starts_nothing()
    {
        var session = Session(endedAt: DateTime.UtcNow.AddMinutes(-6));
        _repository.RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id), Arg.Any<DateTime?>()).Returns((AfterSilence?)null);
        _repository.RecordPingAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id)).Returns(new RecordedPing(WasPaused: false));

        await PingAsync(session.Id, 1810, isPaused: false);

        await _repository.Received(1).RecordPingAsync(Arg.Is<StreamPing>(p => p.Position == 1810));
        await _repository.Received(1).UpdateUserMediaStateAsync(_profileId, _mediaId, 1810, Duration, Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<bool>(), Arg.Any<PingMovement>(), Arg.Any<DateTime>());
        await _webhooks.DidNotReceive().StartedAsync(Arg.Any<Guid>(), Arg.Any<DateTime?>());
        await _webhooks.DidNotReceiveWithAnyArgs().PauseChangedAsync(default, default);
    }

    [Fact]
    public async Task A_ping_for_a_session_that_was_stopped_records_nothing()
    {
        var session = Session(endedAt: DateTime.UtcNow);
        _repository.RecordPingAfterSilenceAsync(Arg.Any<StreamPing>(), Arg.Any<DateTime?>()).Returns((AfterSilence?)null);

        var known = await PingAsync(session.Id, 1800, isPaused: false);

        known.Should().BeTrue();
        await _repository.DidNotReceive().UpdateUserMediaStateAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<double>(), Arg.Any<double>(), Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<bool>(), Arg.Any<PingMovement>(), Arg.Any<DateTime>());
        await _webhooks.DidNotReceive().StartedAsync(Arg.Any<Guid>(), Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task A_ping_for_a_trailer_never_brings_one_back_and_one_forgotten_is_ignored()
    {
        var ended = Session(extraId: Guid.NewGuid(), endedAt: DateTime.UtcNow);
        var forgotten = Guid.NewGuid();

        await PingAsync(ended.Id, 30, isPaused: false);
        var known = await PingAsync(forgotten, 30, isPaused: false);

        known.Should().BeFalse();
        await _repository.DidNotReceive().RecordPingAfterSilenceAsync(Arg.Any<StreamPing>(), Arg.Any<DateTime?>());
        await _repository.DidNotReceive().RecordPingAsync(Arg.Any<StreamPing>());
        await _webhooks.DidNotReceive().StartedAsync(Arg.Any<Guid>(), Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task A_ping_from_another_account_is_refused_and_changes_nothing()
    {
        var session = Session(endedAt: DateTime.UtcNow.AddMinutes(-6));
        _repository.RecordPingAfterSilenceAsync(Arg.Any<StreamPing>(), Arg.Any<DateTime?>()).Returns(AfterSilence.Revived);

        var known = await Manager().PingSessionAsync(session.Id, Guid.NewGuid(), 1800, Duration, isPaused: false);

        known.Should().BeFalse();
        await _repository.DidNotReceive().RecordPingAfterSilenceAsync(Arg.Any<StreamPing>(), Arg.Any<DateTime?>());
        await _repository.DidNotReceive().RecordPingAsync(Arg.Any<StreamPing>());
        await _repository.DidNotReceive().UpdateUserMediaStateAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<double>(), Arg.Any<double>(), Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<bool>(), Arg.Any<PingMovement>(), Arg.Any<DateTime>());
        await _webhooks.DidNotReceive().StartedAsync(Arg.Any<Guid>(), Arg.Any<DateTime?>());
    }
}
