using Microsoft.Extensions.Logging;
using Vora.Application.Workers;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;
using Vora.Transcoding.Workers;

namespace Vora.Infrastructure.Workers;

internal sealed class WorkerTranscodeExecutor(
    WorkerPlacementChoice choice,
    int launchId,
    IWorkerJobs jobs,
    IWorkerChannel channel,
    ILogger logger) : ITranscodeExecutor
{
    public ITranscodeRun Prepare(TranscodeJob job) => new WorkerTranscodeRun(choice, launchId, job, jobs, channel, logger);
}

internal sealed class WorkerTranscodeRun(
    WorkerPlacementChoice choice,
    int launchId,
    TranscodeJob job,
    IWorkerJobs jobs,
    IWorkerChannel channel,
    ILogger logger) : ITranscodeRun, IWorkerJobListener
{
    private static readonly TimeSpan ControlTimeout = TimeSpan.FromSeconds(5);

    private TranscodeCallbacks? _callbacks;
    private IReadOnlyList<string> _arguments = [];
    private volatile bool _stopping;
    private int _exitReported;

    public Guid JobId { get; } = Guid.NewGuid();

    public ConnectedWorker Worker => choice.Worker;

    public IReadOnlyList<string> Arguments => Volatile.Read(ref _arguments);

    public bool HasExited => Volatile.Read(ref _exitReported) == 1;

    public TranscodeExit? Exit { get; private set; }

    public void Start(TranscodeCallbacks callbacks)
    {
        _callbacks = callbacks;
        var token = jobs.Begin(new WorkerJobSpec(
            JobId,
            choice.Worker,
            choice.Slot,
            job.MediaItemId,
            job.TargetDir,
            job.SourceFile,
            job.Launch.StartSegment,
            this));
        if (token is null)
        {
            ReportExit(JobExited.HandBack(JobId, $"transcode worker {choice.Worker.Name} is no longer connected"));
            return;
        }

        var message = new StartJob(
            JobId,
            launchId,
            job.MediaItemId,
            job.Decision,
            job.Options,
            job.Launch,
            Path.GetFileName(job.SegmentPattern),
            Path.GetFileName(job.InternalPlaylistPath),
            new JobInput(job.SourceFile, SizeOf(job.SourceFile), WorkerProtocol.SourcePath(JobId)),
            choice.Hardware,
            token);
        _ = SendStartAsync(message);
    }

    public async Task<bool> SetPausedAsync(bool paused)
    {
        if (_stopping || HasExited) return false;
        using var timeout = new CancellationTokenSource(ControlTimeout);
        try
        {
            return await channel.SetPausedAsync(choice.Worker.ConnectionId, JobId, paused, timeout.Token);
        }
        catch (Exception ex)
        {
            logger.LogDebug("Could not {Action} the transcode of {MediaItemId} on transcode worker {Worker}: {Reason}",
                paused ? "pause" : "resume", job.MediaItemId, choice.Worker.Name, ex.Message);
            return false;
        }
    }

    public void Stop()
    {
        _stopping = true;
        if (jobs.End(JobId)) _ = SendStopAsync();
        ReportExit(new JobExited(JobId, -1, string.Empty, Stopped: true, HandedBack: false));
    }

    public void Dispose() => jobs.End(JobId);

    public void Started(JobStarted started)
    {
        Volatile.Write(ref _arguments, started.Arguments ?? []);
        _callbacks?.Started?.Invoke(new TranscodeStarted(Arguments, Describe(started)));
    }

    public void Progressed(JobProgress progress) => _callbacks?.Progress(new TranscodeProgressReading(progress.Fps, progress.Speed));

    public void Exited(JobExited exited) => ReportExit(exited);

    private void ReportExit(JobExited exited)
    {
        if (Interlocked.Exchange(ref _exitReported, 1) == 1) return;
        var stderr = exited.StderrTail ?? string.Empty;
        var exit = new TranscodeExit(exited.ExitCode, () => _stopping || exited.Stopped, () => stderr, exited.HandedBack);
        Exit = exit;
        _callbacks?.Exited(exit);
    }

    private async Task SendStartAsync(StartJob message)
    {
        try
        {
            await channel.StartJobAsync(choice.Worker.ConnectionId, message, CancellationToken.None);
        }
        catch (Exception ex)
        {
            if (jobs.End(JobId)) ReportExit(JobExited.HandBack(JobId, $"the job could not be sent to transcode worker {choice.Worker.Name}: {ex.Message}"));
        }
    }

    private async Task SendStopAsync()
    {
        try
        {
            await channel.StopJobAsync(choice.Worker.ConnectionId, JobId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogDebug("Could not tell transcode worker {Worker} to stop the transcode of {MediaItemId}: {Reason}", choice.Worker.Name, job.MediaItemId, ex.Message);
        }
    }

    private static string Describe(JobStarted started) => started.Accelerator switch
    {
        null => "the CPU",
        { } accelerator when started.EncodesOnGpu => accelerator.Describe(),
        { } accelerator => $"the CPU, decoding on {accelerator.Describe()}"
    };

    private static long SizeOf(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return -1;
        }
    }
}
