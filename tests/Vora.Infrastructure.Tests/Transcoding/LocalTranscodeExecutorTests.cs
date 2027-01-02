using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Streaming.ViewModels;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;
using static Vora.Infrastructure.Tests.Transcoding.TranscodeArgumentScenarios;

namespace Vora.Infrastructure.Tests.Transcoding;

public sealed class LocalTranscodeExecutorTests : IDisposable
{
    private const string ProgressLine = "frame=  120 fps= 48 q=28.0 size=N/A time=00:00:05.00 bitrate=N/A speed=1.92x";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-executor-" + Guid.NewGuid().ToString("N"));

    public LocalTranscodeExecutorTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void Prepare_builds_the_arguments_the_transcode_service_used_to_build_itself()
    {
        var executor = new LocalTranscodeExecutor(NullLogger.Instance);
        var cases = new (PlaybackDecisionVM Decision, FFmpegTranscodeService.TranscodeHardware? Hardware, SegmentLaunch Launch, ServerSetting Settings)[]
        {
            (Transcode(), null, SegmentLaunch.Uniform(0), new ServerSetting()),
            (Transcode(hdr: "HDR10", bandwidthKbps: 8000), EncodeOn(IntelQuickSync), SegmentLaunch.Uniform(7), new ServerSetting { TranscodeQuality = 2, TonemappingAlgorithm = "mobius" }),
            (Transcode(burnIn: true), DecodeOn(Nvidia), SegmentLaunch.Uniform(3), new ServerSetting { EnableHdrToneMapping = false }),
            (DirectStream(), null, new SegmentLaunch(3, 12.25, 13.25, [3.85, 8.1]), new ServerSetting()),
        };

        foreach (var (decision, hardware, launch, settings) in cases)
        {
            var job = new TranscodeJob(decision.MediaItemId, Source, "/transcode", Segments, InternalPlaylist, decision, TranscodeOptions.From(settings), launch, hardware);

            using var run = executor.Prepare(job);

            run.Arguments.Should().Equal(FFmpegTranscodeService.BuildFFmpegArguments(Source, Segments, InternalPlaylist, decision, settings, hardware, launch, TranscodeHost.Detect()));
        }
    }

    [Fact]
    public async Task The_exit_comes_after_the_last_line_ffmpeg_wrote()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        using var run = new LocalTranscodeRun(Guid.NewGuid(), ["-hide_banner", "-f", "lavfi", "-i", "testsrc2=size=64x64:rate=10:duration=6", "-f", "null", "-"], NullLogger.Instance);
        var heard = new List<double?>();
        var heardAtExit = new TaskCompletionSource<double?>(TaskCreationOptions.RunContinuationsAsynchronously);

        run.Start(new TranscodeCallbacks(
            reading =>
            {
                Thread.Sleep(300);
                lock (heard) heard.Add(reading.Seconds);
            },
            _ =>
            {
                lock (heard) heardAtExit.TrySetResult(heard.LastOrDefault());
            }));

