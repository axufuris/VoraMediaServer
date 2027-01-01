extern alias worker;

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Api.Tests.Infra;
using Vora.Application.Streaming;
using Vora.Application.Streaming.ViewModels;
using Vora.Domain.Enums;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding.Workers;
using worker::Vora.Worker.Connection;
using worker::Vora.Worker.Jobs;

namespace Vora.Api.Tests.Workers;

internal static class Ffmpeg
{
    public const string SkipReason = "Needs ffmpeg and ffprobe with libx264 on PATH.";
    public const string JellyfinSkipReason = "Needs jellyfin-ffmpeg, whose command line pauses on p and resumes on u.";

    public static bool IsAvailable() => Version() is not null && Run("ffprobe", ["-version"]).ExitCode == 0;

    public static bool IsJellyfin() =>
        HostEnvironmentDetector.HasJellyfinFfmpeg && Version()?.Contains("Jellyfin", StringComparison.OrdinalIgnoreCase) == true;

    public static void MakeClip(string path, int seconds)
    {
        var result = Run("ffmpeg", [
            "-hide_banner", "-loglevel", "error", "-y",
            "-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25",
            "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000",
            "-t", seconds.ToString(CultureInfo.InvariantCulture),
            "-c:v", "libx264", "-preset", "ultrafast", "-g", "50", "-c:a", "aac", "-shortest", path]);
        if (result.ExitCode != 0) throw new InvalidOperationException($"The test clip could not be made: {result.Output}");
    }

    public static SegmentFacts Probe(byte[] segment, string directory)
    {
        var path = Path.Combine(directory, $"probe-{Guid.NewGuid():N}.ts");
        File.WriteAllBytes(path, segment);
        try
        {
            var result = Run("ffprobe", ["-v", "error", "-select_streams", "v:0", "-show_entries", "stream=codec_name,width,height,start_time", "-of", "default=noprint_wrappers=1", path]);
            var values = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(line => line.Split('=', 2))
                .Where(pair => pair.Length == 2)
                .GroupBy(pair => pair[0])
                .ToDictionary(group => group.Key, group => group.First()[1]);
            return new SegmentFacts(
                values.GetValueOrDefault("codec_name"),
                int.TryParse(values.GetValueOrDefault("width"), CultureInfo.InvariantCulture, out var width) ? width : 0,
                int.TryParse(values.GetValueOrDefault("height"), CultureInfo.InvariantCulture, out var height) ? height : 0,
                double.TryParse(values.GetValueOrDefault("start_time"), NumberStyles.Float, CultureInfo.InvariantCulture, out var start) ? start : double.NaN);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string? Version()
    {
        var result = Run("ffmpeg", ["-hide_banner", "-version"]);
        return result.ExitCode == 0 ? result.Output : null;
    }

    private static (int ExitCode, string Output) Run(string tool, IReadOnlyList<string> arguments)
    {
        try
        {
            var start = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            if (process is null) return (-1, string.Empty);
            var errors = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return (process.ExitCode, output + errors.Result);
        }
        catch (Win32Exception)
        {
            return (-1, string.Empty);
        }
    }
}

internal sealed record SegmentFacts(string? Codec, int Width, int Height, double StartSeconds);

public sealed class DispatchClip : IAsyncLifetime
{
    public const int Seconds = 120;
    public const int Segments = Seconds / 4;

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "vora-dispatch-e2e-" + Guid.NewGuid().ToString("N"));

    public string Folder => Path.Combine(Root, "media");

    public string File => Path.Combine(Folder, "clip.mkv");

    public bool Available { get; private set; }

    public ValueTask InitializeAsync()
    {
        if (!Ffmpeg.IsAvailable()) return ValueTask.CompletedTask;
        Directory.CreateDirectory(Folder);
        Ffmpeg.MakeClip(File, Seconds);
        Available = true;
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        try
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return ValueTask.CompletedTask;
    }

    public static PlaybackDecisionVM Decision(double startSeconds = 0)
    {
        var id = Guid.NewGuid();
        return new PlaybackDecisionVM
        {
            MediaItemId = id,
            Decision = StreamingState.Transcode,
            VideoStrategy = "Transcode",
            AudioStrategy = "Transcode",
            TargetVideoCodec = VideoCodec.H264,
            TargetAudioCodec = AudioCodec.Aac,
            TargetAudioChannels = 2,
            TargetContainer = "hls",
            BandwidthKbps = 2000,
            OutputWidth = 640,
            OutputHeight = 360,
            SourceWidth = 640,
            SourceHeight = 360,
            SourceHdrType = "SDR",
            OutputHdrType = "SDR",
            SelectedVideoStreamIndex = 0,
            SelectedAudioStreamIndex = 1,
            SourceVideoCodec = "h264",
            SourceAudioCodec = "aac",
            SourceDurationSeconds = Seconds,
            StartPositionSeconds = startSeconds
        };
    }
}

internal sealed class RecordingJobs(JobRunner runner) : IJobHost
{
    private readonly ConcurrentQueue<StartJob> _started = new();

    public IReadOnlyList<StartJob> Started => _started.ToList();

    public int RunningJobs => runner.RunningJobs;

    public void Accept(StartJob job, IJobReports reports)
    {
        _started.Enqueue(job);
        runner.Accept(job, reports);
    }

    public void Listen(StartListening job, IJobReports reports) => runner.Listen(job, reports);

    public Task<bool> SetPausedAsync(Guid jobId, bool paused) => runner.SetPausedAsync(jobId, paused);

