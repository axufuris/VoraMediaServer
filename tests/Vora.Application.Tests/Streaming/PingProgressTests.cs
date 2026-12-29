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

    private readonly IStreamRepository _repository = Substitute.For<IStreamRepository>();
    private readonly PlaybackAnnouncementGate _announcements = new(TimeProvider.System);
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Guid _mediaId = Guid.NewGuid();
    private StreamPing? _ping;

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
            playbackWebhooks: Substitute.For<IPlaybackWebhooks>());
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
        _repository.RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == session.Id)).Returns(call =>
        {
            _ping = call.Arg<StreamPing>();
            return Task.FromResult<AfterSilence?>(outcome);
        });
    }

    private DateTime PingedAt => _ping?.At ?? throw new InvalidOperationException("No ping was written.");

    [Theory]
    [InlineData(AfterSilence.Revived)]
    [InlineData(AfterSilence.WasPlaying)]
    [InlineData(AfterSilence.WasPaused)]
    public async Task A_ping_heard_after_silence_writes_progress_only_over_changes_made_by_hand_before_the_stream_went_quiet(AfterSilence outcome)
    {
        var session = Session(DateTime.UtcNow.AddMinutes(-12), swept: outcome == AfterSilence.Revived, paused: outcome == AfterSilence.WasPaused);
        HeardAfterSilence(session, outcome);

        await Manager().PingSessionAsync(session.Id, _accountId, 1810, Duration, isPaused: false);

        await _repository.Received(1).UpdateUserMediaStateAsync(_profileId, _mediaId, 1810, Duration, PingedAt, session.LastPingAt, true);
    }

    [Fact]
    public async Task An_ordinary_ping_writes_progress_over_any_change_made_by_hand_before_it()
    {
        var session = Session(DateTime.UtcNow.AddSeconds(-10));
        HeardAsOrdinary(session);

        await Manager().PingSessionAsync(session.Id, _accountId, 1810, Duration, isPaused: false);

        await _repository.Received(1).UpdateUserMediaStateAsync(_profileId, _mediaId, 1810, Duration, PingedAt, PingedAt, true);
    }

    [Theory]
    [InlineData(1810, false, true)]
    [InlineData(1790, false, true)]
    [InlineData(1801, false, true)]
    [InlineData(1800.6, false, false)]
    [InlineData(1799.4, false, false)]
    [InlineData(1800, false, false)]
    [InlineData(1810, true, false)]
    [InlineData(600, true, false)]
    [InlineData(1800, true, false)]
    public async Task Only_a_playing_ping_a_second_or_more_from_the_last_position_counts_as_moved(double position, bool paused, bool moved)
    {
        var session = Session(DateTime.UtcNow.AddSeconds(-10), paused: paused);
        HeardAsOrdinary(session);

        await Manager().PingSessionAsync(session.Id, _accountId, position, Duration, paused);

        await _repository.Received(1).UpdateUserMediaStateAsync(_profileId, _mediaId, position, Duration, PingedAt, PingedAt, moved);
    }
}
