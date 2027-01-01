using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Streaming.ViewModels;
using Vora.Application.Workers;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Transcoding;
using Vora.Infrastructure.Workers;
using Vora.Transcoding.Workers;

namespace Vora.Infrastructure.Tests.Workers;

internal sealed class RecordingLogger<T> : ILogger<T>
{
    private readonly ConcurrentQueue<(LogLevel Level, string Message)> _entries = new();

    public IReadOnlyList<(LogLevel Level, string Message)> Entries => _entries.ToList();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        _entries.Enqueue((logLevel, formatter(state, exception)));
}

internal sealed class SimulatedWorkers(IWorkerJobs jobs) : IWorkerChannel
{
    private readonly ConcurrentQueue<(string ConnectionId, StartJob Job)> _started = new();
    private readonly ConcurrentQueue<(string ConnectionId, Guid JobId)> _stopped = new();
    private readonly ConcurrentQueue<(string ConnectionId, Guid JobId, bool Paused)> _paused = new();

    public Func<string, StartJob, Task> OnStart { get; set; } = (_, _) => Task.CompletedTask;

    public IReadOnlyList<(string ConnectionId, StartJob Job)> Started => _started.ToList();

    public IReadOnlyList<(string ConnectionId, Guid JobId)> Stopped => _stopped.ToList();

    public IReadOnlyList<(string ConnectionId, Guid JobId, bool Paused)> Paused => _paused.ToList();

    public Task StartJobAsync(string connectionId, StartJob job, CancellationToken cancellationToken)
    {
        _started.Enqueue((connectionId, job));
        _ = Task.Run(() => OnStart(connectionId, job), CancellationToken.None);
        return Task.CompletedTask;
    }

    public Task StartListeningAsync(string connectionId, StartListening job, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopJobAsync(string connectionId, Guid jobId, CancellationToken cancellationToken)
    {
        _stopped.Enqueue((connectionId, jobId));
        return Task.CompletedTask;
    }

    public Task<bool> SetPausedAsync(string connectionId, Guid jobId, bool paused, CancellationToken cancellationToken)
    {
        _paused.Enqueue((connectionId, jobId, paused));
        return Task.FromResult(true);
    }

    public void Report(string connectionId, StartJob job) =>
        jobs.Started(connectionId, new JobStarted(job.JobId, ["-i", job.Source.ServerPath, "-c:v", "libx264", "-c:a", "aac", "x_%d.ts"], null, false));

    public async Task UploadAsync(StartJob job, params int[] segments)
    {
        foreach (var segment in segments)
        {
            var stored = await jobs.ReceiveSegmentAsync(job.JobId, job.Token, $"{job.MediaItemId}_{segment}.ts", new MemoryStream([0x47, (byte)segment]), CancellationToken.None);
            stored.Should().Be(SegmentReceipt.Stored);
        }
    }

    public void Exit(string connectionId, StartJob job, int exitCode) =>
        jobs.Exited(connectionId, new JobExited(job.JobId, exitCode, exitCode == 0 ? string.Empty : "Cannot load libnvidia-encode.so.1", false, false));
}

internal sealed class TranscodeDispatchHarness : IDisposable
{
    public const string ServerVersionText = "1.4.0";
    public const int Seconds = 60;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-dispatch-" + Guid.NewGuid().ToString("N"));

    public TranscodeDispatchHarness(bool gpu, IEncodeSlots? slots = null)
    {
        Directory.CreateDirectory(_root);
        Output = Path.Combine(_root, "transcode");
        Directory.CreateDirectory(Output);
        Source = Path.Combine(_root, "movie.mkv");
        File.WriteAllBytes(Source, new byte[1234]);

        Settings = new ServerSetting { TranscoderTempDirectory = Output, UseHardwareAcceleration = gpu, UseHardwareEncoding = gpu, TranscodeQuality = 2 };
        var repository = Substitute.For<ISystemSettingsRepository>();
        repository.GetSettingsAsync().Returns(Settings);
        var services = new ServiceCollection().AddScoped(_ => repository).BuildServiceProvider();
        Hardware = Substitute.For<IHardwareCapabilityService>();
        Hardware.ResolveAsync(Arg.Any<HardwareAccelerationType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(gpu ? new HardwareAccelerator(HardwareAccelerationType.Nvidia, "0", GpuVendor.Nvidia) : null);

        Registry = new WorkerRegistry(ServerVersionText, TimeProvider.System, NullLogger<WorkerRegistry>.Instance);
        Jobs = new WorkerJobs(Registry, NullLogger<WorkerJobs>.Instance);
        Workers = new SimulatedWorkers(Jobs);
        Slots = slots ?? Substitute.For<IEncodeSlots>();
        Transcoder = new FFmpegTranscodeService(
            services,
            Hardware,
            Slots,
            Logs,
            new TranscodeWorkerDispatch(Registry, Jobs, Workers, NullLogger<TranscodeWorkerDispatch>.Instance));
    }

    public string Output { get; }

    public string Source { get; }

    public ServerSetting Settings { get; }

    public IHardwareCapabilityService Hardware { get; }

    public WorkerRegistry Registry { get; }

    public WorkerJobs Jobs { get; }

    public SimulatedWorkers Workers { get; }

    public IEncodeSlots Slots { get; }

    public RecordingLogger<FFmpegTranscodeService> Logs { get; } = new();

    public FFmpegTranscodeService Transcoder { get; }

    public IEnumerable<string> Messages => Logs.Entries.Select(entry => entry.Message);

    public string Connect(string name, int maxGpu, int maxCpu, bool encodesHdr = false)
    {
        var connectionId = "connection-" + name;
        var result = Registry.Register(connectionId, new WorkerRegistration(
            name,
            ServerVersionText,
            WorkerProtocol.Version,
            [new WorkerGpu("0", "NVIDIA GeForce RTX 5080", GpuVendor.Nvidia)],
            [new WorkerAccelerator(HardwareAccelerationType.Nvidia, "0", GpuVendor.Nvidia, encodesHdr, false)],
            maxGpu,
            maxCpu,
            []), () => { });
        result.Accepted.Should().BeTrue();
        return connectionId;
    }

    public void Leave(string connectionId)
    {
        Registry.Disconnected(connectionId, null);
        Jobs.WorkerLeft(connectionId, "the transcode worker disconnected");
    }

    public static PlaybackDecisionVM Decision(double startSeconds = 0) => new()
    {
        MediaItemId = Guid.NewGuid(),
        Decision = StreamingState.Transcode,
        VideoStrategy = "Transcode",
        AudioStrategy = "Transcode",
        TargetVideoCodec = VideoCodec.H264,
        TargetAudioCodec = AudioCodec.Aac,
        TargetAudioChannels = 2,
        SourceDurationSeconds = Seconds,
        StartPositionSeconds = startSeconds,
    };

    public async Task<StartJob> NextJobAsync(int count, string? on = null)
    {
        await EventuallyAsync(() => Workers.Started.Count >= count, $"start job {count}");
        var started = Workers.Started[count - 1];
        if (on is not null) started.ConnectionId.Should().Be(on);
        return started.Job;
    }

    public static async Task EventuallyAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Waited 15 s for {what}.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