    public void Stop(Guid jobId) => runner.Stop(jobId);

    public Task HandBackAllAsync() => runner.HandBackAllAsync();

    public Task AbandonAllAsync() => runner.AbandonAllAsync();
}

internal sealed class DroppableLink(IServerLink inner) : IServerLink
{
    public bool Dropped { get; private set; }

    public Task DropAsync()
    {
        Dropped = true;
        return inner.StopAsync(CancellationToken.None);
    }

    public Task<Exception?> Closed => inner.Closed;

    public string? RefusingServerVersion => inner.RefusingServerVersion;

    public void Receive(IJobHost jobs) => inner.Receive(jobs);

    public Task StartAsync(CancellationToken cancellationToken) => inner.StartAsync(cancellationToken);

    public Task<WorkerRegistrationResult> RegisterAsync(WorkerRegistration registration, CancellationToken cancellationToken) => inner.RegisterAsync(registration, cancellationToken);

    public Task HeartbeatAsync(WorkerHeartbeat heartbeat, CancellationToken cancellationToken) => inner.HeartbeatAsync(heartbeat, cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => inner.StopAsync(cancellationToken);

    public Task JobStartedAsync(JobStarted started, CancellationToken cancellationToken) => inner.JobStartedAsync(started, cancellationToken);

    public Task JobProgressAsync(JobProgress progress, CancellationToken cancellationToken) => inner.JobProgressAsync(progress, cancellationToken);

    public Task JobExitedAsync(JobExited exited, CancellationToken cancellationToken) => inner.JobExitedAsync(exited, cancellationToken);

    public Task ListeningFailedAsync(ListeningFailed failed, CancellationToken cancellationToken) => inner.ListeningFailedAsync(failed, cancellationToken);

    public ValueTask DisposeAsync() => inner.DisposeAsync();
}

internal sealed class TestWorker : IAsyncDisposable
{
    private static readonly RunTimings Timings = new(
        Heartbeat: TimeSpan.FromMilliseconds(500),
        FirstRetry: TimeSpan.FromMilliseconds(100),
        MaxRetry: TimeSpan.FromMilliseconds(500),
        ConnectTimeout: TimeSpan.FromSeconds(10),
        StopTimeout: TimeSpan.FromSeconds(5));

    private readonly CancellationTokenSource _stopping = new();
    private readonly ILoggerFactory _loggers;

    public TestWorker(
        string name,
        Uri serverUrl,
        Func<IServerLink> openLink,
        Func<HttpClient> openHttp,
        int maxCpu,
        string temp,
        IReadOnlyList<string> mappings,
        int maxGpu = 0,
        IReadOnlyList<WorkerAccelerator>? accelerators = null,
        ISpeechProcess? speech = null)
    {
        Name = name;
        Temp = temp;
        _loggers = LoggerFactory.Create(builder => builder.AddProvider(Logs).SetMinimumLevel(LogLevel.Debug));
        var registration = new WorkerRegistration(name, WorkerTestKit.ServerVersionText, WorkerProtocol.Version, [], accelerators ?? [], maxGpu, maxCpu, mappings, ListensToBooks: speech is not null);
        var runner = new JobRunner(
            new JobRunnerSettings(serverUrl, mappings, maxGpu, maxCpu, temp, registration.Accelerators.Select(accelerator => accelerator.ToHardware()).ToList()),
            new FfmpegJobProcesses(_loggers.CreateLogger<FfmpegJobProcesses>()),
            openHttp,
            JobTimings.Default,
            _loggers.CreateLogger<JobRunner>(),
            speech ?? new WhisperProcess(_loggers.CreateLogger<WhisperProcess>()));
        Jobs = new RecordingJobs(runner);
        var connection = new ServerConnection(serverUrl, openLink, Timings, _loggers.CreateLogger<ServerConnection>(), Jobs);
        Run = connection.RunAsync(registration, _stopping.Token);
    }

    public string Name { get; }

    public string Temp { get; }

    public CapturedLogs Logs { get; } = new();

    public RecordingJobs Jobs { get; }

    public Task<int> Run { get; }

    public IEnumerable<string> Messages => Logs.Entries.Select(entry => entry.Message);

    public async Task<int> StopAsync()
    {
        await _stopping.CancelAsync();
        return await Run.WaitAsync(TimeSpan.FromSeconds(60));
    }

    public async ValueTask DisposeAsync()
    {
        if (!Run.IsCompleted)
        {
            try
            {
                await StopAsync();
            }
            catch (TimeoutException)
            {
            }
        }
        _stopping.Dispose();
        _loggers.Dispose();
    }
}

internal static class DispatchKit
{
    public static string HlsToken(IServiceProvider services, Guid key) =>
        services.GetRequiredService<IStreamingTokenSigner>().Sign(StreamManager.HlsTokenScope, key.ToString(), TimeSpan.FromMinutes(10));

    public static async Task<byte[]> SegmentAsync(HttpClient client, string token, Guid key, int segment)
    {
        using var response = await client.GetAsync($"/api/streaming/hls/s/{token}/{key}_{segment}.ts", TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(System.Net.HttpStatusCode.OK, $"segment {segment} should be served");
        return await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
    }

    public static int FirstMissing(string directory, Guid key)
    {
        var segment = 0;
        while (File.Exists(Path.Combine(directory, $"{key}_{segment}.ts"))) segment++;
        return segment;
    }
}
