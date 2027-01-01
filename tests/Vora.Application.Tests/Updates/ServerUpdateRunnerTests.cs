using System.Linq.Expressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Backups;
using Vora.Application.Backups.ViewModels;
using Vora.Application.Books;
using Vora.Application.Iptv;
using Vora.Application.Maintenance;
using Vora.Application.Settings;
using Vora.Application.Settings.Schedules;
using Vora.Application.Streaming;
using Vora.Application.Tasks;
using Vora.Application.Tasks.ViewModels;
using Vora.Application.Updates;
using Vora.Application.Updates.ViewModels;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Streaming;
using Vora.Transcoding.Updates;

namespace Vora.Application.Tests.Updates;

public sealed class ServerUpdateRunnerTests : IDisposable
{
    private readonly UpdateTestKit _kit;
    private readonly FakeUpdateHost _host = new();
    private readonly IBackupManager _backups = Substitute.For<IBackupManager>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly IStreamRepository _streams = Substitute.For<IStreamRepository>();
    private readonly IIptvRepository _iptv = Substitute.For<IIptvRepository>();
    private readonly ITaskQueueManager _tasks = Substitute.For<ITaskQueueManager>();
    private readonly ITimeshiftCoordinator _live = Substitute.For<ITimeshiftCoordinator>();
    private readonly IReadingStateRepository _reading = Substitute.For<IReadingStateRepository>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly ServerSetting _saved = new();
    private readonly ServerUpdateRunner _runner;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ServerUpdateRunnerTests() : this(bundledDatabase: true)
    {
    }

