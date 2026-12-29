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
    private readonly Guid _profileId = Guid.NewGuid();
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
            playbackWebhooks: _webhooks);
    }

    private StreamSession Session(Guid? extraId = null, DateTime? endedAt = null, bool paused = false)
    {
        var session = new StreamSession { MediaItemId = _mediaId, UserProfileId = _profileId, CurrentPosition = Duration * 0.8, ExtraId = extraId, EndedAt = endedAt, IsPaused = paused };
        _repository.GetSessionAsync(session.Id).Returns(session);
        _repository.RecordPingAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id)).Returns(endedAt == null);
        return session;
    }

    [Fact]
    public async Task The_ping_that_makes_a_title_watched_announces_it()
    {
        var session = Session();
        _repository.UpdateUserMediaStateAsync(_profileId, _mediaId, Arg.Any<double>(), Duration).Returns(true);

        await Manager().PingSessionAsync(session.Id, Duration * 0.95, Duration, isPaused: false);

        await _webhooks.Received(1).WatchedAsync(session.Id);
    }

    [Fact]
    public async Task A_ping_on_a_title_already_watched_announces_nothing()
    {
        var session = Session();
        _repository.UpdateUserMediaStateAsync(_profileId, _mediaId, Arg.Any<double>(), Duration).Returns(false);

        await Manager().PingSessionAsync(session.Id, Duration * 0.95, Duration, isPaused: false);

        await _webhooks.DidNotReceive().WatchedAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task A_trailer_played_to_the_end_announces_nothing()
    {
        var session = Session(extraId: Guid.NewGuid());

        await Manager().PingSessionAsync(session.Id, Duration * 0.95, Duration, isPaused: false);

        await _webhooks.DidNotReceive().WatchedAsync(Arg.Any<Guid>());
        await _repository.DidNotReceive().UpdateUserMediaStateAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<double>(), Arg.Any<double>());
    }

    [Fact]
    public async Task A_ping_that_pauses_or_plays_again_announces_the_change_once()
    {
        var session = Session();

        await Manager().PingSessionAsync(session.Id, 100, Duration, isPaused: false);
        await Manager().PingSessionAsync(session.Id, 100, Duration, isPaused: true);
        session.IsPaused = true;
        await Manager().PingSessionAsync(session.Id, 100, Duration, isPaused: false);

        Received.InOrder(() =>
        {
            _webhooks.PauseChangedAsync(session.Id, true);
            _webhooks.PauseChangedAsync(session.Id, false);
        });
        await _webhooks.DidNotReceive().StartedAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task A_ping_for_a_session_the_sweep_ended_brings_it_back_as_started_and_records_progress()
    {
        var session = Session(endedAt: DateTime.UtcNow.AddMinutes(-6), paused: true);
        _repository.ReviveSweptSessionAsync(session.Id).Returns(true);
        _repository.RecordPingAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id)).Returns(true);

        await Manager().PingSessionAsync(session.Id, 1800, Duration, isPaused: true);

        Received.InOrder(() =>
        {
            _webhooks.StartedAsync(session.Id);
            _webhooks.PauseChangedAsync(session.Id, true);
        });
        await _repository.Received(1).RecordPingAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id && p.Position == 1800 && p.IsPaused));
        await _repository.Received(1).UpdateUserMediaStateAsync(_profileId, _mediaId, 1800, Duration);
    }

    [Fact]
    public async Task A_ping_that_loses_a_race_with_the_sweep_still_comes_back()
    {
        var session = Session();
        _repository.RecordPingAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id)).Returns(false, true);
        _repository.ReviveSweptSessionAsync(session.Id).Returns(true);

        await Manager().PingSessionAsync(session.Id, 1800, Duration, isPaused: false);

        await _webhooks.Received(1).StartedAsync(session.Id);
        await _repository.Received(2).RecordPingAsync(Arg.Any<StreamPing>());
        await _repository.Received(1).UpdateUserMediaStateAsync(_profileId, _mediaId, 1800, Duration);
    }

    [Fact]
    public async Task A_ping_for_a_session_that_was_stopped_records_nothing()
    {
        var session = Session(endedAt: DateTime.UtcNow);
        _repository.ReviveSweptSessionAsync(session.Id).Returns(false);

        await Manager().PingSessionAsync(session.Id, 1800, Duration, isPaused: false);

        await _repository.DidNotReceive().RecordPingAsync(Arg.Any<StreamPing>());
        await _repository.DidNotReceive().UpdateUserMediaStateAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<double>(), Arg.Any<double>());
        await _webhooks.DidNotReceive().StartedAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task A_ping_for_a_trailer_never_brings_one_back_and_one_forgotten_is_ignored()
    {
        var ended = Session(extraId: Guid.NewGuid(), endedAt: DateTime.UtcNow);
        var forgotten = Guid.NewGuid();

        await Manager().PingSessionAsync(ended.Id, 30, Duration, isPaused: false);
        await Manager().PingSessionAsync(forgotten, 30, Duration, isPaused: false);

        await _repository.DidNotReceive().ReviveSweptSessionAsync(Arg.Any<Guid>());
        await _repository.DidNotReceive().RecordPingAsync(Arg.Any<StreamPing>());
        await _webhooks.DidNotReceive().StartedAsync(Arg.Any<Guid>());
    }
}
