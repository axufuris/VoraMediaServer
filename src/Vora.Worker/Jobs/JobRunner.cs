using System.ComponentModel;
using System.Globalization;
using System.Net;
using Microsoft.Extensions.Logging;
using Vora.Application.Settings;
using Vora.Transcoding;
using Vora.Transcoding.Workers;

namespace Vora.Worker.Jobs;

internal sealed record JobRunnerSettings(
    Uri ServerUrl,
    IReadOnlyList<string> PathMappings,
    int MaxGpuTranscodes,
    int MaxCpuTranscodes,
    string TempDirectory,
    IReadOnlyList<HardwareAccelerator> Accelerators)
{
    public Uri ServerAddress(string path)
    {
        var root = new UriBuilder(ServerUrl)
        {
            Path = ServerUrl.AbsolutePath.TrimEnd('/') + "/",
            Query = string.Empty,
            Fragment = string.Empty
        }.Uri;
        return new Uri(root, path.TrimStart('/'));
    }

    public string JobDirectory(Guid jobId) => Path.Combine(TempDirectory, "jobs", jobId.ToString("N"));
}

internal sealed record JobTimings(TimeSpan Poll, TimeSpan UploadRetry, int FinalUploadAttempts, TimeSpan HandBackWithin, TimeSpan ReportWithin)
{
    public static JobTimings Default { get; } = new(
        TimeSpan.FromMilliseconds(200),
        TimeSpan.FromSeconds(1),
        5,
        TimeSpan.FromSeconds(20),
        TimeSpan.FromSeconds(10));
}