    private ServerUpdateRunnerTests(bool bundledDatabase)
    {
        _kit = new UpdateTestKit(bundledDatabase);
        var size = Substitute.For<IDatabaseSizeReader>();
        size.GetSizeBytesAsync(Arg.Any<CancellationToken>()).Returns(2L * 1024 * 1024 * 1024);
        _backups.CreateBackupAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new BackupSummaryVM { FileName = "vora-backup.zip" });
        var services = new ServiceCollection().AddSingleton(size).AddSingleton(_backups).BuildServiceProvider();
        _runner = new ServerUpdateRunner(
            services.GetRequiredService<IServiceScopeFactory>(), _kit.HttpFactory, _kit.Install, new RunningServerVersion(UpdateTestKit.Running),
            _host, _kit.State, _notifier, _kit.Clock, NullLogger<ServerUpdateRunner>.Instance);
        _streams.GetProjectedActiveStreamsAsync(Arg.Any<TimeSpan>(), Arg.Any<Expression<Func<StreamSession, Guid>>>()).Returns(Task.FromResult<IEnumerable<Guid>>([]));
        _tasks.GetAllTasks().Returns([]);
        _settings.GetSettingsAsync().Returns(_ => _saved);
        _settings.GetSettingsForUpdateAsync().Returns(_ => _saved);
    }

    public void Dispose() => _kit.Dispose();

    private async Task<FoundUpdate> FoundAsync()
    {
        _kit.Release("1.6.0");
        var check = await _kit.Checker.CheckAsync(Ct);
        return check.Found ?? throw new InvalidOperationException(check.Problem);
    }

    private ServerUpdateManager Manager() =>
        new(_kit.Install, new RunningServerVersion(UpdateTestKit.Running), _kit.State, _kit.Checker, _runner, _host,
            new ServerActivity(_streams, _iptv, _tasks, _live, _reading, _kit.Clock), _settings, _notifier, new ScheduleViewer(_settings, Substitute.For<IViewerTimeZone>(), _kit.Clock));

    [Fact]
    public async Task An_update_copies_the_database_backs_up_downloads_then_hands_a_signed_request_to_the_update_service()
    {
        var update = await FoundAsync();

        var failure = await _runner.InstallAsync(update, Ct);

        failure.Should().BeNull();
        _host.Snapshots.Should().ContainSingle().Which.Should().Be(_kit.File("vora-1.5.0-20261216-200000.dump"));
        await _backups.Received(1).CreateBackupAsync("update", Arg.Any<CancellationToken>());
        File.ReadAllBytes(_kit.File("Vora-Server-Setup-1.6.0.exe")).Should().Equal(_kit.Installer("1.6.0"));
        UpdateRequest.Parse(File.ReadAllBytes(_kit.File(UpdateRequest.FileName))).Should().Be(new UpdateRequest("server", "1.6.0"));
        File.ReadAllBytes(_kit.File("update-manifest-server.json")).Should().Equal(update.ManifestBytes);
        File.ReadAllBytes(_kit.File("update-manifest-server.json.sig")).Should().Equal(update.Signature);
        UpdateAttempt.Read(_kit.Folder).Should().Be(new UpdateAttempt("1.5.0", "1.6.0", _kit.Clock.GetUtcNow()));
        _host.ServiceStarts.Should().Be(1);
        _kit.State.Progress?.Stage.Should().StartWith("Installing Vora 1.6.0");
    }

    [Fact]
    public async Task Too_little_free_space_changes_nothing()
    {
        var update = await FoundAsync();
        _host.Free = 1024L * 1024 * 1024;

        var failure = await _runner.InstallAsync(update, Ct);

        failure.Should().StartWith("The update needs about 3.0 GB free").And.EndWith("Nothing was changed.");
        _host.Snapshots.Should().BeEmpty();
        _host.ServiceStarts.Should().Be(0);
        File.Exists(_kit.File(UpdateRequest.FileName)).Should().BeFalse();
    }

    [Fact]
    public async Task No_database_copy_means_no_update()
    {
        var update = await FoundAsync();
        _host.SnapshotRefusal = "connection refused";

        var failure = await _runner.InstallAsync(update, Ct);

        failure.Should().Be("Copying the database failed, so nothing was changed: connection refused");
        await _backups.DidNotReceive().CreateBackupAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        File.Exists(_kit.File("Vora-Server-Setup-1.6.0.exe")).Should().BeFalse();
        _host.ServiceStarts.Should().Be(0);
    }

    [Fact]
    public async Task A_changed_installer_is_refused_before_the_service_is_started()
    {
        var update = await FoundAsync();
        _kit.GitHub.Files["/axufuris/VoraMediaServer/releases/download/v1.6.0/Vora-Server-Setup-1.6.0.exe"] = _kit.Installer("1.6.x");

        var failure = await _runner.InstallAsync(update, Ct);

        failure.Should().StartWith("The download was refused:");
        File.Exists(_kit.File(UpdateRequest.FileName)).Should().BeFalse();
        _host.ServiceStarts.Should().Be(0);
    }

    [Fact]
    public async Task Snapshots_and_installers_of_earlier_updates_are_cleared_but_the_running_versions_installer_is_kept()
    {
        var update = await FoundAsync();
        File.WriteAllText(_kit.File("vora-1.4.0-20261101-030000.dump"), "old");
        File.WriteAllText(_kit.File("Vora-Server-Setup-1.4.0.exe"), "old");
        File.WriteAllText(_kit.File("Vora-Server-Setup-1.5.0.exe"), "running");

        await _runner.InstallAsync(update, Ct);

        Directory.GetFiles(_kit.Folder).Select(Path.GetFileName).Should().BeEquivalentTo(
            "vora-1.5.0-20261216-200000.dump", "Vora-Server-Setup-1.5.0.exe", "Vora-Server-Setup-1.6.0.exe",
            "update-manifest-server.json", "update-manifest-server.json.sig", UpdateRequest.FileName, UpdateAttempt.FileName);
    }

    [Fact]
    public async Task A_database_of_its_own_is_not_copied()
    {
        using var own = new ServerUpdateRunnerTests(bundledDatabase: false);
        var update = await own.FoundAsync();

        var failure = await own._runner.InstallAsync(update, Ct);

        failure.Should().BeNull();
        own._host.Snapshots.Should().BeEmpty();
        await own._backups.Received(1).CreateBackupAsync("update", Arg.Any<CancellationToken>());
        own._host.ServiceStarts.Should().Be(1);
    }

    [Fact]
    public async Task Applying_while_something_plays_asks_first_and_says_what_is_running()
    {
        await FoundAsync();
        _streams.GetProjectedActiveStreamsAsync(Arg.Any<TimeSpan>(), Arg.Any<Expression<Func<StreamSession, Guid>>>()).Returns(Task.FromResult<IEnumerable<Guid>>([Guid.NewGuid()]));
        _iptv.GetRecordingNowCountAsync().Returns(2);
        _live.ActiveSessionCount.Returns(3);
        _tasks.GetAllTasks().Returns([new QueuedTaskVM { Status = "Running" }, new QueuedTaskVM { Status = "Pending" }]);

        var answer = await Manager().ApplyAsync(new ApplyServerUpdateRequest(), Ct);

        answer.Outcome.Should().Be(ServerUpdateOutcome.Busy);
        (answer.ActiveStreams, answer.LiveTvSessions, answer.Recordings, answer.RunningTasks).Should().Be((1, 3, 2, 1));
        await _iptv.DidNotReceive().GetRecordingsStartingBeforeCountAsync(Arg.Any<DateTime>(), Arg.Any<DateTime>());
        _kit.State.IsUpdating.Should().BeFalse();
    }

    [Fact]
    public async Task Applying_when_confirmed_starts_once()
    {
        await FoundAsync();
        _streams.GetProjectedActiveStreamsAsync(Arg.Any<TimeSpan>(), Arg.Any<Expression<Func<StreamSession, Guid>>>()).Returns(Task.FromResult<IEnumerable<Guid>>([Guid.NewGuid()]));
        using var hold = new ManualResetEventSlim();
        _host.HoldFreeSpaceCheck = hold;
        _host.Free = 0;
        var manager = Manager();

        var first = await manager.ApplyAsync(new ApplyServerUpdateRequest { ConfirmBusy = true }, Ct);
        var second = await manager.ApplyAsync(new ApplyServerUpdateRequest { ConfirmBusy = true }, Ct);

        first.Outcome.Should().Be(ServerUpdateOutcome.Started);
        second.Outcome.Should().Be(ServerUpdateOutcome.AlreadyUpdating);
        _kit.State.IsUpdating.Should().BeTrue();
        hold.Set();
        await WaitUntilAsync(() => !_kit.State.IsUpdating);
        _kit.State.Progress?.Failure.Should().EndWith("Nothing was changed.");
        _host.ServiceStarts.Should().Be(0);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(50, Ct);
        condition().Should().BeTrue();
    }

    [Fact]
    public async Task Applying_with_nothing_found_does_nothing()
    {
        var answer = await Manager().ApplyAsync(new ApplyServerUpdateRequest { ConfirmBusy = true }, Ct);

        answer.Outcome.Should().Be(ServerUpdateOutcome.NoUpdate);
        _kit.State.IsUpdating.Should().BeFalse();
    }

    [Fact]
    public async Task The_status_says_whether_the_last_update_reached_this_version()
    {
        File.WriteAllText(_kit.File(UpdateAttempt.FileName), """{ "from": "1.4.0", "to": "1.5.0", "at": "2026-12-01T03:00:00Z" }""");
        (await Manager().GetStatusAsync()).LastAttempt.Should().BeEquivalentTo(new ServerUpdateAttemptVM
        {
            From = "1.4.0", To = "1.5.0", At = new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.Zero), Succeeded = true
        });

        File.WriteAllText(_kit.File(UpdateAttempt.FileName), """{ "from": "1.5.0", "to": "1.6.0", "at": "2026-12-16T20:00:00Z" }""");
        (await Manager().GetStatusAsync()).LastAttempt?.Succeeded.Should().BeFalse();
    }
}
