using Vora.Transcoding.Workers;

namespace Vora.Worker.Jobs;

internal interface IJobReports
{
    Task JobStartedAsync(JobStarted started, CancellationToken cancellationToken);

    Task JobProgressAsync(JobProgress progress, CancellationToken cancellationToken);

    Task JobExitedAsync(JobExited exited, CancellationToken cancellationToken);

    Task ListeningFailedAsync(ListeningFailed failed, CancellationToken cancellationToken);
}

internal interface IJobHost
{
    int RunningJobs { get; }

    void Accept(StartJob job, IJobReports reports);

    void Listen(StartListening job, IJobReports reports);

    Task<bool> SetPausedAsync(Guid jobId, bool paused);

    void Stop(Guid jobId);

    Task HandBackAllAsync();

    Task AbandonAllAsync();
}
