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
    private readonly DvrRecordingService _service;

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
            .BuildServiceProvider();
        _service = new DvrRecordingService(services, Substitute.For<ITunerRegistry>(), Substitute.For<ILiveInputResolver>(),
            Options.Create(new StoragePathsOptions()), NullLogger<DvrRecordingService>.Instance);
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
            OutputFilePath = Path.Combine(_folder, "recording.ts")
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
                session.ErrorMessage = call.ArgAt<string?>(3);
            });
        return session;
    }

    [Fact]
    public async Task What_was_recorded_before_the_restart_is_kept()
    {
        var session = Interrupted(KeptSize);

        await _service.StopRecordingAsync(session.Id);

        session.Status.Should().Be(IptvRecordingSessionStatus.Completed);
        File.Exists(session.OutputFilePath).Should().BeTrue();
        await _dvrManager.Received(1).EnforceRetentionPolicyAsync(session.ScheduleId);
        await _notifier.Received(1).NotifyDvrSessionsUpdatedAsync();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1024L)]
    public async Task One_with_too_little_recorded_fails_once_its_end_has_passed(long? recordedBytes)
    {
        var session = Interrupted(recordedBytes);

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
}
