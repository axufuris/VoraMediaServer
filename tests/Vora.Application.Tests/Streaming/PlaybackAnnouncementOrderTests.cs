using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Devices;
using Vora.Application.Integrations;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Dtos;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Streaming;

public class PlaybackAnnouncementOrderTests
{
    private const string DeviceId = "phone-1";
    private const string OtherDeviceId = "tv-1";
    private const double Duration = 3600;

    private readonly IStreamRepository _repository = Substitute.For<IStreamRepository>();
    private readonly IBestPathDecisionManager _decisions = Substitute.For<IBestPathDecisionManager>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly IPlaybackWebhooks _webhooks = Substitute.For<IPlaybackWebhooks>();
    private readonly PlaybackAnnouncementGate _announcements = new(TimeProvider.System);
    private readonly ClientDevice _device = new() { DeviceId = DeviceId, LastIpAddress = "192.168.1.20", Location = ClientAddress.LocalNetwork };
    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly Guid _mediaId = Guid.NewGuid();
    private readonly Guid _extraId = Guid.NewGuid();
    private readonly ClientDevice _otherDevice;
    private readonly StreamSession _swept;

    public PlaybackAnnouncementOrderTests()
    {
        var stream = new MediaStreamInfoDto { Id = _extraId, Parts = [new MediaPartStreamInfoDto { Id = Guid.NewGuid(), FilePath = ExtraFiles.OnDisk, Resolution = "1080p" }] };
        _repository.GetClientDeviceAsync(DeviceId).Returns(_device);
        _repository.CreateSessionAsync(Arg.Any<StreamSession>()).Returns(call => call.Arg<StreamSession>());
        _repository.GetMediaExtraAsync(_extraId).Returns(new MediaExtra { Id = _extraId, MediaItemId = _mediaId });
        _repository.GetExtraStreamInfoAsync(_extraId).Returns(stream);
        _settings.GetSettingsAsync().Returns(new ServerSetting());
        _decisions.DetermineBestPathAsync(default!, default!, default, default!).ReturnsForAnyArgs(new StreamDecisionDto { Strategy = StreamStrategy.DirectPlay });

        _swept = new StreamSession { UserId = _accountId, UserProfileId = _profileId, MediaItemId = _mediaId, ClientDeviceId = _device.Id, EndedAt = DateTime.UtcNow.AddMinutes(-6) };
        _repository.GetSessionAsync(_swept.Id).Returns(_swept);

        _otherDevice = DeviceOnItsOwnStripe();
        _repository.GetClientDeviceAsync(OtherDeviceId).Returns(_otherDevice);
        _repository.ResolvePlayableMediaIdAsync(_mediaId, Arg.Any<Guid?>()).Returns(_mediaId);
        _repository.GetMediaStreamInfoAsync(_mediaId).Returns(new MediaStreamInfoDto { Id = _mediaId, Parts = [new MediaPartStreamInfoDto { Id = Guid.NewGuid(), FilePath = ExtraFiles.OnDisk, Resolution = "1080p" }] });
    }

    private ClientDevice DeviceOnItsOwnStripe()
    {
        var taken = new[] { PlaybackAnnouncementGate.StripeOf(_device.Id), PlaybackAnnouncementGate.StripeOf(_profileId, _mediaId) };
        while (true)
        {
            var device = new ClientDevice { DeviceId = OtherDeviceId, LastIpAddress = "192.168.1.30", Location = ClientAddress.LocalNetwork };
            if (!taken.Contains(PlaybackAnnouncementGate.StripeOf(device.Id))) return device;
        }
    }

    private StreamManager Manager() => new(
        _repository,
        _decisions,
        _settings,
        Substitute.For<IStreamingTokenSigner>(),
        _notifier,
        Substitute.For<ITranscodeService>(),
        Options.Create(new StoragePathsOptions()),
        Substitute.For<IClientLocationResolver>(),
        Substitute.For<IMediaAnalyzerService>(),
        Substitute.For<IHardwareCapabilityService>(),
        Substitute.For<IWatchlistManager>(),
        Substitute.For<IPartResolutionManager>(),
        _announcements,
        playbackWebhooks: _webhooks);

    private Task<bool> PingAsync() => Manager().PingSessionAsync(_swept.Id, _accountId, 1800, Duration, isPaused: false);

