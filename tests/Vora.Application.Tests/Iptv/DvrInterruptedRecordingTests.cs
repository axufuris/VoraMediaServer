using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Iptv;
using Vora.Application.Notifications;
using Vora.Application.Settings;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Iptv;

public sealed class DvrInterruptedRecordingTests : IDisposable
{
    private const long KeptSize = 6 * 1024 * 1024;

    private readonly string _folder = Directory.CreateTempSubdirectory("vora-dvr-").FullName;
    private readonly IIptvRepository _repo = Substitute.For<IIptvRepository>();
    private readonly IDvrManager _dvrManager = Substitute.For<IDvrManager>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly IAdminNotificationManager _alerts = Substitute.For<IAdminNotificationManager>();
    private readonly ITunerRegistry _tuners = Substitute.For<ITunerRegistry>();
    private readonly IIptvUpstreamResolver _upstreams = Substitute.For<IIptvUpstreamResolver>();
    private readonly ManualClock _clock = new();
    private readonly DvrRecordingService _service;

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    public DvrInterruptedRecordingTests()
    {
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting { DvrNotifyOnFailure = true });
        var services = new ServiceCollection()
            .AddSingleton(_repo)
            .AddSingleton(_dvrManager)
            .AddSingleton(_notifier)
            .AddSingleton(_alerts)
            .AddSingleton(settings)
            .AddSingleton(_upstreams)
            .BuildServiceProvider();
        _service = new DvrRecordingService(services, _tuners, Substitute.For<ILiveInputResolver>(),
            Options.Create(new StoragePathsOptions()), NullLogger<DvrRecordingService>.Instance, _clock);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private IptvRecordingSession Interrupted(long? recordedBytes, IptvRecordingSessionStatus status = IptvRecordingSessionStatus.Recording)
    {
        var session = new IptvRecordingSession
        {
            Id = Guid.NewGuid(),
            ScheduleId = Guid.NewGuid(),
            Title = "Star Trek Into Darkness",
            Status = status,
            OutputFilePath = Path.Combine(_folder, "recording.ts"),
            EndTime = DateTime.UtcNow.AddHours(1),
            Schedule = new IptvRecordingSchedule { Channel = new IptvChannel { ExternalChannelId = "news", Name = "News", StreamUrl = "https://example.test/news" } }
        };
        if (recordedBytes is { } length)
        {
            using var file = File.Create(session.OutputFilePath);
            file.SetLength(length);
        }

        _repo.GetSessionByIdAsync(session.Id).Returns(session);
        _repo.When(r => r.UpdateSessionStatusAsync(session.Id, Arg.Any<IptvRecordingSessionStatus>(), Arg.Any<string?>(), Arg.Any<string?>()))
            .Do(call =>
            {
                session.Status = call.Arg<IptvRecordingSessionStatus>();
                session.ErrorMessage = call.ArgAt<string?>(3) ?? session.ErrorMessage;
            });
        return session;
    }

    [Fact]
    public async Task What_was_recorded_before_the_restart_is_kept()
    {
        var session = Interrupted(KeptSize);

        await _service.StopRecordingAsync(session.Id);

        session.Status.Should().Be(IptvRecordingSessionStatus.Completed);
        session.ErrorMessage.Should().Be(DvrRecordingService.CutShortReason);
        File.Exists(session.OutputFilePath).Should().BeTrue();
        await _dvrManager.Received(1).EnforceRetentionPolicyAsync(session.ScheduleId);
        await _notifier.Received(1).NotifyDvrSessionsUpdatedAsync();
    }

    [Fact]
    public async Task One_with_too_little_recorded_fails_once_its_end_has_passed()
    {
        var session = Interrupted(1024);

        await _service.StopRecordingAsync(session.Id);

        session.Status.Should().Be(IptvRecordingSessionStatus.Failed);
        session.ErrorMessage.Should().Be(DvrRecordingService.InterruptedReason);
        await _alerts.Received(1).RaiseAsync(AdminNotificationSeverity.Error, Arg.Any<string>(), DvrRecordingService.InterruptedReason, Arg.Any<string?>());
    }

    [Fact]
    public async Task One_without_a_file_path_fails_too()
    {
        var session = Interrupted(null);
        session.OutputFilePath = null;

        await _service.StopRecordingAsync(session.Id);

        session.Status.Should().Be(IptvRecordingSessionStatus.Failed);
    }

