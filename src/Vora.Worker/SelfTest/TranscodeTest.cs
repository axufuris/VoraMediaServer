using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Vora.Application.Settings;
using Vora.Application.Streaming.ViewModels;
using Vora.Domain.Enums;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;

namespace Vora.Worker.SelfTest;

internal sealed class TranscodeTest(IMachine machine, SelfTestTimings timings)
{
    public const int OutputWidth = 1280;
    public const int OutputHeight = 720;
    public const int BandwidthKbps = 4000;
    public const int AudioChannels = 2;
    private const int StderrLines = 12;
    private static readonly TimeSpan ExitAfterStop = TimeSpan.FromSeconds(10);

    public async Task<TranscodeTestReport> RunAsync(string tempDirectory, IReadOnlyList<HardwareAccelerator?> encoders, CancellationToken cancellationToken)
    {
        bool rootExisted = Directory.Exists(tempDirectory);
        var workDirectory = Path.Combine(tempDirectory, $"self-test-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(workDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new TranscodeTestReport(null, $"Could not create {workDirectory}: {ex.Message}", []);
        }

        try
        {
            var clip = await machine.MakeClipAsync(workDirectory, cancellationToken);
            if (clip.Failure is { } failure) return new TranscodeTestReport(null, $"The test clip could not be made: {failure}", []);

            var runs = new List<TranscodeRunReport>();
            foreach (var encoder in encoders)
            {
                runs.Add(await RunOneAsync(clip, workDirectory, encoder, cancellationToken));
            }
            return new TranscodeTestReport(clip.DurationSeconds, null, runs);
        }
        finally
        {
            DeleteQuietly(workDirectory);
            if (!rootExisted) DeleteIfEmpty(tempDirectory);
        }
    }

    public static PlaybackDecisionVM Decision(Guid mediaItemId, double sourceSeconds) => new()
    {
        MediaItemId = mediaItemId,
        Decision = StreamingState.Transcode,
        TargetVideoCodec = VideoCodec.H264,
        TargetAudioCodec = AudioCodec.Aac,
        TargetContainer = "hls",
        VideoStrategy = "Transcode",
        AudioStrategy = "Transcode",
        BandwidthKbps = BandwidthKbps,
        TargetAudioChannels = AudioChannels,
        OutputHdrType = "SDR",
        OutputWidth = OutputWidth,
        OutputHeight = OutputHeight,
        SourceWidth = TestClip.Width,
        SourceHeight = TestClip.Height,
        SelectedVideoStreamIndex = TestClip.VideoStreamIndex,
        SelectedAudioStreamIndex = TestClip.AudioStreamIndex,
        SourceVideoCodec = "h264",
        SourceAudioCodec = "aac",
        SourceDurationSeconds = sourceSeconds,
        StartPositionSeconds = 0,
    };

    public static SegmentPlan Plan(PlaybackDecisionVM decision) => SegmentPlan.Uniform(decision.SourceDurationSeconds);

    public static TranscodeJob Job(PlaybackDecisionVM decision, string sourceFile, string targetDirectory, SegmentPlan plan, HardwareAccelerator? encoder)
    {
        var mediaItemId = decision.MediaItemId;
        int startSegment = plan.IndexAt(Math.Max(0, decision.StartPositionSeconds));
        return new TranscodeJob(
            mediaItemId,
            sourceFile,
            targetDirectory,
            Path.Combine(targetDirectory, $"{mediaItemId}_%d.ts"),
            Path.Combine(targetDirectory, $"_ffmpeg_{mediaItemId}.m3u8"),
            decision,
            new TranscodeOptions(),
            plan.LaunchAt(startSegment),
            encoder is null ? null : new TranscodeHardware(encoder, Encode: true));
    }

    public static int CountSegments(string directory, Guid mediaItemId)
    {
        var prefix = $"{mediaItemId}_";
        return Directory.EnumerateFiles(directory, $"{prefix}*.ts")
            .Select(path => Path.GetFileNameWithoutExtension(path))
            .Count(name => name.Length > prefix.Length && int.TryParse(name.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out _));
    }

    public static double? Measured(double? reading) => reading is > 0 ? reading : null;

    public static IReadOnlyList<string> Tail(string? stderr) =>
        string.IsNullOrWhiteSpace(stderr)
            ? []
            : stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(StderrLines).ToList();

    private async Task<TranscodeRunReport> RunOneAsync(TestClip clip, string workDirectory, HardwareAccelerator? encoder, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var decision = Decision(Guid.NewGuid(), clip.DurationSeconds);
        var plan = Plan(decision);
        var job = Job(decision, clip.FilePath, workDirectory, plan, encoder);
        TranscodeProgressReading? progress = null;
        var exited = new TaskCompletionSource<TranscodeExit>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopwatch = Stopwatch.StartNew();

        using var run = machine.Executor.Prepare(job);
        try
        {
            run.Start(new TranscodeCallbacks(reading => progress = reading, exit => exited.TrySetResult(exit)));
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            var problem = $"FFmpeg could not be started: {ex.Message}";
            return new TranscodeRunReport(encoder, false, 0, plan.Count, null, null, Seconds(stopwatch.Elapsed), null, null, problem, []);
        }

        var exit = await WaitForExitAsync(run, exited.Task, cancellationToken);
        var elapsed = stopwatch.Elapsed;
        cancellationToken.ThrowIfCancellationRequested();
        await Task.Delay(timings.Settle, CancellationToken.None);

        var segments = CountSegments(workDirectory, decision.MediaItemId);
        var output = segments > 0
            ? await machine.DescribeSegmentAsync(SegmentFiles.SegmentPath(workDirectory, decision.MediaItemId, job.Launch.StartSegment), CancellationToken.None)
            : null;
        cancellationToken.ThrowIfCancellationRequested();
        var failure = FailureOf(exit, segments, plan.Count);
        return new TranscodeRunReport(
            encoder,
            failure is null,
            segments,
            plan.Count,
            Measured(progress?.Fps),
            Measured(progress?.Speed),
            Seconds(elapsed),
            exit?.ExitCode,
            output,
            failure,
            failure is null ? [] : Tail(exit?.Stderr));
    }

    private async Task<TranscodeExit?> WaitForExitAsync(ITranscodeRun run, Task<TranscodeExit> exited, CancellationToken cancellationToken)
    {
        using (cancellationToken.Register(run.Stop))
        {
            var first = await Task.WhenAny(exited, Task.Delay(timings.Transcode, cancellationToken));
            if (first == exited) return await exited;
        }

        run.Stop();
        var stopped = await Task.WhenAny(exited, Task.Delay(ExitAfterStop, CancellationToken.None));
        return stopped == exited ? await exited : null;
    }

    private string? FailureOf(TranscodeExit? exit, int segments, int plannedSegments)
    {
        if (exit is null || exit.Stopped)
        {
            return string.Create(CultureInfo.InvariantCulture, $"FFmpeg didn't finish within {timings.Transcode.TotalSeconds:0.#} s and was stopped.");
        }
        if (exit.ExitCode != 0) return string.Create(CultureInfo.InvariantCulture, $"FFmpeg exited with code {exit.ExitCode}.");
        if (segments < plannedSegments)
        {
            return string.Create(CultureInfo.InvariantCulture, $"FFmpeg wrote {segments} of the {plannedSegments} planned segments.");
        }
        return null;
    }

    private static double Seconds(TimeSpan elapsed) => Math.Round(elapsed.TotalSeconds, 2);

    private static void DeleteQuietly(string directory)
    {
        try
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void DeleteIfEmpty(string directory)
    {
        try
        {
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
