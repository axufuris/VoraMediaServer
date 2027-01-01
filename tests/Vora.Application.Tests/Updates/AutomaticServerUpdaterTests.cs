using System.Linq.Expressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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

namespace Vora.Application.Tests.Updates;

public sealed class AutomaticServerUpdaterTests : IDisposable
{
    private const string Chicago = "America/Chicago";
    private static readonly DateTimeOffset HalfPastThreeInChicago = new(2026, 12, 17, 9, 30, 0, TimeSpan.Zero);

    private readonly UpdateTestKit _kit = new();
    private readonly FakeUpdateHost _host = new();
    private readonly IStreamRepository _streams = Substitute.For<IStreamRepository>();
    private readonly IIptvRepository _iptv = Substitute.For<IIptvRepository>();
    private readonly ITaskQueueManager _tasks = Substitute.For<ITaskQueueManager>();
    private readonly ITimeshiftCoordinator _live = Substitute.For<ITimeshiftCoordinator>();
    private readonly IReadingStateRepository _reading = Substitute.For<IReadingStateRepository>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly IViewerTimeZone _viewer = Substitute.For<IViewerTimeZone>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly ServerSetting _saved = new() { AutomaticUpdatesEnabled = true, ScheduleTimeZone = Chicago };
    private readonly ListLogger _log = new();
    private readonly ServiceProvider _services;
    private readonly ServerUpdateRunner _runner;
    private readonly AutomaticServerUpdater _updater;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public AutomaticServerUpdaterTests()
    {
        var size = Substitute.For<IDatabaseSizeReader>();
        size.GetSizeBytesAsync(Arg.Any<CancellationToken>()).Returns(1024L);
        var backups = Substitute.For<IBackupManager>();
        backups.CreateBackupAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new BackupSummaryVM { FileName = "vora-backup.zip" });
        _streams.GetProjectedActiveStreamsAsync(Arg.Any<TimeSpan>(), Arg.Any<Expression<Func<StreamSession, Guid>>>()).Returns(Task.FromResult<IEnumerable<Guid>>([]));
        _tasks.GetAllTasks().Returns([]);
        _settings.GetSettingsAsync().Returns(_ => _saved);
        _services = new ServiceCollection()
            .AddSingleton(size)
            .AddSingleton(backups)
            .AddSingleton(_settings)
            .AddSingleton<IServerActivity>(new ServerActivity(_streams, _iptv, _tasks, _live, _reading, _kit.Clock))
            .BuildServiceProvider();
        var scopes = _services.GetRequiredService<IServiceScopeFactory>();
        _runner = new ServerUpdateRunner(
            scopes, _kit.HttpFactory, _kit.Install, new RunningServerVersion(UpdateTestKit.Running), _host, _kit.State, _notifier, _kit.Clock,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ServerUpdateRunner>.Instance);
        _updater = new AutomaticServerUpdater(
            scopes, _kit.Install, new RunningServerVersion(UpdateTestKit.Running), _kit.State, _runner, _kit.Clock, _log);
        _kit.Clock.Set(HalfPastThreeInChicago);
    }

    public void Dispose()
    {
        _services.Dispose();
        _kit.Dispose();
    }

    private async Task FindAsync(string version = "1.6.0")
    {
        _kit.Release(version);
        _kit.State.Record(new UpdateCheck(_kit.Clock.GetUtcNow(), null, null, null));
        var check = await _kit.Checker.CheckAsync(Ct);
        check.Found.Should().NotBeNull(check.Problem);
    }

    private ManualResetEventSlim HoldTheInstall()
    {
        var hold = new ManualResetEventSlim();
        _host.HoldFreeSpaceCheck = hold;
        _host.Free = 0;
        return hold;
    }

    private async Task WaitUntilIdleAsync()
    {
        for (var i = 0; i < 200 && _kit.State.IsUpdating; i++) await Task.Delay(50, Ct);
        _kit.State.IsUpdating.Should().BeFalse();
    }

    [Fact]
    public async Task Nothing_happens_while_automatic_updates_are_off()
    {
        _saved.AutomaticUpdatesEnabled = false;
        await FindAsync();

        var decision = await _updater.TickAsync(Ct);

        decision.Step.Should().Be(AutomaticUpdateStep.Off);
        _kit.State.IsUpdating.Should().BeFalse();
        _log.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task Inside_the_window_with_nothing_busy_it_starts_the_same_install_as_the_button_and_records_it()
    {
        await FindAsync();
        using var hold = HoldTheInstall();

        var decision = await _updater.TickAsync(Ct);

        decision.Should().Be(new AutomaticUpdateDecision(AutomaticUpdateStep.Started, "1.6.0"));
        _kit.State.IsUpdating.Should().BeTrue();
        AutomaticUpdateRecord.Read(_kit.Folder).Should().Be(new AutomaticUpdateRecord("1.6.0", HalfPastThreeInChicago, null));
        _log.Entries.Should().Contain("The automatic update window (03:00 to 05:00) is open.")
            .And.Contain("Installing Vora 1.6.0 automatically (running 1.5.0, window 03:00 to 05:00).");
        hold.Set();
        await WaitUntilIdleAsync();
    }

    [Fact]
    public async Task Outside_the_window_it_waits()
    {
        await FindAsync();
        _kit.Clock.Set(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));

        var decision = await _updater.TickAsync(Ct);

        decision.Step.Should().Be(AutomaticUpdateStep.OutsideWindow);
        _kit.State.IsUpdating.Should().BeFalse();
    }

    [Fact]
    public async Task The_window_is_read_in_the_servers_time_zone_not_utc()
    {
        await FindAsync();
        _kit.Clock.Set(new DateTimeOffset(2026, 12, 17, 3, 30, 0, TimeSpan.Zero));

        (await _updater.TickAsync(Ct)).Step.Should().Be(AutomaticUpdateStep.OutsideWindow);

        _saved.ScheduleTimeZone = "UTC";
        using var hold = HoldTheInstall();
        (await _updater.TickAsync(Ct)).Step.Should().Be(AutomaticUpdateStep.Started);
        hold.Set();
        await WaitUntilIdleAsync();
    }

    [Theory]
    [InlineData("23:30", true, "2026-12-16T23:00")]
    [InlineData("00:30", true, "2026-12-16T23:00")]
    [InlineData("00:59", true, "2026-12-16T23:00")]
    [InlineData("01:00", false, null)]
    [InlineData("22:59", false, null)]
    [InlineData("12:00", false, null)]
    public void A_window_can_cross_midnight(string time, bool open, string? openedAt)
    {
        var window = new AutomaticUpdateWindow(TimeSpan.FromHours(23), TimeSpan.FromHours(1));
        var day = time.StartsWith("23", StringComparison.Ordinal) || time.StartsWith("22", StringComparison.Ordinal) || time.StartsWith("12", StringComparison.Ordinal)
            ? new DateTime(2026, 12, 16)
            : new DateTime(2026, 12, 17);
        var local = day + TimeSpan.Parse(time, System.Globalization.CultureInfo.InvariantCulture);

        var opened = window.OpenedAt(local);

        (opened is not null).Should().Be(open);
        if (openedAt is not null) opened.Should().Be(DateTime.Parse(openedAt, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void A_window_says_how_long_it_has_left_and_refuses_an_empty_one()
    {
        var window = new AutomaticUpdateWindow(TimeSpan.FromHours(23), TimeSpan.FromHours(1));
        window.Length.Should().Be(TimeSpan.FromHours(2));
        window.Remaining(new DateTime(2026, 12, 17, 0, 15, 0)).Should().Be(TimeSpan.FromMinutes(45));
        window.Remaining(new DateTime(2026, 12, 17, 2, 0, 0)).Should().BeNull();

        var empty = new AutomaticUpdateWindow(TimeSpan.FromHours(3), TimeSpan.FromHours(3));
        empty.IsValid.Should().BeFalse();
        empty.OpenedAt(new DateTime(2026, 12, 17, 3, 0, 0)).Should().BeNull();
        AutomaticUpdateWindow.ParseClock("3:00").Should().BeNull();
        AutomaticUpdateWindow.ParseClock("24:00").Should().BeNull();
        AutomaticUpdateWindow.ParseClock("23:30").Should().Be(new TimeSpan(23, 30, 0));
    }

    [Fact]
    public async Task A_playing_stream_or_live_tv_session_makes_it_wait_and_say_why()
    {
        await FindAsync();
        _streams.GetProjectedActiveStreamsAsync(Arg.Any<TimeSpan>(), Arg.Any<Expression<Func<StreamSession, Guid>>>()).Returns(Task.FromResult<IEnumerable<Guid>>([Guid.NewGuid()]));
        _live.ActiveSessionCount.Returns(2);

        var decision = await _updater.TickAsync(Ct);
        await _updater.TickAsync(Ct);

        decision.Step.Should().Be(AutomaticUpdateStep.Busy);
        decision.Activity?.Describe().Should().Be("1 stream playing, 2 Live TV sessions");
        _kit.State.IsUpdating.Should().BeFalse();
        _log.Entries.Count(entry => entry == "The automatic update to Vora 1.6.0 is waiting: 1 stream playing, 2 Live TV sessions.").Should().Be(1);
    }

    [Fact]
    public async Task A_recording_in_progress_a_running_task_or_one_due_before_the_window_ends_plus_a_margin_makes_it_wait()
    {
        await FindAsync();
        _iptv.GetRecordingNowCountAsync().Returns(1);
        _tasks.GetAllTasks().Returns([new QueuedTaskVM { Status = "Running" }]);
        _iptv.GetRecordingsStartingBeforeCountAsync(Arg.Any<DateTime>(), Arg.Any<DateTime>()).Returns(2);

        var decision = await _updater.TickAsync(Ct);

        decision.Step.Should().Be(AutomaticUpdateStep.Busy);
        decision.Activity.Should().Be(new ServerActivityCounts(0, 0, 1, 1, 2));
        decision.Activity?.Describe().Should().Be("1 recording in progress, 1 task running, 2 recordings due to start");
        await _iptv.Received(1).GetRecordingsStartingBeforeCountAsync(
            HalfPastThreeInChicago.UtcDateTime, new DateTime(2026, 12, 17, 11, 0, 0, DateTimeKind.Utc) + AutomaticServerUpdater.RecordingMargin);
    }

    [Fact]
    public async Task Once_busy_until_the_window_closes_it_gives_up_for_the_day_and_tries_the_next_window()
    {
        await FindAsync();
        _live.ActiveSessionCount.Returns(1);
        (await _updater.TickAsync(Ct)).Step.Should().Be(AutomaticUpdateStep.Busy);

        _kit.Clock.Set(new DateTimeOffset(2026, 12, 17, 11, 0, 0, TimeSpan.Zero));
        (await _updater.TickAsync(Ct)).Step.Should().Be(AutomaticUpdateStep.OutsideWindow);
        _log.Entries.Should().Contain("The automatic update window (03:00 to 05:00) closed without installing Vora 1.6.0: 1 Live TV session. It tries again in the next window.");

        _live.ActiveSessionCount.Returns(0);
        _kit.Clock.Set(new DateTimeOffset(2026, 12, 18, 9, 5, 0, TimeSpan.Zero));
        using var hold = HoldTheInstall();
        (await _updater.TickAsync(Ct)).Step.Should().Be(AutomaticUpdateStep.Started);
        _log.Entries.Count(entry => entry == "The automatic update window (03:00 to 05:00) is open.").Should().Be(2);
        hold.Set();
        await WaitUntilIdleAsync();
    }

    [Fact]
    public async Task A_failed_automatic_install_is_recorded_and_that_version_is_not_tried_again()
    {
        await FindAsync();
        using var hold = HoldTheInstall();
        (await _updater.TickAsync(Ct)).Step.Should().Be(AutomaticUpdateStep.Started);
        hold.Set();
        await WaitUntilIdleAsync();

        var record = AutomaticUpdateRecord.Read(_kit.Folder);
        record?.Failure.Should().EndWith("Nothing was changed.");
        _kit.Clock.Set(HalfPastThreeInChicago.AddDays(1));
        (await _updater.TickAsync(Ct)).Should().Be(new AutomaticUpdateDecision(AutomaticUpdateStep.FailedBefore, "1.6.0"));
        _kit.State.IsUpdating.Should().BeFalse();

        await FindAsync("1.6.1");
        using var again = HoldTheInstall();
        (await _updater.TickAsync(Ct)).Should().Be(new AutomaticUpdateDecision(AutomaticUpdateStep.Started, "1.6.1"));
        again.Set();
        await WaitUntilIdleAsync();
    }

    [Fact]
    public async Task A_version_whose_installer_failed_after_the_hand_off_is_not_tried_again()
    {
        await FindAsync();
        await new UpdateAttempt("1.5.0", "1.6.0", HalfPastThreeInChicago.AddDays(-1)).WriteAsync(_kit.Folder, Ct);

        (await _updater.TickAsync(Ct)).Step.Should().Be(AutomaticUpdateStep.FailedBefore);
        _log.Entries.Should().ContainSingle(entry => entry.StartsWith("Vora 1.6.0 is not installed automatically", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_earlier_automatic_update_that_was_installed_does_not_hold_back_the_next()
    {
        await FindAsync();
        new AutomaticUpdateRecord("1.5.0", HalfPastThreeInChicago.AddDays(-30), null).Write(_kit.Folder);
        using var hold = HoldTheInstall();

        (await _updater.TickAsync(Ct)).Step.Should().Be(AutomaticUpdateStep.Started);
        hold.Set();
        await WaitUntilIdleAsync();
    }

    [Fact]
    public async Task It_never_starts_a_second_install()
    {
        await FindAsync();
        using var hold = HoldTheInstall();
        var manager = new ServerUpdateManager(
            _kit.Install, new RunningServerVersion(UpdateTestKit.Running), _kit.State, _kit.Checker, _runner, _host,
            _services.GetRequiredService<IServerActivity>(), _settings, _notifier, new ScheduleViewer(_settings, _viewer, _kit.Clock));

        (await manager.ApplyAsync(new ApplyServerUpdateRequest(), Ct)).Outcome.Should().Be(ServerUpdateOutcome.Started);
        (await _updater.TickAsync(Ct)).Step.Should().Be(AutomaticUpdateStep.AlreadyUpdating);
        AutomaticUpdateRecord.Read(_kit.Folder).Should().BeNull();

        hold.Set();
        await WaitUntilIdleAsync();
        using var second = HoldTheInstall();
        _kit.Clock.Set(HalfPastThreeInChicago.AddMinutes(5));
        (await _updater.TickAsync(Ct)).Step.Should().Be(AutomaticUpdateStep.Started);
        (await manager.ApplyAsync(new ApplyServerUpdateRequest { ConfirmBusy = true }, Ct)).Outcome.Should().Be(ServerUpdateOutcome.AlreadyUpdating);
        (await _updater.TickAsync(Ct)).Step.Should().Be(AutomaticUpdateStep.AlreadyUpdating);
        second.Set();
        await WaitUntilIdleAsync();
    }

    [Fact]
    public async Task The_card_shows_the_settings_and_how_the_last_automatic_attempt_went()
    {
        await FindAsync();
        var manager = new ServerUpdateManager(
            _kit.Install, new RunningServerVersion(UpdateTestKit.Running), _kit.State, _kit.Checker, _runner, _host,
            _services.GetRequiredService<IServerActivity>(), _settings, _notifier, new ScheduleViewer(_settings, _viewer, _kit.Clock));
        new AutomaticUpdateRecord("1.6.0", HalfPastThreeInChicago, "The download was refused: size").Write(_kit.Folder);

        var status = await manager.GetStatusAsync();

        status.Automatic.Should().BeEquivalentTo(new AutomaticUpdateVM
        {
            Enabled = true,
            WindowStart = "03:00",
            WindowEnd = "05:00",
            TimeZone = Chicago,
            LastAttempt = new AutomaticUpdateAttemptVM
            {
                Version = "1.6.0", At = HalfPastThreeInChicago, Outcome = AutomaticUpdateOutcome.Failed, Failure = "The download was refused: size"
            }
        });

        new AutomaticUpdateRecord("1.5.0", HalfPastThreeInChicago, null).Write(_kit.Folder);
        (await manager.GetStatusAsync()).Automatic.LastAttempt?.Outcome.Should().Be(AutomaticUpdateOutcome.Installed);
    }

    [Fact]
    public async Task Saving_the_settings_keeps_a_valid_window_and_refuses_a_bad_one()
    {
        _settings.GetSettingsForUpdateAsync().Returns(_ => _saved);
        var manager = new ServerUpdateManager(
            _kit.Install, new RunningServerVersion(UpdateTestKit.Running), _kit.State, _kit.Checker, _runner, _host,
            _services.GetRequiredService<IServerActivity>(), _settings, _notifier, new ScheduleViewer(_settings, _viewer, _kit.Clock));

        var saved = await manager.SaveAutomaticAsync(new AutomaticUpdateSettingsRequest { Enabled = false, WindowStart = "23:30", WindowEnd = "01:15" });

        saved?.Automatic.Should().BeEquivalentTo(new AutomaticUpdateVM { Enabled = false, WindowStart = "23:30", WindowEnd = "01:15", TimeZone = Chicago });
        await _settings.Received(1).SaveChangesAsync();
        await _notifier.Received(1).NotifyServerUpdateChangedAsync();

        (await manager.SaveAutomaticAsync(new AutomaticUpdateSettingsRequest { Enabled = true, WindowStart = "04:00", WindowEnd = "04:00" })).Should().BeNull();
        (await manager.SaveAutomaticAsync(new AutomaticUpdateSettingsRequest { Enabled = true, WindowStart = "late", WindowEnd = "04:00" })).Should().BeNull();
        _saved.AutomaticUpdatesEnabled.Should().BeFalse();
        await _settings.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task The_window_is_shown_and_saved_in_the_admins_own_time_zone()
    {
        _settings.GetSettingsForUpdateAsync().Returns(_ => _saved);
        _viewer.Zone.Returns(TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));
        var manager = new ServerUpdateManager(
            _kit.Install, new RunningServerVersion(UpdateTestKit.Running), _kit.State, _kit.Checker, _runner, _host,
            _services.GetRequiredService<IServerActivity>(), _settings, _notifier, new ScheduleViewer(_settings, _viewer, _kit.Clock));

        (await manager.GetStatusAsync()).Automatic.Should().BeEquivalentTo(new { WindowStart = "04:00", WindowEnd = "06:00", TimeZone = Chicago });

        await manager.SaveAutomaticAsync(new AutomaticUpdateSettingsRequest { Enabled = true, WindowStart = "04:00", WindowEnd = "06:00" });
        _saved.Should().BeEquivalentTo(new { AutomaticUpdateWindowStart = TimeSpan.FromHours(3), AutomaticUpdateWindowEnd = TimeSpan.FromHours(5) });
        _saved.TimeZonesBySchedule.Should().BeEmpty();

        // 03:30 in Chicago is 04:30 in New York: too early for a window that opens at 5 there.
        await manager.SaveAutomaticAsync(new AutomaticUpdateSettingsRequest { Enabled = true, WindowStart = "05:00", WindowEnd = "06:00" });
        _saved.ZoneOf(ServerSchedules.AutomaticUpdates).Id.Should().Be("America/New_York");
        (await _updater.TickAsync(Ct)).Step.Should().Be(AutomaticUpdateStep.OutsideWindow);
    }

    private sealed class ListLogger : ILogger<AutomaticServerUpdater>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Entries) Entries.Add(formatter(state, exception));
        }
    }
}
