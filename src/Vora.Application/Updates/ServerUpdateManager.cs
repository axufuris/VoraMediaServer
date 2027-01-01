using Vora.Application.Analysis;
using Vora.Application.Settings;
using Vora.Application.Settings.Schedules;
using Vora.Application.Updates.ViewModels;
using Vora.Domain.Entities.Settings;

namespace Vora.Application.Updates;

public interface IServerUpdateManager
{
    bool CanUpdate { get; }
    Task<ServerUpdateStatusVM> GetStatusAsync();
    Task<ServerUpdateStatusVM> CheckAsync(CancellationToken cancellationToken);
    Task<ServerUpdateApplyVM> ApplyAsync(ApplyServerUpdateRequest request, CancellationToken cancellationToken);
    Task<ServerUpdateStatusVM?> SaveAutomaticAsync(AutomaticUpdateSettingsRequest request);
}

public sealed class ServerUpdateManager(
    ServerInstall install,
    RunningServerVersion running,
    ServerUpdateState state,
    ServerUpdateChecker checker,
    ServerUpdateRunner runner,
    IServerUpdateHost host,
    IServerActivity activity,
    ISystemSettingsRepository settings,
    IClientNotifier notifier,
    IScheduleViewer schedules) : IServerUpdateManager
{
    public bool CanUpdate => install.CanUpdate;

    public async Task<ServerUpdateStatusVM> GetStatusAsync()
    {
        var check = state.LastCheck;
        var progress = state.Progress;
        var attempt = UpdateAttempt.Read(install.UpdatesFolder);
        return new ServerUpdateStatusVM
        {
            CurrentVersion = running.Version,
            AvailableVersion = check?.Found?.Version,
            ReleasePage = check?.Found?.ReleasePage,
            Notes = check?.Found?.Manifest.Notes,
            CheckedAt = check?.At,
            CheckProblem = check?.Problem,
            BundledDatabase = install.BundledDatabase,
            Updating = state.IsUpdating,
            Stage = progress?.Stage,
            Failure = progress?.Failure,
            LastAttempt = attempt is null ? null : new ServerUpdateAttemptVM
            {
                From = attempt.From,
                To = attempt.To,
                At = attempt.At,
                Succeeded = string.Equals(attempt.To, running.Version, StringComparison.Ordinal)
            },
            UpdateLogFolder = host.UpdateLogFolder,
            Automatic = Automatic(await settings.GetSettingsAsync(), await schedules.GetAsync())
        };
    }

    public async Task<ServerUpdateStatusVM> CheckAsync(CancellationToken cancellationToken)
    {
        if (!state.IsUpdating) await checker.CheckAsync(cancellationToken);
        return await GetStatusAsync();
    }

    public async Task<ServerUpdateApplyVM> ApplyAsync(ApplyServerUpdateRequest request, CancellationToken cancellationToken)
    {
        if (state.IsUpdating) return await AnswerAsync(ServerUpdateOutcome.AlreadyUpdating);
        if (state.LastCheck?.Found is not { } update) return await AnswerAsync(ServerUpdateOutcome.NoUpdate);

        var now = await activity.CountAsync(null);
        if (!request.ConfirmBusy && now.Busy)
        {
            var busy = await AnswerAsync(ServerUpdateOutcome.Busy);
            busy.ActiveStreams = now.ActiveStreams;
            busy.LiveTvSessions = now.LiveTvSessions;
            busy.Recordings = now.Recordings;
            busy.RunningTasks = now.RunningTasks;
            return busy;
        }

        return await AnswerAsync(runner.TryStart(update) ? ServerUpdateOutcome.Started : ServerUpdateOutcome.AlreadyUpdating);
    }

    public async Task<ServerUpdateStatusVM?> SaveAutomaticAsync(AutomaticUpdateSettingsRequest request)
    {
        if (AutomaticUpdateWindow.ParseClock(request.WindowStart) is not { } start
            || AutomaticUpdateWindow.ParseClock(request.WindowEnd) is not { } end
            || !new AutomaticUpdateWindow(start, end).IsValid)
        {
            return null;
        }

        var saved = await settings.GetSettingsForUpdateAsync();
        saved.AutomaticUpdatesEnabled = request.Enabled;
        var view = await schedules.GetAsync();
        if (Shown(saved, view) != new AutomaticUpdateWindow(start, end))
        {
            saved.AutomaticUpdateWindowStart = start;
            saved.AutomaticUpdateWindowEnd = end;
            saved.SetZone(ServerSchedules.AutomaticUpdates, view);
        }
        await settings.SaveChangesAsync();
        await notifier.NotifyServerUpdateChangedAsync();
        return await GetStatusAsync();
    }

    private static AutomaticUpdateWindow Shown(ServerSetting saved, ScheduleView view)
    {
        var zone = saved.TimeZonesBySchedule.GetValueOrDefault(ServerSchedules.AutomaticUpdates);
        return new AutomaticUpdateWindow(view.Show(saved.AutomaticUpdateWindowStart, zone).Time, view.Show(saved.AutomaticUpdateWindowEnd, zone).Time);
    }

    private AutomaticUpdateVM Automatic(ServerSetting saved, ScheduleView view)
    {
        var window = Shown(saved, view);
        var record = AutomaticUpdateRecord.Read(install.UpdatesFolder);
        return new AutomaticUpdateVM
        {
            Enabled = saved.AutomaticUpdatesEnabled,
            WindowStart = AutomaticUpdateWindow.Clock(window.Start),
            WindowEnd = AutomaticUpdateWindow.Clock(window.End),
            TimeZone = saved.ZoneOf(ServerSchedules.AutomaticUpdates).Id,
            LastAttempt = record is null ? null : new AutomaticUpdateAttemptVM
            {
                Version = record.Version,
                At = record.At,
                Outcome = OutcomeOf(record),
                Failure = record.ReachedBy(running.Version) ? null : record.Failure ?? FailureFromThisRun(record)
            }
        };
    }

    private AutomaticUpdateOutcome OutcomeOf(AutomaticUpdateRecord record)
    {
        if (record.ReachedBy(running.Version)) return AutomaticUpdateOutcome.Installed;
        return state.IsUpdating && state.Progress?.Version == record.Version ? AutomaticUpdateOutcome.Installing : AutomaticUpdateOutcome.Failed;
    }

    private string? FailureFromThisRun(AutomaticUpdateRecord record) =>
        state.Progress is { } progress && progress.Version == record.Version ? progress.Failure : null;

    private async Task<ServerUpdateApplyVM> AnswerAsync(ServerUpdateOutcome outcome) =>
        new() { Outcome = outcome, Status = await GetStatusAsync() };
}