    [Fact]
    public async Task A_viewer_stopping_one_with_too_little_recorded_cancels_it_without_an_alert()
    {
        var session = Interrupted(1024);

        await _service.StopEarlyAsync(session.Id);

        session.Status.Should().Be(IptvRecordingSessionStatus.Cancelled);
        File.Exists(session.OutputFilePath).Should().BeFalse();
        _alerts.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task A_recording_that_already_finished_is_left_alone()
    {
        var session = Interrupted(KeptSize, IptvRecordingSessionStatus.PostProcessing);

        await _service.StopRecordingAsync(session.Id);

        session.Status.Should().Be(IptvRecordingSessionStatus.PostProcessing);
        _notifier.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Two_stops_at_once_settle_it_once()
    {
        var session = Interrupted(KeptSize);

        var read = new TaskCompletionSource<IptvRecordingSession?>();
        _repo.GetSessionByIdAsync(session.Id).Returns(read.Task);

        var scheduler = _service.StopRecordingAsync(session.Id);
        var viewer = _service.StopEarlyAsync(session.Id);
        viewer.IsCompleted.Should().BeFalse();
        read.SetResult(session);
        await Task.WhenAll(scheduler, viewer);

        session.Status.Should().Be(IptvRecordingSessionStatus.Completed);
        await _dvrManager.Received(1).EnforceRetentionPolicyAsync(session.ScheduleId);
    }

    [Fact]
    public async Task A_recordings_folder_that_is_not_connected_yet_is_waited_for()
    {
        var session = Interrupted(KeptSize);
        var connected = session.OutputFilePath;
        session.OutputFilePath = Path.Combine(_folder, "share", "recording.ts");

        await _service.StopRecordingAsync(session.Id);
        _clock.Advance(TimeSpan.FromHours(5));
        await _service.StopRecordingAsync(session.Id);

        session.Status.Should().Be(IptvRecordingSessionStatus.Recording);
        _alerts.ReceivedCalls().Should().BeEmpty();

        session.OutputFilePath = connected;
        await _service.StopRecordingAsync(session.Id);

        session.Status.Should().Be(IptvRecordingSessionStatus.Completed);
    }

    [Fact]
    public async Task A_file_missing_from_a_folder_that_is_there_fails_after_an_hour()
    {
        var session = Interrupted(null);

        await _service.StopRecordingAsync(session.Id);
        _clock.Advance(TimeSpan.FromMinutes(59));
        await _service.StopRecordingAsync(session.Id);
        session.Status.Should().Be(IptvRecordingSessionStatus.Recording);

        _clock.Advance(TimeSpan.FromMinutes(1));
        await _service.StopRecordingAsync(session.Id);

        session.Status.Should().Be(IptvRecordingSessionStatus.Failed);
        session.ErrorMessage.Should().Be(DvrRecordingService.InterruptedReason);
    }

    [Fact]
    public async Task A_viewer_stopping_one_whose_folder_is_not_connected_does_not_wait()
    {
        var session = Interrupted(null);
        session.OutputFilePath = Path.Combine(_folder, "share", "recording.ts");

        await _service.StopEarlyAsync(session.Id);

        session.Status.Should().Be(IptvRecordingSessionStatus.Cancelled);
    }

    [Fact]
    public async Task One_a_viewer_stops_leaves_the_older_episodes_alone()
    {
        var session = Interrupted(KeptSize);

        await _service.StopEarlyAsync(session.Id);

        session.Status.Should().Be(IptvRecordingSessionStatus.Completed);
        await _dvrManager.DidNotReceive().EnforceRetentionPolicyAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task One_that_cannot_go_on_yet_keeps_its_recording_and_can_still_be_stopped()
    {
        var session = Interrupted(KeptSize);

        await _service.ResumeRecordingAsync(session.Id);

        _tuners.ReceivedWithAnyArgs(1).TryAcquire(default, default, string.Empty, default);
        session.Status.Should().Be(IptvRecordingSessionStatus.Recording);
        session.ErrorMessage.Should().BeNull();

        await _service.StopEarlyAsync(session.Id);

        session.Status.Should().Be(IptvRecordingSessionStatus.Completed);
    }

    [Fact]
    public async Task A_provider_that_cannot_be_reached_yet_does_not_fail_it()
    {
        var session = Interrupted(KeptSize);
        _upstreams.Resolve(Arg.Any<IptvPlaylist?>(), Arg.Any<IptvChannel>()).Returns(_ => throw new IptvSourceException("down"));

        await _service.ResumeRecordingAsync(session.Id);

        session.Status.Should().Be(IptvRecordingSessionStatus.Recording);
    }

    [Fact]
    public async Task A_stop_while_it_is_getting_ready_to_go_on_is_kept()
    {
        var session = Interrupted(KeptSize);
        var limit = new TaskCompletionSource<int>();
        _repo.GetConnectionLimitAsync(Arg.Any<Guid>()).Returns(limit.Task);

        var resume = _service.ResumeRecordingAsync(session.Id);
        var stop = _service.StopEarlyAsync(session.Id);
        stop.IsCompleted.Should().BeFalse();
        limit.SetResult(1);
        await Task.WhenAll(resume, stop);

        session.Status.Should().Be(IptvRecordingSessionStatus.Completed);
    }

    [Theory]
    [InlineData(IptvRecordingSessionStatus.Completed)]
    [InlineData(IptvRecordingSessionStatus.Cancelled)]
    public async Task One_that_was_settled_is_not_recorded_again(IptvRecordingSessionStatus status)
    {
        var session = Interrupted(KeptSize, status);
        _tuners.TryAcquire(default, default, string.Empty, default).ReturnsForAnyArgs(true);

        await _service.ResumeRecordingAsync(session.Id);

        session.Status.Should().Be(status);
        _tuners.DidNotReceiveWithAnyArgs().TryAcquire(default, default, string.Empty, default);
    }
}
