using System.Collections.Concurrent;
using System.Net;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;
using Vora.Transcoding.Workers;
using Vora.Worker.Jobs;

namespace Vora.Worker.Tests.Jobs;

internal sealed class EventLog
{
    private readonly ConcurrentQueue<string> _events = new();

    public void Add(string entry) => _events.Enqueue(entry);

    public IReadOnlyList<string> Entries => _events.ToList();
}

internal sealed record Script(int Segments, int ExitCode = 0, bool RunsUntilStopped = false, string Stderr = "");

internal sealed class ScriptedProcesses(Func<TranscodeJob, Script> scriptFor) : IJobProcesses
{
    private readonly ConcurrentQueue<(TranscodeJob Job, string? Token)> _prepared = new();
    private readonly ConcurrentQueue<ScriptedRun> _runs = new();

    public IReadOnlyList<(TranscodeJob Job, string? Token)> Prepared => _prepared.ToList();

    public IReadOnlyList<ScriptedRun> Runs => _runs.ToList();

    public ITranscodeRun Prepare(TranscodeJob job, string? sourceToken)
    {
        _prepared.Enqueue((job, sourceToken));
        var run = new ScriptedRun(job, sourceToken, scriptFor(job));
        _runs.Enqueue(run);
        return run;
    }
}

internal sealed class ScriptedRun(TranscodeJob job, string? token, Script script) : ITranscodeRun
{
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _exited;

    public TranscodeJob Job { get; } = job;

    public bool Paused { get; private set; }

    public bool WasStopped => _stopped.Task.IsCompleted;

    public IReadOnlyList<string> Arguments { get; } = token is null
        ? ["-i", job.SourceFile, job.SegmentPattern]
        : ["-headers", $"{WorkerProtocol.JobTokenHeader}: {token}\r\n", "-i", job.SourceFile, job.SegmentPattern];

    public bool HasExited => Volatile.Read(ref _exited) == 1;

    public TranscodeExit? Exit { get; private set; }

    public void Start(TranscodeCallbacks callbacks) => _ = Task.Run(() => PlayAsync(callbacks));

    public Task<bool> SetPausedAsync(bool paused)
    {
        Paused = paused;
        return Task.FromResult(!HasExited);
    }

    public void Stop() => _stopped.TrySetResult();

    public void Dispose()
    {
    }

    private async Task PlayAsync(TranscodeCallbacks callbacks)
    {
        var keyframes = Job.Launch.CutTimes is not null;
        for (var i = 0; i < script.Segments && !WasStopped; i++)
        {
            var segment = Job.Launch.StartSegment + i;
            var path = Job.SegmentPattern.Replace("%d", segment.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            if (keyframes)
            {
                await File.WriteAllBytesAsync(path, [(byte)segment, 1, 2, 3]);
                await File.AppendAllTextAsync(Job.InternalPlaylistPath, Path.GetFileName(path) + "\n");
            }
            else
            {
                await File.WriteAllBytesAsync(path + ".tmp", [(byte)segment, 1, 2, 3]);
                File.Move(path + ".tmp", path);
            }
            callbacks.Progress(new TranscodeProgressReading(100 + i, 4));
            await Task.Delay(15);
        }

        if (script.RunsUntilStopped) await _stopped.Task;
        Report(callbacks, WasStopped ? 255 : script.ExitCode);
    }

    private void Report(TranscodeCallbacks callbacks, int exitCode)
    {
        if (Interlocked.Exchange(ref _exited, 1) == 1) return;
        var exit = new TranscodeExit(exitCode, () => WasStopped, () => script.Stderr);
        Exit = exit;
        callbacks.Exited(exit);
    }
}

internal sealed class RecordingReports(EventLog log) : IJobReports
{
    private readonly ConcurrentQueue<object> _messages = new();

    public IReadOnlyList<object> Messages => _messages.ToList();

    public IReadOnlyList<T> Of<T>() => _messages.OfType<T>().ToList();

    public Task JobStartedAsync(JobStarted started, CancellationToken cancellationToken)
    {
        _messages.Enqueue(started);
        log.Add("started");
        return Task.CompletedTask;
    }

    public Task JobProgressAsync(JobProgress progress, CancellationToken cancellationToken)
    {
        _messages.Enqueue(progress);
        return Task.CompletedTask;
    }

    public Task JobExitedAsync(JobExited exited, CancellationToken cancellationToken)
    {
        _messages.Enqueue(exited);
        log.Add("exited");
        return Task.CompletedTask;
    }

    public Task ListeningFailedAsync(ListeningFailed failed, CancellationToken cancellationToken)
    {
        _messages.Enqueue(failed);
        return Task.CompletedTask;
    }
}

internal sealed class NoSpeech : ISpeechProcess
{
    public Task<string> ListenAsync(StartListening job, string modelPath, string soundPath, string folder, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}

internal sealed record Upload(string Path, string? Token, byte[] Body);

internal sealed class SegmentServer(EventLog log) : HttpMessageHandler
{
    private readonly ConcurrentQueue<Upload> _uploads = new();

    public Func<string, HttpStatusCode> Answer { get; set; } = _ => HttpStatusCode.NoContent;

    public IReadOnlyList<Upload> Uploads => _uploads.ToList();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.AbsolutePath ?? string.Empty;
        var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        var token = request.Headers.TryGetValues(WorkerProtocol.JobTokenHeader, out var values) ? values.Single() : null;
        var status = Answer(path);
        if ((int)status < 300)
        {
            _uploads.Enqueue(new Upload(path, token, body));
            log.Add("put " + path[(path.LastIndexOf('/') + 1)..]);
        }
        return new HttpResponseMessage(status);
    }
}
