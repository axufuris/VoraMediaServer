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

public class PingProgressTests
{
    private const double Duration = 3600;
    private const double LastPosition = 1800;

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; private set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;

        public void Advance(int seconds) => Now += TimeSpan.FromSeconds(seconds);
    }

    private readonly ManualClock _clock = new();
    private readonly IStreamRepository _repository = Substitute.For<IStreamRepository>();
    private readonly PlaybackAnnouncementGate _announcements = new(TimeProvider.System);
    private readonly PingsHeardAfterSilence _heardAfterSilence = new();
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Guid _mediaId = Guid.NewGuid();
    private StreamPing? _ping;

    private StreamManager Manager(PingsHeardAfterSilence? heardAfterSilence = null)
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
            playbackWebhooks: Substitute.For<IPlaybackWebhooks>(),
            heardAfterSilence: heardAfterSilence ?? _heardAfterSilence,
            clock: _clock);
    }

    private StreamSession Session(DateTime lastPingAt, bool swept = false, bool paused = false)
    {
        var session = new StreamSession { UserId = _accountId, MediaItemId = _mediaId, UserProfileId = _profileId, CurrentPosition = LastPosition, LastPingAt = lastPingAt, EndedAt = swept ? lastPingAt : null, IsPaused = paused };
        _repository.GetSessionAsync(session.Id).Returns(session);
        return session;
    }

    private void HeardAsOrdinary(StreamSession session) =>
        _repository.RecordPingAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id)).Returns(call =>
        {
            _ping = call.Arg<StreamPing>();
            return Task.FromResult<RecordedPing?>(new RecordedPing(session.IsPaused));
        });

    private void HeardAfterSilence(StreamSession session, AfterSilence outcome)
    {
        _repository.RecordPingAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id)).Returns((RecordedPing?)null);
        _repository.RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id), Arg.Any<DateTime?>()).Returns(call =>
        {
            _ping = call.Arg<StreamPing>();
            return Task.FromResult<AfterSilence?>(outcome);
        });
    }

    private DateTime PingedAt => _ping?.At ?? throw new InvalidOperationException("No ping was written.");

    [Theory]
    [InlineData(AfterSilence.Revived, false)]
    [InlineData(AfterSilence.WasPlaying, false)]
    [InlineData(AfterSilence.Revived, true)]
    [InlineData(AfterSilence.WasPaused, true)]
    public async Task A_first_ping_heard_after_silence_writes_progress_as_unmoved_only_over_changes_made_by_hand_before_the_stream_went_quiet_however_far_it_moved(AfterSilence outcome, bool pausedWhenItWentQuiet)
    {
        var session = Session(DateTime.UtcNow.AddMinutes(-12), swept: outcome == AfterSilence.Revived, paused: pausedWhenItWentQuiet);
        HeardAfterSilence(session, outcome);

        await Manager().PingSessionAsync(session.Id, _accountId, 1810, Duration, isPaused: false);

        await _repository.Received(1).UpdateUserMediaStateAsync(_profileId, _mediaId, 1810, Duration, PingedAt, session.LastPingAt, false, PingMovement.Unmoved, session.LastPingAt);
    }

    [Fact]
    public async Task A_ping_heard_after_silence_whose_last_ping_was_stamped_ahead_of_the_clock_keeps_changes_made_by_hand_after_it_was_heard()
    {
        var session = Session(DateTime.UtcNow.AddHours(1), swept: true, paused: true);
        HeardAfterSilence(session, AfterSilence.Revived);

        await Manager().PingSessionAsync(session.Id, _accountId, 1810, Duration, isPaused: false);

        await _repository.Received(1).UpdateUserMediaStateAsync(_profileId, _mediaId, 1810, Duration, PingedAt, PingedAt, false, PingMovement.Unmoved, session.LastPingAt);
    }

    [Fact]
    public async Task An_ordinary_ping_writes_progress_over_any_change_made_by_hand_before_it()
    {
        var session = Session(DateTime.UtcNow.AddSeconds(-10));
        HeardAsOrdinary(session);

        await Manager().PingSessionAsync(session.Id, _accountId, 1810, Duration, isPaused: false);

        await _repository.Received(1).UpdateUserMediaStateAsync(_profileId, _mediaId, 1810, Duration, PingedAt, PingedAt, true, PingMovement.Played, session.LastPingAt);
    }

    [Theory]
    [InlineData(1810, false, PingMovement.Played)]
    [InlineData(1790, false, PingMovement.Played)]
    [InlineData(1801, false, PingMovement.Played)]
    [InlineData(1800.6, false, PingMovement.Unmoved)]
    [InlineData(1799.4, false, PingMovement.Unmoved)]
    [InlineData(1800, false, PingMovement.Unmoved)]
    [InlineData(1810, true, PingMovement.Moved)]
    [InlineData(600, true, PingMovement.Moved)]
    [InlineData(1800.5, true, PingMovement.Unmoved)]
    [InlineData(1800, true, PingMovement.Unmoved)]
    public async Task Only_a_playing_ping_a_second_or_more_from_the_last_position_counts_as_played_and_a_paused_one_there_as_moved(double position, bool paused, PingMovement movement)
    {
        var session = Session(DateTime.UtcNow.AddSeconds(-10), paused: paused);
        HeardAsOrdinary(session);

        await Manager().PingSessionAsync(session.Id, _accountId, position, Duration, paused);

        await _repository.Received(1).UpdateUserMediaStateAsync(_profileId, _mediaId, position, Duration, PingedAt, PingedAt, true, movement, session.LastPingAt);
    }

    [Theory]
    [InlineData(1810, false, 10, true)]
    [InlineData(1805, false, 5, true)]
    [InlineData(1801, false, 1, true)]
    [InlineData(1810, false, 5, true)]
    [InlineData(1815, false, 5, true)]
    [InlineData(1816, false, 5, false)]
    [InlineData(1820, false, 10, true)]
    [InlineData(1825, false, 10, true)]
    [InlineData(1826, false, 10, false)]
    [InlineData(1800.5, false, 10, false)]
    [InlineData(1790, false, 10, false)]
    [InlineData(2400, false, 10, false)]
    [InlineData(1810, true, 10, false)]
    [InlineData(1810, false, 0, false)]
    [InlineData(1810, false, -10, false)]
    [InlineData(1900, false, 400, false)]
    public void A_ping_plays_on_from_one_heard_after_the_silence_only_when_it_is_playing_and_moved_no_further_than_twice_the_time_between_them(double position, bool paused, int secondsLater, bool playsOn)
    {
        var heard = new StreamPing(Guid.NewGuid(), LastPosition, false, DateTime.UtcNow);

        StreamManager.PlaysOnFrom(heard, new StreamPing(heard.SessionId, position, paused, heard.At.AddSeconds(secondsLater))).Should().Be(playsOn);
    }

    [Fact]
    public void A_ping_never_plays_on_from_a_paused_one()
    {
        var heard = new StreamPing(Guid.NewGuid(), LastPosition, true, DateTime.UtcNow);

        StreamManager.PlaysOnFrom(heard, new StreamPing(heard.SessionId, LastPosition + 10, false, heard.At.AddSeconds(10))).Should().BeFalse();
    }

    [Fact]
    public async Task A_stream_playing_when_it_went_quiet_is_judged_on_its_first_ping_back_with_nothing_to_play_on_from()
    {
        var session = Session(DateTime.UtcNow.AddMinutes(-12), swept: true);
        HeardAfterSilence(session, AfterSilence.Held);

        await Manager().PingSessionAsync(session.Id, _accountId, 1808, Duration, isPaused: false);

        await _repository.Received(1).RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id), null);
        await _repository.DidNotReceiveWithAnyArgs().UpdateUserMediaStateAsync(default, default, default, default, default, default, default, default, default);
        _heardAfterSilence.LastFor(session.Id).Should().Be(_ping);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_paused_ping_heard_after_the_silence_is_never_held_to_play_on_from(bool pausedWhenItWentQuiet)
    {
        var session = Session(DateTime.UtcNow.AddMinutes(-12), swept: true, paused: pausedWhenItWentQuiet);
        HeardAfterSilence(session, AfterSilence.Held);

        await Manager().PingSessionAsync(session.Id, _accountId, 1800, Duration, isPaused: true);
        _clock.Advance(10);
        await Manager().PingSessionAsync(session.Id, _accountId, 1810, Duration, isPaused: false);

        await _repository.DidNotReceive().RecordPingAfterSilenceAsync(Arg.Any<StreamPing>(), Arg.Is<DateTime?>(at => at.HasValue));
        _heardAfterSilence.LastFor(session.Id).Should().Be(_ping);
        _ping?.Position.Should().Be(1810);
    }

    [Fact]
    public async Task The_next_ping_that_played_on_from_the_one_held_after_the_silence_names_when_that_one_was_heard_and_saves_as_played()
    {
        var session = Session(DateTime.UtcNow.AddMinutes(-12), swept: true, paused: true);
        HeardAfterSilence(session, AfterSilence.Held);
        await Manager().PingSessionAsync(session.Id, _accountId, 1808, Duration, isPaused: false);
        var held = _ping ?? throw new InvalidOperationException("No ping was heard.");
        HeardAfterSilence(session, AfterSilence.Revived);
        _clock.Advance(10);

        await Manager().PingSessionAsync(session.Id, _accountId, 1818, Duration, isPaused: false);

        await _repository.Received(1).RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.Position == 1818), held.At);
        await _repository.Received(1).UpdateUserMediaStateAsync(_profileId, _mediaId, 1818, Duration, PingedAt, session.LastPingAt, false, PingMovement.Played, session.LastPingAt);
        _heardAfterSilence.LastFor(session.Id).Should().BeNull();
    }

    [Theory]
    [InlineData(1900)]
    [InlineData(1790)]
    public async Task A_seek_or_a_step_back_after_the_held_ping_does_not_play_on_and_becomes_the_one_to_play_on_from(double position)
    {
        var session = Session(DateTime.UtcNow.AddMinutes(-12), swept: true);
        HeardAfterSilence(session, AfterSilence.Held);
        await Manager().PingSessionAsync(session.Id, _accountId, 1808, Duration, isPaused: false);
        _clock.Advance(10);

        await Manager().PingSessionAsync(session.Id, _accountId, position, Duration, isPaused: false);

        await _repository.DidNotReceive().RecordPingAfterSilenceAsync(Arg.Any<StreamPing>(), Arg.Is<DateTime?>(at => at.HasValue));
        _heardAfterSilence.LastFor(session.Id).Should().Be(_ping);
        _ping?.Position.Should().Be(position);
    }

    [Fact]
    public async Task A_paused_ping_after_the_held_one_lets_it_go_so_the_next_playing_ping_is_held_again()
    {
        var session = Session(DateTime.UtcNow.AddMinutes(-12), swept: true);
        HeardAfterSilence(session, AfterSilence.Held);
        await Manager().PingSessionAsync(session.Id, _accountId, 1808, Duration, isPaused: false);
        _clock.Advance(10);

        await Manager().PingSessionAsync(session.Id, _accountId, 1811, Duration, isPaused: true);

        _heardAfterSilence.LastFor(session.Id).Should().BeNull();
        _clock.Advance(10);
        await Manager().PingSessionAsync(session.Id, _accountId, 1821, Duration, isPaused: false);

        await _repository.DidNotReceive().RecordPingAfterSilenceAsync(Arg.Any<StreamPing>(), Arg.Is<DateTime?>(at => at.HasValue));
        _heardAfterSilence.LastFor(session.Id).Should().Be(_ping);
    }

    [Fact]
    public async Task A_server_that_forgot_the_held_ping_judges_the_next_one_as_the_first_back()
    {
        var session = Session(DateTime.UtcNow.AddMinutes(-12), swept: true);
        HeardAfterSilence(session, AfterSilence.Held);
        await Manager().PingSessionAsync(session.Id, _accountId, 1808, Duration, isPaused: false);
        _clock.Advance(10);

        await Manager(new PingsHeardAfterSilence()).PingSessionAsync(session.Id, _accountId, 1818, Duration, isPaused: false);

        await _repository.Received(2).RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id), null);
    }

    [Fact]
    public void Held_pings_older_than_a_stream_can_come_back_are_forgotten_and_never_more_than_the_limit_are_kept()
    {
        var store = new PingsHeardAfterSilence();
        var now = DateTime.UtcNow;
        var stale = new StreamPing(Guid.NewGuid(), 10, false, now - StreamManager.SweptSessionsComeBackWithin - TimeSpan.FromMinutes(1));
        store.Remember(stale);

        for (var i = 0; i <= PingsHeardAfterSilence.Remembered; i++) store.Remember(new StreamPing(Guid.NewGuid(), i, false, now.AddMilliseconds(i)));

        store.LastFor(stale.SessionId).Should().BeNull();
        store.Count.Should().Be(PingsHeardAfterSilence.Remembered);
    }
}