internal sealed class JobRunner(
    JobRunnerSettings settings,
    IJobProcesses processes,
    Func<HttpClient> openHttp,
    JobTimings timings,
    ILogger<JobRunner> logger,
    ISpeechProcess speech) : IJobHost
{
    public const string HttpClientName = "vora-server";

    private const int StderrLines = 20;
    private const int UploadBufferBytes = 81920;

    private enum UploadOutcome
    {
        Uploaded,
        Failed,
        Gone
    }

    private readonly Dictionary<Guid, RunningJob> _jobs = [];
    private readonly Lock _gate = new();
    private readonly BookListener _listener = new(settings, speech, openHttp, timings.ReportWithin, logger);
    private bool _draining;

    public int RunningJobs
    {
        get
        {
            lock (_gate) return _jobs.Values.Count(running => !running.Ending) + _listener.Running;
        }
    }

    public IReadOnlyList<Guid> JobIds
    {
        get
        {
            lock (_gate) return _jobs.Keys.ToList();
        }
    }

    public void Accept(StartJob job, IJobReports reports)
    {
        string? refusal;
        lock (_gate)
        {
            if (_jobs.ContainsKey(job.JobId)) return;
            refusal = _draining ? "this worker is shutting down" : null;
            if (refusal is null)
            {
                foreach (var superseded in _jobs.Values.Where(running => running.Job.MediaItemId == job.MediaItemId && !running.Ending).ToList())
                {
                    Halt(superseded, abandoned: false);
                }
                refusal = SlotRefusal(job);
            }

            if (refusal is null)
            {
                var running = new RunningJob(job, settings.JobDirectory(job.JobId), job.Hardware == JobHardware.GpuEncode);
                _jobs[job.JobId] = running;
                running.Completion = Task.Run(() => RunAsync(running, reports));
            }
        }

        if (refusal is not null)
        {
            logger.LogWarning("Handed back job {LaunchId} for {MediaItemId}: {Reason}.", job.LaunchId, job.MediaItemId, refusal);
            _ = ReportAsync(token => reports.JobExitedAsync(JobExited.HandBack(job.JobId, refusal), token), job.JobId);
        }
    }

    public void Listen(StartListening job, IJobReports reports) => _listener.Accept(job, reports);

    public async Task<bool> SetPausedAsync(Guid jobId, bool paused)
    {
        ITranscodeRun? run;
        lock (_gate) run = _jobs.TryGetValue(jobId, out var running) && !running.Ending ? running.Run : null;
        return run is not null && await run.SetPausedAsync(paused);
    }

    public void Stop(Guid jobId)
    {
        lock (_gate)
        {
            if (_jobs.TryGetValue(jobId, out var running)) Halt(running, abandoned: false);
        }
        _listener.Stop(jobId);
    }

    public Task HandBackAllAsync() => Task.WhenAll(HandBackTranscodesAsync(), _listener.HandBackAsync());

    public Task AbandonAllAsync() => Task.WhenAll(AbandonTranscodesAsync(), _listener.AbandonAsync());

    private async Task HandBackTranscodesAsync()
    {
        List<RunningJob> handingBack;
        lock (_gate)
        {
            _draining = true;
            handingBack = _jobs.Values.Where(running => !running.Ending).ToList();
            foreach (var running in handingBack)
            {
                running.HandingBack = true;
                running.Uploads.CancelAfter(timings.HandBackWithin);
            }
        }
        if (handingBack.Count == 0) return;

        logger.LogInformation("Handing {Count} running transcode(s) back to the server before stopping.", handingBack.Count);
        foreach (var running in handingBack) _ = Task.Run(running.Kill);
        await WaitForAsync(handingBack, timings.HandBackWithin + timings.ReportWithin);
    }

    private async Task AbandonTranscodesAsync()
    {
        List<RunningJob> abandoned;
        lock (_gate)
        {
            abandoned = _jobs.Values.ToList();
            foreach (var running in abandoned) Halt(running, abandoned: true);
        }
        if (abandoned.Count == 0) return;

        logger.LogInformation("Stopped {Count} running transcode(s): the server has moved them elsewhere.", abandoned.Count);
        await WaitForAsync(abandoned, timings.ReportWithin);
    }

    public static IReadOnlyList<string> FinishedSegments(string directory, Guid mediaItemId)
    {
        if (!Directory.Exists(directory)) return [];
        var prefix = $"{mediaItemId}_";
        return Directory.EnumerateFiles(directory, $"{prefix}*.ts")
            .Select(path => (Path: path, Index: SegmentIndex(Path.GetFileName(path), prefix)))
            .Where(segment => segment.Index >= 0)
            .OrderBy(segment => segment.Index)
            .Select(segment => segment.Path)
            .ToList();
    }

    public static bool HasValidFileNames(StartJob job)
    {
        var key = job.MediaItemId;
        return job.SegmentFileName == $"{key}_%d.ts" && job.PlaylistFileName == $"_ffmpeg_{key}.m3u8" && job.Launch.CutTimes is null
            || job.SegmentFileName == $"{key}_%d{SegmentFiles.UnfinishedSegmentExtension}" && job.PlaylistFileName == $"_ffmpeg_{key}.list" && job.Launch.CutTimes is not null;
    }

    private string? SlotRefusal(StartJob job)
    {
        bool onGpu = job.Hardware == JobHardware.GpuEncode;
        if (onGpu && settings.Accelerators.Count == 0) return "no GPU on this worker passed its tests";
        int inUse = _jobs.Values.Count(running => !running.Ending && running.OnGpu == onGpu);
        int slots = onGpu ? settings.MaxGpuTranscodes : settings.MaxCpuTranscodes;
        return inUse < slots ? null : $"no free {(onGpu ? "GPU" : "CPU")} slot ({inUse} of {slots} in use)";
    }

    private void Halt(RunningJob running, bool abandoned)
    {
        if (abandoned) running.Abandoned = true;
        if (running.Ending) return;
        running.Ending = true;
        running.Uploads.Cancel();
        _ = Task.Run(running.Kill);
    }

    private async Task RunAsync(RunningJob running, IJobReports reports)
    {
        var job = running.Job;
        JobExited outcome;
        try
        {
            outcome = await TranscodeAsync(running, reports);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Job {LaunchId} for {MediaItemId} failed.", job.LaunchId, job.MediaItemId);
            outcome = new JobExited(job.JobId, -1, ex.Message, false, false);
        }
        finally
        {
            lock (_gate) _jobs.Remove(job.JobId);
            running.Run?.Dispose();
            running.Uploads.Dispose();
            DeleteDirectory(running.Directory);
        }

        if (running.Abandoned) return;
        logger.LogInformation("Job {LaunchId} for {MediaItemId} ended: {Outcome}.", job.LaunchId, job.MediaItemId, Describe(outcome));
        await ReportAsync(token => reports.JobExitedAsync(outcome, token), job.JobId);
    }

    private async Task<JobExited> TranscodeAsync(RunningJob running, IJobReports reports)
    {
        var job = running.Job;
        if (!HasValidFileNames(job)) return new JobExited(job.JobId, -1, "The job's file names are not ones this worker writes.", false, false);

        var hardware = HardwareFor(job);
        if (job.Hardware == JobHardware.GpuEncode && hardware is null) return JobExited.HandBack(job.JobId, "no GPU on this worker passed its tests");

        Directory.CreateDirectory(running.Directory);
        var input = JobInputs.Resolve(job.Source, settings.PathMappings, JobInputs.SizeOnDisk, settings.ServerAddress);
        logger.LogInformation("Job {LaunchId} for {MediaItemId} from segment {Segment} on {Hardware}, reading {Input}.",
            job.LaunchId, job.MediaItemId, job.Launch.StartSegment, Describe(hardware), input.Description);

        var transcodeJob = new TranscodeJob(
            job.MediaItemId,
            input.Input,
            running.Directory,
            Path.Combine(running.Directory, job.SegmentFileName),
            Path.Combine(running.Directory, job.PlaylistFileName),
            job.Decision,
            job.Options,
            job.Launch,
            hardware);
        var run = processes.Prepare(transcodeJob, input.OverHttp ? job.Token : null);
        running.Run = run;

        var exited = new TaskCompletionSource<TranscodeExit>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            run.Start(new TranscodeCallbacks(
                reading => _ = ReportAsync(token => reports.JobProgressAsync(new JobProgress(job.JobId, reading.Fps, reading.Speed), token), job.JobId),
                exit => exited.TrySetResult(exit)));
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return new JobExited(job.JobId, -1, $"FFmpeg could not be started: {ex.Message}", false, false);
        }
        if (running.Ending || running.HandingBack) running.Kill();

        var started = new JobStarted(
            job.JobId,
            FfmpegJobProcesses.Redacted(run.Arguments, job.Token),
            hardware is null ? null : WorkerAccelerator.From(hardware.Accelerator),
            hardware?.Encode == true);
        await ReportAsync(token => reports.JobStartedAsync(started, token), job.JobId);

        using var http = openHttp();
        while (!exited.Task.IsCompleted && !running.Ending)
        {
            await UploadFinishedAsync(running, http, attempts: 1);
            await Task.WhenAny(exited.Task, Task.Delay(timings.Poll, running.Uploads.Token));
        }

        if (running.Ending)
        {
            var killed = await exited.Task.WaitAsync(timings.ReportWithin).ContinueWith(wait => wait.IsCompletedSuccessfully ? wait.Result.ExitCode : -1, TaskScheduler.Default);
            return new JobExited(job.JobId, killed, string.Empty, true, false);
        }

        var exit = await exited.Task;

        bool uploaded = await UploadFinishedAsync(running, http, timings.FinalUploadAttempts);
        if (running.HandingBack) return JobExited.HandBack(job.JobId, "the transcode worker is shutting down");
        if (running.Ending) return new JobExited(job.JobId, exit.ExitCode, string.Empty, true, false);
        if (!uploaded) return JobExited.HandBack(job.JobId, "finished segments could not be uploaded to the server");
        return new JobExited(job.JobId, exit.ExitCode, Tail(exit.Stderr), exit.Stopped, false);
    }

    private async Task<bool> UploadFinishedAsync(RunningJob running, HttpClient http, int attempts)
    {
        var job = running.Job;
        if (job.Launch.CutTimes is not null)
        {
            SegmentFiles.PublishFinishedSegments(running.Directory, Path.Combine(running.Directory, job.PlaylistFileName));
        }

        foreach (var segment in FinishedSegments(running.Directory, job.MediaItemId))
        {
            var outcome = await UploadAsync(running, http, segment, attempts);
            if (outcome == UploadOutcome.Uploaded) continue;
            if (outcome == UploadOutcome.Gone)
            {
                logger.LogInformation("The server no longer wants job {LaunchId} for {MediaItemId}; stopping it.", job.LaunchId, job.MediaItemId);
                lock (_gate) Halt(running, abandoned: false);
            }
            return false;
        }
        return true;
    }

    private async Task<UploadOutcome> UploadAsync(RunningJob running, HttpClient http, string path, int attempts)
    {
        var job = running.Job;
        var name = Path.GetFileName(path);
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            if (attempt > 1 && !await DelayAsync(timings.UploadRetry, running.Uploads.Token)) return UploadOutcome.Failed;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Put, settings.ServerAddress(WorkerProtocol.SegmentPath(job.JobId, name)));
                request.Headers.Add(WorkerProtocol.JobTokenHeader, job.Token);
                request.Content = new StreamContent(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, UploadBufferBytes, useAsync: true));
                using var response = await http.SendAsync(request, running.Uploads.Token);
                if (response.IsSuccessStatusCode)
                {
                    DeleteFile(path);
                    return UploadOutcome.Uploaded;
                }
                if (response.StatusCode == HttpStatusCode.NotFound) return UploadOutcome.Gone;

                logger.LogWarning("The server refused segment {Segment} of job {LaunchId}: HTTP {Status}.", name, job.LaunchId, (int)response.StatusCode);
                if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge) return UploadOutcome.Failed;
            }
            catch (OperationCanceledException)
            {
                return UploadOutcome.Failed;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                logger.LogWarning("Could not upload segment {Segment} of job {LaunchId}: {Reason}", name, job.LaunchId, ex.Message);
            }
        }
        return UploadOutcome.Failed;
    }

    private TranscodeHardware? HardwareFor(StartJob job)
    {
        if (job.Hardware == JobHardware.Cpu || settings.Accelerators.Count == 0) return null;

        var accelerator = job.Hardware == JobHardware.GpuEncode && PlaybackArguments.WantsHdr(job.Decision)
            ? settings.Accelerators.FirstOrDefault(candidate => candidate.EncodesHdr) ?? settings.Accelerators[0]
            : settings.Accelerators[0];
        return new TranscodeHardware(accelerator, Encode: job.Hardware == JobHardware.GpuEncode);
    }

    private async Task ReportAsync(Func<CancellationToken, Task> report, Guid jobId)
    {
        using var timeout = new CancellationTokenSource(timings.ReportWithin);
        try
        {
            await report(timeout.Token);
        }
        catch (Exception ex)
        {
            logger.LogDebug("Could not report job {JobId} to the server: {Reason}", jobId, ex.Message);
        }
    }

    private static async Task WaitForAsync(IReadOnlyList<RunningJob> jobs, TimeSpan within)
    {
        try
        {
            await Task.WhenAll(jobs.Select(running => running.Completion)).WaitAsync(within);
        }
        catch (TimeoutException)
        {
        }
    }

    private static async Task<bool> DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(delay, cancellationToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private static int SegmentIndex(string fileName, string prefix)
    {
        if (!fileName.StartsWith(prefix, StringComparison.Ordinal) || !fileName.EndsWith(".ts", StringComparison.Ordinal)) return -1;
        var number = fileName[prefix.Length..^3];
        return int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            && number == index.ToString(CultureInfo.InvariantCulture)
                ? index
                : -1;
    }

    private static string Describe(TranscodeHardware? hardware) => hardware switch
    {
        null => "the CPU",
        { Encode: true } => WorkerAccelerator.From(hardware.Accelerator).Describe(),
        _ => $"the CPU, decoding on {WorkerAccelerator.From(hardware.Accelerator).Describe()}"
    };

    private static string Describe(JobExited exited) => exited switch
    {
        { HandedBack: true } => $"handed back ({exited.StderrTail})",
        { Stopped: true } => "stopped by the server",
        { ExitCode: 0 } => "finished",
        _ => $"FFmpeg exited with code {exited.ExitCode}"
    };

    private static string Tail(string stderr) =>
        string.Join('\n', stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(StderrLines));

    private static void DeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void DeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed class RunningJob(StartJob job, string directory, bool onGpu)
    {
        private volatile ITranscodeRun? _run;
        private volatile bool _ending;
        private volatile bool _abandoned;
        private volatile bool _handingBack;

        public StartJob Job { get; } = job;

        public string Directory { get; } = directory;

        public bool OnGpu { get; } = onGpu;

        public CancellationTokenSource Uploads { get; } = new();

        public Task Completion { get; set; } = Task.CompletedTask;

        public ITranscodeRun? Run
        {
            get => _run;
            set => _run = value;
        }

        public bool Ending
        {
            get => _ending;
            set => _ending = value;
        }

        public bool Abandoned
        {
            get => _abandoned;
            set => _abandoned = value;
        }

        public bool HandingBack
        {
            get => _handingBack;
            set => _handingBack = value;
        }

        public void Kill()
        {
            try
            {
                Run?.Stop();
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
            {
            }
        }
    }
}
