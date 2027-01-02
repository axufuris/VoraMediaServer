using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using Vora.Infrastructure.Transcoding;

namespace Vora.Transcoding;

internal sealed class LocalTranscodeExecutor(ILogger logger) : ITranscodeExecutor
{
    public ITranscodeRun Prepare(TranscodeJob job) =>
        new LocalTranscodeRun(
            job.MediaItemId,
            PlaybackArguments.Build(job.SourceFile, job.SegmentPattern, job.InternalPlaylistPath, job.Decision, job.Options, job.Hardware, job.Launch, TranscodeHost.Detect()),
            logger);
}

internal sealed class LocalTranscodeRun : ITranscodeRun
{
    private const string PauseKey = "p";
    private const string ResumeKey = "u";
    private static readonly TimeSpan KilledProcessExitWait = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LastLinesWait = TimeSpan.FromSeconds(2);

    private readonly Guid _mediaItemId;
    private readonly ILogger _logger;
    private readonly Process _process;
    private readonly StringBuilder _stderr = new();
    private readonly TaskCompletionSource _lastLineRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _stopping;
    private int _exitReported;

    public LocalTranscodeRun(Guid mediaItemId, IReadOnlyList<string> arguments, ILogger logger)
    {
        _mediaItemId = mediaItemId;
        _logger = logger;
        Arguments = arguments;
        _process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = ToolPaths.Ffmpeg,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            },
            EnableRaisingEvents = true
        };
        foreach (var arg in arguments) _process.StartInfo.ArgumentList.Add(arg);
    }

    public IReadOnlyList<string> Arguments { get; }

    public bool HasExited => _process.HasExited;

    public TranscodeExit? Exit { get; private set; }

    public void Start(TranscodeCallbacks callbacks)
    {
        _process.ErrorDataReceived += (_, args) => ReadErrorLine(args.Data, callbacks.Progress);
        _process.Exited += (_, _) =>
        {
            _lastLineRead.Task.Wait(LastLinesWait);
            ReportExit(callbacks.Exited);
        };
        _process.Start();
        _process.BeginErrorReadLine();
    }

    public void ReadErrorLine(string? line, Action<TranscodeProgressReading> progress)
    {
        if (line == null)
        {
            _lastLineRead.TrySetResult();
            return;
        }
        if (TranscodeProgress.TryRead(line, out var fps, out var speed))
        {
            progress(new TranscodeProgressReading(fps, speed, TranscodeProgress.Position(line)));
            return;
        }
        lock (_stderr) _stderr.AppendLine(line);
    }

    public void ReportExit(Action<TranscodeExit> exited)
    {
        if (Interlocked.Exchange(ref _exitReported, 1) == 1) return;
        int exitCode;
        try { exitCode = _process.ExitCode; } catch (InvalidOperationException) { exitCode = -1; }
        var exit = new TranscodeExit(exitCode, () => _stopping, BufferedStderr);
        Exit = exit;
        exited(exit);
    }

    public async Task<bool> SetPausedAsync(bool paused)
    {
        try
        {
            if (_stopping || HasExited) return false;
            await _process.StandardInput.WriteAsync(paused ? PauseKey : ResumeKey);
            await _process.StandardInput.FlushAsync();
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            _logger.LogDebug(ex, "Could not {Action} the transcode of {MediaItemId}.", paused ? "pause" : "resume", _mediaItemId);
            return false;
        }
    }

    public void Stop()
    {
        _stopping = true;
        if (!HasExited)
        {
            _process.Kill(entireProcessTree: true);
            _process.WaitForExit(KilledProcessExitWait);
        }
    }

    public void Dispose() => _process.Dispose();

    private string BufferedStderr()
    {
        lock (_stderr) return _stderr.ToString();
    }
}