    private TaskCompletionSource<AfterSilence?> HoldTheRevivalBeforeItsAnnouncement(TaskCompletionSource written)
    {
        var announce = new TaskCompletionSource<AfterSilence?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _repository.RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == _swept.Id), Arg.Any<DateTime?>()).Returns(_ =>
        {
            written.SetResult();
            return announce.Task;
        });
        return announce;
    }

    private IReadOnlyCollection<Guid> Swept() => Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(_swept.Id));

    [Fact]
    public async Task A_new_play_on_the_device_while_a_session_comes_back_announces_its_stop_after_its_start()
    {
        var written = new TaskCompletionSource();
        var announce = HoldTheRevivalBeforeItsAnnouncement(written);
        _repository.EndActiveSessionsForDeviceAsync(_device.Id).Returns([_swept.Id]);

        var ping = PingAsync();
        await written.Task;
        var play = Manager().StartExtraSessionAsync(_extraId, DeviceId, _accountId, _profileId, 0);

        play.IsCompleted.Should().BeFalse();
        await _repository.DidNotReceive().EndActiveSessionsForDeviceAsync(Arg.Any<Guid>());
        announce.SetResult(AfterSilence.Revived);
        await Task.WhenAll(ping, play);

        Received.InOrder(() =>
        {
            _webhooks.StartedAsync(_swept.Id, Arg.Any<DateTime?>());
            _repository.EndActiveSessionsForDeviceAsync(_device.Id);
            _webhooks.StoppedAsync(Swept());
        });
    }

    [Theory]
    [InlineData("player")]
    [InlineData("admin")]
    public async Task A_stop_while_a_session_comes_back_announces_its_stop_after_its_start(string by)
    {
        var written = new TaskCompletionSource();
        var announce = HoldTheRevivalBeforeItsAnnouncement(written);
        _repository.StopVideoSessionAsync(_swept.Id).Returns(true);

        var ping = PingAsync();
        await written.Task;
        var stop = by == "player"
            ? Manager().StopSessionAsync(_swept.Id)
            : new StreamCommandManager(_repository, _notifier, _webhooks, _announcements).SendAsync(_swept.Id, StreamCommandManager.Stop, null);

        stop.IsCompleted.Should().BeFalse();
        await _repository.DidNotReceive().StopVideoSessionAsync(Arg.Any<Guid>());
        announce.SetResult(AfterSilence.Revived);
        await Task.WhenAll(ping, stop);

        Received.InOrder(() =>
        {
            _webhooks.StartedAsync(_swept.Id, Arg.Any<DateTime?>());
            _repository.StopVideoSessionAsync(_swept.Id);
            _webhooks.StoppedAsync(Swept());
        });
    }

    [Fact]
    public async Task A_play_of_the_same_title_on_another_device_while_a_session_comes_back_starts_after_it()
    {
        var written = new TaskCompletionSource();
        var announce = HoldTheRevivalBeforeItsAnnouncement(written);

        var ping = PingAsync();
        await written.Task;
        var play = Manager().StartSessionAsync(_mediaId, OtherDeviceId, _accountId, _profileId, MediaAccessFilter.Everything, 0);

        play.IsCompleted.Should().BeFalse();
        await _repository.DidNotReceive().CreateSessionAsync(Arg.Any<StreamSession>());
        announce.SetResult(AfterSilence.Revived);
        await Task.WhenAll(ping, play);

        Received.InOrder(() =>
        {
            _webhooks.StartedAsync(_swept.Id, Arg.Any<DateTime?>());
            _repository.EndActiveSessionsForDeviceAsync(_otherDevice.Id);
            _repository.CreateSessionAsync(Arg.Is<StreamSession>(s => s.ClientDeviceId == _otherDevice.Id));
            _webhooks.StartedAsync(Arg.Is<Guid>(id => id != _swept.Id), Arg.Any<DateTime?>());
        });
    }

    [Fact]
    public async Task A_stop_on_another_device_does_not_wait_for_a_session_coming_back()
    {
        var written = new TaskCompletionSource();
        var announce = HoldTheRevivalBeforeItsAnnouncement(written);
        var other = new StreamSession { UserId = _accountId, UserProfileId = _profileId, MediaItemId = Guid.NewGuid(), ClientDeviceId = _otherDevice.Id };
        _repository.GetSessionAsync(other.Id).Returns(other);
        _repository.StopVideoSessionAsync(other.Id).Returns(true);

        var ping = PingAsync();
        await written.Task;
        await Manager().StopSessionAsync(other.Id).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        ping.IsCompleted.Should().BeFalse();
        await _webhooks.Received(1).StoppedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(other.Id)));
        announce.SetResult(AfterSilence.Revived);
        await ping;
    }

    [Fact]
    public async Task A_session_that_comes_back_while_the_sweep_announces_its_end_waits_and_starts_after_the_stop()
    {
        var swept = new TaskCompletionSource<List<Guid>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _repository.EndDeadSessionsAsync().Returns(swept.Task);
        _repository.RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == _swept.Id), Arg.Any<DateTime?>()).Returns(AfterSilence.Revived);

        var sweep = Manager().EndDeadSessionsAsync();
        var ping = PingAsync();

        ping.IsCompleted.Should().BeFalse();
        await _repository.DidNotReceive().RecordPingAfterSilenceAsync(Arg.Any<StreamPing>(), Arg.Any<DateTime?>());
        swept.SetResult([_swept.Id]);
        await Task.WhenAll(sweep, ping);

        Received.InOrder(() =>
        {
            _webhooks.StoppedAsync(Swept());
            _repository.RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == _swept.Id), Arg.Any<DateTime?>());
            _webhooks.StartedAsync(_swept.Id, Arg.Any<DateTime?>());
        });
    }

    [Fact]
    public async Task A_session_that_comes_back_paused_after_the_sweep_announces_its_start_and_pause_at_one_time_after_the_stop()
    {
        var swept = new TaskCompletionSource<List<Guid>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _repository.EndDeadSessionsAsync().Returns(swept.Task);
        _repository.RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == _swept.Id), Arg.Any<DateTime?>()).Returns(AfterSilence.Revived);
        var stoppedAt = DateTime.MinValue;
        _webhooks.StoppedAsync(Swept()).Returns(_ =>
        {
            stoppedAt = DateTime.UtcNow;
            return Task.CompletedTask;
        });

        var sweep = Manager().EndDeadSessionsAsync();
        var ping = Manager().PingSessionAsync(_swept.Id, _accountId, 1800, Duration, isPaused: true);
        swept.SetResult([_swept.Id]);
        await Task.WhenAll(sweep, ping);

        var startedAt = _webhooks.ReceivedCalls().Single(call => call.GetMethodInfo().Name == nameof(IPlaybackWebhooks.StartedAsync)).GetArguments()[1];
        var pausedAt = _webhooks.ReceivedCalls().Single(call => call.GetMethodInfo().Name == nameof(IPlaybackWebhooks.PauseChangedAsync)).GetArguments()[3];
        stoppedAt.Should().NotBe(DateTime.MinValue);
        startedAt.Should().BeOfType<DateTime>().Which.Should().BeOnOrAfter(stoppedAt);
        pausedAt.Should().Be(startedAt);
    }

    private Guid DeviceOnTheTitlesStripe()
    {
        var stripe = PlaybackAnnouncementGate.StripeOf(_profileId, _mediaId);
        while (true)
        {
            var id = Guid.NewGuid();
            if (PlaybackAnnouncementGate.StripeOf(id) == stripe) return id;
        }
    }

    [Fact]
    public async Task A_play_on_a_device_that_shares_its_title_s_stripe_takes_the_stripe_once_and_starts()
    {
        var device = new ClientDevice { Id = DeviceOnTheTitlesStripe(), DeviceId = "phone-2", LastIpAddress = "192.168.1.40", Location = ClientAddress.LocalNetwork };
        _repository.GetClientDeviceAsync("phone-2").Returns(device);

        await Manager().StartSessionAsync(_mediaId, "phone-2", _accountId, _profileId, MediaAccessFilter.Everything, 0)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await Manager().StartSessionAsync(_mediaId, "phone-2", _accountId, _profileId, MediaAccessFilter.Everything, 0)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        await _webhooks.Received(2).StartedAsync(Arg.Any<Guid>(), Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task A_session_coming_back_on_a_device_that_shares_its_title_s_stripe_takes_the_stripe_once()
    {
        _swept.ClientDeviceId = DeviceOnTheTitlesStripe();
        _repository.RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == _swept.Id), Arg.Any<DateTime?>()).Returns(AfterSilence.Revived);

        await PingAsync().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await PingAsync().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        await _webhooks.Received(2).StartedAsync(_swept.Id, Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task A_play_while_the_sweep_announces_its_ends_waits_and_starts_after_the_stop()
    {
        var swept = new TaskCompletionSource<List<Guid>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _repository.EndDeadSessionsAsync().Returns(swept.Task);

        var sweep = Manager().EndDeadSessionsAsync();
        var play = Manager().StartSessionAsync(_mediaId, DeviceId, _accountId, _profileId, MediaAccessFilter.Everything, 0);

        play.IsCompleted.Should().BeFalse();
        await _repository.DidNotReceive().EndActiveSessionsForDeviceAsync(Arg.Any<Guid>());
        await _repository.DidNotReceive().CreateSessionAsync(Arg.Any<StreamSession>());
        swept.SetResult([_swept.Id]);
        await Task.WhenAll(sweep, play);

        Received.InOrder(() =>
        {
            _webhooks.StoppedAsync(Swept());
            _repository.EndActiveSessionsForDeviceAsync(_device.Id);
            _repository.CreateSessionAsync(Arg.Is<StreamSession>(s => s.ClientDeviceId == _device.Id));
            _webhooks.StartedAsync(Arg.Is<Guid>(id => id != _swept.Id), Arg.Any<DateTime?>());
        });
    }

    [Fact]
    public async Task A_ping_to_a_quiet_session_that_may_not_go_on_ends_it_under_the_device_s_stripe_and_records_nothing()
    {
        var quiet = new StreamSession { UserId = _accountId, UserProfileId = _profileId, MediaItemId = _mediaId, ClientDeviceId = _device.Id };
        _repository.GetSessionAsync(quiet.Id).Returns(quiet);
        _repository.RecordPingAsync(Arg.Is<StreamPing>(p => p.SessionId == quiet.Id)).Returns((RecordedPing?)null);
        _repository.RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == quiet.Id), Arg.Any<DateTime?>()).Returns(AfterSilence.Ended);
        var stop = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopping = _announcements.ForDeviceAsync(_device.Id, () => stop.Task);

        var ping = Manager().PingSessionAsync(quiet.Id, _accountId, 2400, Duration, isPaused: false);

        ping.IsCompleted.Should().BeFalse();
        await _repository.DidNotReceive().RecordPingAfterSilenceAsync(Arg.Any<StreamPing>(), Arg.Any<DateTime?>());
        stop.SetResult(true);
        await Task.WhenAll(stopping, ping);

        await _webhooks.Received(1).StoppedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == quiet.Id));
        await _webhooks.DidNotReceiveWithAnyArgs().StartedAsync(default);
        await _webhooks.DidNotReceiveWithAnyArgs().PauseChangedAsync(default, default);
        await _repository.DidNotReceiveWithAnyArgs().UpdateUserMediaStateAsync(default, default, default, default, default, default, default, default, default);
    }

    [Fact]
    public async Task A_playing_ping_to_a_quiet_paused_session_that_may_go_on_records_and_announces_the_resume_at_the_ping()
    {
        var quiet = new StreamSession { UserId = _accountId, UserProfileId = _profileId, MediaItemId = _mediaId, ClientDeviceId = _device.Id, IsPaused = true };
        _repository.GetSessionAsync(quiet.Id).Returns(quiet);
        _repository.RecordPingAsync(Arg.Is<StreamPing>(p => p.SessionId == quiet.Id)).Returns((RecordedPing?)null);
        StreamPing? ping = null;
        _repository.RecordPingAfterSilenceAsync(Arg.Is<StreamPing>(p => p.SessionId == quiet.Id), Arg.Any<DateTime?>()).Returns(call =>
        {
            ping = call.Arg<StreamPing>();
            return Task.FromResult<AfterSilence?>(AfterSilence.WasPaused);
        });

        await Manager().PingSessionAsync(quiet.Id, _accountId, 2400, Duration, isPaused: false);

        ping.Should().NotBeNull();
        await _webhooks.Received(1).PauseChangedAsync(quiet.Id, Arg.Is(false), Arg.Any<HeldPause?>(), ping?.At);
        await _webhooks.DidNotReceiveWithAnyArgs().StartedAsync(default);
        await _webhooks.DidNotReceive().StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
        await _repository.Received(1).UpdateUserMediaStateAsync(_profileId, _mediaId, 2400, Duration, Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<bool>(), Arg.Any<PingMovement>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task Reading_what_is_playing_right_after_a_sweep_does_not_sweep_again()
    {
        _repository.GetNowPlayingSessionsAsync(Arg.Any<DateTime>()).Returns([]);

        await Manager().GetNowPlayingSessionsAsync();
        await Manager().GetNowPlayingSessionsAsync();
        await Manager().EndDeadSessionsAsync();

        await _repository.Received(2).EndDeadSessionsAsync();
        await _repository.Received(2).GetNowPlayingSessionsAsync(Arg.Any<DateTime>());
    }
}