        (await heardAtExit.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken)).Should().BeApproximately(6, 0.2);
    }

    [Fact]
    public void Progress_lines_go_to_the_progress_callback_and_every_other_line_to_the_exit_report()
    {
        using var run = NotStarted();
        var readings = new List<TranscodeProgressReading>();
        var exits = new List<TranscodeExit>();

        run.ReadErrorLine("Input #0, matroska,webm, from 'source.mkv':", readings.Add);
        run.ReadErrorLine(ProgressLine, readings.Add);
        run.ReadErrorLine(null, readings.Add);
        run.ReadErrorLine("[libx264 @ 0x55] using cpu capabilities: none!", readings.Add);
        run.ReportExit(exits.Add);

        readings.Should().Equal(new TranscodeProgressReading(48, 1.92, 5));
        exits.Should().ContainSingle().Which.Stderr.Should().Be(
            "Input #0, matroska,webm, from 'source.mkv':" + Environment.NewLine
            + "[libx264 @ 0x55] using cpu capabilities: none!" + Environment.NewLine);
    }

    [Fact]
    public void Stderr_that_arrives_after_the_exit_is_still_in_the_report()
    {
        using var run = NotStarted();
        var exits = new List<TranscodeExit>();

        run.ReportExit(exits.Add);
        run.ReadErrorLine("Conversion failed!", _ => { });

        exits.Should().ContainSingle().Which.Stderr.Should().Be("Conversion failed!" + Environment.NewLine);
    }

    [Fact]
    public void The_exit_is_reported_once_with_minus_one_when_the_code_cannot_be_read()
    {
        using var run = NotStarted();
        var exits = new List<TranscodeExit>();

        run.ReportExit(exits.Add);
        run.ReportExit(exits.Add);

        var exit = exits.Should().ContainSingle().Subject;
        exit.ExitCode.Should().Be(-1);
        exit.Stopped.Should().BeFalse();
        run.Exit.Should().BeSameAs(exit);
    }

    [Fact]
    public void A_run_vora_stops_reports_its_exit_as_stopped()
    {
        using var run = NotStarted();
        var exits = new List<TranscodeExit>();

        run.Invoking(r => r.Stop()).Should().Throw<InvalidOperationException>("a run that never started has no process to kill");
        run.ReportExit(exits.Add);

        exits.Should().ContainSingle().Which.Stopped.Should().BeTrue();
    }

    [Fact]
    public async Task A_stopped_run_is_never_paused_or_resumed()
    {
        var logger = new RecordingLogger();
        using var run = NotStarted(logger);

        run.Invoking(r => r.Stop()).Should().Throw<InvalidOperationException>();

        (await run.SetPausedAsync(true)).Should().BeFalse();
        (await run.SetPausedAsync(false)).Should().BeFalse();
        logger.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task A_pause_that_cannot_reach_ffmpeg_fails_and_says_why_at_debug()
    {
        var logger = new RecordingLogger();
        var mediaItemId = Guid.NewGuid();
        using var run = new LocalTranscodeRun(mediaItemId, ["-i", "source.mkv", "out.m3u8"], logger);

        (await run.SetPausedAsync(true)).Should().BeFalse();

        var entry = logger.Entries.Should().ContainSingle().Subject;
        entry.Level.Should().Be(LogLevel.Debug);
        entry.Message.Should().Be($"Could not pause the transcode of {mediaItemId}.");
        entry.Exception.Should().BeOfType<InvalidOperationException>();
    }

    [Fact]
    public async Task A_real_run_reports_its_progress_and_one_clean_exit()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = await SourceAsync(6, cancellationToken);
        var job = Job(source, 6);
        var readings = new ConcurrentQueue<TranscodeProgressReading>();
        var exits = new ConcurrentQueue<TranscodeExit>();
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var run = new LocalTranscodeExecutor(NullLogger.Instance).Prepare(job);
        run.Start(new TranscodeCallbacks(readings.Enqueue, exit =>
        {
            exits.Enqueue(exit);
            exited.TrySetResult();
        }));
        await exited.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
        await WaitUntilAsync(() => !readings.IsEmpty, TimeSpan.FromSeconds(5), cancellationToken);

        var report = exits.Should().ContainSingle().Subject;
        report.ExitCode.Should().Be(0, "FFmpeg said: {0}", report.Stderr);
        report.Stopped.Should().BeFalse();
        run.HasExited.Should().BeTrue();
        run.Exit.Should().BeSameAs(report);
        readings.Should().NotBeEmpty("FFmpeg's progress lines go to the progress callback");
        report.Stderr.Should().NotContain("speed=", "progress lines stay out of the error report");
        File.Exists(Path.Combine(_root, $"{job.MediaItemId}_0.ts")).Should().BeTrue();
    }

    [Fact]
    public async Task Stopping_a_real_run_kills_ffmpeg_and_reports_one_stopped_exit()
    {
        Assert.SkipUnless(FfmpegTool.IsAvailable(), FfmpegTool.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = await SourceAsync(300, cancellationToken);
        var job = Job(source, 300);
        var exits = new ConcurrentQueue<TranscodeExit>();
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var run = new LocalTranscodeExecutor(NullLogger.Instance).Prepare(job);
        run.Start(new TranscodeCallbacks(_ => { }, exit =>
        {
            exits.Enqueue(exit);
            exited.TrySetResult();
        }));
        await WaitUntilAsync(() => File.Exists(Path.Combine(_root, $"{job.MediaItemId}_0.ts")), TimeSpan.FromSeconds(30), cancellationToken);

        run.Stop();
        await exited.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        await Task.Delay(500, cancellationToken);

        run.HasExited.Should().BeTrue();
        var report = exits.Should().ContainSingle().Subject;
        report.Stopped.Should().BeTrue();
        report.ExitCode.Should().NotBe(0, "FFmpeg was killed before it reached the end");
        (await run.SetPausedAsync(true)).Should().BeFalse();
    }

    private static LocalTranscodeRun NotStarted(ILogger? logger = null) =>
        new(Guid.NewGuid(), ["-i", "source.mkv", "out.m3u8"], logger ?? NullLogger.Instance);

    private TranscodeJob Job(string source, double seconds)
    {
        var decision = new PlaybackDecisionVM
        {
            MediaItemId = Guid.NewGuid(),
            Decision = StreamingState.Transcode,
            VideoStrategy = "Transcode",
            AudioStrategy = "Copy",
            SourceAudioCodec = "aac",
            TargetVideoCodec = VideoCodec.H264,
            TargetAudioCodec = AudioCodec.Aac,
            SourceDurationSeconds = seconds,
        };
        return new TranscodeJob(
            decision.MediaItemId,
            source,
            _root,
            Path.Combine(_root, $"{decision.MediaItemId}_%d.ts"),
            Path.Combine(_root, $"_ffmpeg_{decision.MediaItemId}.m3u8"),
            decision,
            TranscodeOptions.From(new ServerSetting()),
            SegmentLaunch.Uniform(0),
            Hardware: null);
    }

    private async Task<string> SourceAsync(int seconds, CancellationToken cancellationToken)
    {
        var source = Path.Combine(_root, "source.mkv");
        await FfmpegTool.RunAsync(cancellationToken,
            "-f", "lavfi", "-i", "testsrc2=size=320x240:rate=25", "-f", "lavfi", "-i", "sine=frequency=440", "-t", seconds.ToString(CultureInfo.InvariantCulture),
            "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", source);
        return source;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50, cancellationToken);
        }
    }

    private sealed class RecordingLogger : ILogger
    {
        private readonly List<(LogLevel Level, string Message, Exception? Exception)> _entries = new();

        public IReadOnlyList<(LogLevel Level, string Message, Exception? Exception)> Entries
        {
            get { lock (_entries) return _entries.ToList(); }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_entries) _entries.Add((logLevel, formatter(state, exception), exception));
        }
    }
}
