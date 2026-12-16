using Vora.Application.Iptv;
using Vora.Application.Streaming;
using Vora.Application.Tasks;
using Vora.Application.Updates.ViewModels;

namespace Vora.Application.Updates;

public interface IServerUpdateManager
{
    bool CanUpdate { get; }
    ServerUpdateStatusVM GetStatus();
    Task<ServerUpdateStatusVM> CheckAsync(CancellationToken cancellationToken);
    Task<ServerUpdateApplyVM> ApplyAsync(ApplyServerUpdateRequest request, CancellationToken cancellationToken);
}

public sealed class ServerUpdateManager(
    ServerInstall install,
    RunningServerVersion running,
    ServerUpdateState state,
    ServerUpdateChecker checker,
    ServerUpdateRunner runner,
    IServerUpdateHost host,
    IStreamRepository streams,
    IIptvRepository iptv,
    ITaskQueueManager tasks) : IServerUpdateManager
{
    public static readonly TimeSpan PlayingWithin = TimeSpan.FromMinutes(2);

    public bool CanUpdate => install.CanUpdate;

    public ServerUpdateStatusVM GetStatus()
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
            UpdateLogFolder = host.UpdateLogFolder
        };
    }

    public async Task<ServerUpdateStatusVM> CheckAsync(CancellationToken cancellationToken)
    {
        if (!state.IsUpdating) await checker.CheckAsync(cancellationToken);
        return GetStatus();
    }

    public async Task<ServerUpdateApplyVM> ApplyAsync(ApplyServerUpdateRequest request, CancellationToken cancellationToken)
    {
        if (state.IsUpdating) return Answer(ServerUpdateOutcome.AlreadyUpdating);
        if (state.LastCheck?.Found is not { } update) return Answer(ServerUpdateOutcome.NoUpdate);

        var activeStreams = (await streams.GetProjectedActiveStreamsAsync(PlayingWithin, session => session.Id)).Count();
        var recordings = await iptv.GetRecordingNowCountAsync();
        var runningTasks = tasks.GetAllTasks().Count(task => task.Status is "Running" or "Cancelling");
        if (!request.ConfirmBusy && activeStreams + recordings + runningTasks > 0)
        {
            var busy = Answer(ServerUpdateOutcome.Busy);
            busy.ActiveStreams = activeStreams;
            busy.Recordings = recordings;
            busy.RunningTasks = runningTasks;
            return busy;
        }

        return Answer(runner.TryStart(update) ? ServerUpdateOutcome.Started : ServerUpdateOutcome.AlreadyUpdating);
    }

    private ServerUpdateApplyVM Answer(ServerUpdateOutcome outcome) => new() { Outcome = outcome, Status = GetStatus() };
}
