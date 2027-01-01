using Vora.Infrastructure.Settings;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;
using Vora.Worker.SelfTest;

namespace Vora.Worker.Tests.SelfTest;

internal sealed class FakeMachine : IMachine
{
    public const string SegmentDescription = "video h264 High yuv420p 1280x720; audio aac LC 2ch 48000Hz";

    private readonly List<string> _probesRun = [];

    public List<GpuDevice> Gpus { get; } = [];

    public Func<string, bool> ProbeWorks { get; set; } = _ => true;

    public string? ClipFailure { get; set; }

    public FakeExecutor Transcoder { get; } = new();

    public ITranscodeExecutor Executor => Transcoder;

    public IReadOnlyList<string> ProbesRun
    {
        get { lock (_probesRun) return _probesRun.ToList(); }
    }

    public bool HasSpeechTool { get; set; }

    public Task<bool> SpeechToolRunsAsync(CancellationToken cancellationToken) => Task.FromResult(HasSpeechTool);

    public HostFacts DetectHost() => new(JellyfinFfmpeg: true, Wsl2: false, NvidiaVulkanIcd: false);

    public IReadOnlyList<GpuDevice> DiscoverGpus() => Gpus;

    public Task<string?> FfmpegVersionAsync(CancellationToken cancellationToken) =>
        Task.FromResult<string?>("ffmpeg version 7.1.2-Jellyfin Copyright (c) 2000-2025 the FFmpeg developers");

    public Task<ProbeOutcome> RunProbeAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var command = string.Join(" ", arguments);
        lock (_probesRun) _probesRun.Add(command);
        var works = ProbeWorks(command);
        return Task.FromResult(new ProbeOutcome(works, works ? string.Empty : "Device creation failed: -22.", TimeSpan.FromSeconds(0.5)));
    }

    public Task<TestClip> MakeClipAsync(string directory, CancellationToken cancellationToken)
    {
        var path = Path.Combine(directory, TestClip.FileName);
        if (ClipFailure is { } failure) return Task.FromResult(TestClip.Failed(path, failure));
        File.WriteAllText(path, "clip");
        return Task.FromResult(new TestClip(path, TestClip.Seconds, null));
    }

    public Task<string?> DescribeSegmentAsync(string segmentPath, CancellationToken cancellationToken) =>
        Task.FromResult<string?>(File.Exists(segmentPath) ? SegmentDescription : null);
}

internal sealed record FakeOutcome(int ExitCode, int Segments, string Stderr, bool NeverExits = false, Action? Started = null)
{
    public const int AllSegments = 3;

    public static FakeOutcome Finishes { get; } = new(0, AllSegments, "Output #0, hls, to 'out.m3u8':");

    public static FakeOutcome Fails(string stderr) => new(1, 0, stderr);

    public static FakeOutcome Hangs { get; } = new(0, 1, "frame stuck", NeverExits: true);
}

internal sealed class FakeExecutor : ITranscodeExecutor
{
    private readonly List<FakeRun> _runs = [];

    public Func<TranscodeJob, FakeOutcome> Outcome { get; set; } = _ => FakeOutcome.Finishes;

    public IReadOnlyList<FakeRun> Runs
    {
        get { lock (_runs) return _runs.ToList(); }
    }

    public IReadOnlyList<TranscodeJob> Jobs => Runs.Select(run => run.Job).ToList();

    public ITranscodeRun Prepare(TranscodeJob job)
    {
        var run = new FakeRun(job, Outcome(job));
        lock (_runs) _runs.Add(run);
        return run;
    }
}

internal sealed class FakeRun(TranscodeJob job, FakeOutcome outcome) : ITranscodeRun
{
    private readonly Lock _gate = new();
    private Action<TranscodeExit>? _exited;
    private volatile bool _stopped;

    public TranscodeJob Job { get; } = job;

    public bool Stopped => _stopped;

    public IReadOnlyList<string> Arguments { get; } = [];

    public bool HasExited => Exit is not null;

    public TranscodeExit? Exit { get; private set; }

    public void Start(TranscodeCallbacks callbacks)
    {
        _exited = callbacks.Exited;
        for (int segment = 0; segment < outcome.Segments; segment++)
        {
            File.WriteAllText(SegmentFiles.SegmentPath(Job.TargetDir, Job.MediaItemId, segment), "segment");
        }
        callbacks.Progress(new TranscodeProgressReading(118.5, 3.94));
        outcome.Started?.Invoke();
        if (!outcome.NeverExits) Report(outcome.ExitCode);
    }

    public Task<bool> SetPausedAsync(bool paused) => Task.FromResult(false);

    public void Stop()
    {
        _stopped = true;
        Report(255);
    }

    public void Dispose()
    {
    }

    private void Report(int exitCode)
    {
        TranscodeExit exit;
        lock (_gate)
        {
            if (Exit is not null) return;
            exit = new TranscodeExit(exitCode, () => _stopped, () => outcome.Stderr);
            Exit = exit;
        }
        _exited?.Invoke(exit);
    }
}
