using Microsoft.Extensions.Logging;
using Vora.Infrastructure.Settings;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;
using Vora.Transcoding.Speech;

namespace Vora.Worker.SelfTest;

internal sealed class ThisMachine(ILogger<ThisMachine> logger) : IMachine
{
    private static readonly TimeSpan VersionTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ClipTimeout = TimeSpan.FromMinutes(2);

    public ITranscodeExecutor Executor { get; } = new LocalTranscodeExecutor(logger);

    public Task<bool> SpeechToolRunsAsync(CancellationToken cancellationToken) => SpeechTool.RunsAsync(logger, cancellationToken);

    public HostFacts DetectHost() => HostFacts.Detect();

    public IReadOnlyList<GpuDevice> DiscoverGpus() => GpuDeviceDiscovery.Discover();

    public async Task<string?> FfmpegVersionAsync(CancellationToken cancellationToken)
    {
        var result = await FfmpegCommand.RunAsync(["-version"], VersionTimeout, cancellationToken);
        if (!result.Succeeded) return null;
        return result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
    }

    public Task<ProbeOutcome> RunProbeAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        ProbeOutcome.RunFfmpegAsync(arguments, cancellationToken);

    public async Task<TestClip> MakeClipAsync(string directory, CancellationToken cancellationToken)
    {
        var path = Path.Combine(directory, TestClip.FileName);
        var result = await FfmpegCommand.RunAsync(TestClip.Arguments(path), ClipTimeout, cancellationToken);
        if (!result.Succeeded) return TestClip.Failed(path, result.Describe());

        var measured = await SourceDuration.ProbeAsync(path, logger, CancellationToken.None);
        cancellationToken.ThrowIfCancellationRequested();
        return new TestClip(path, measured ?? TestClip.Seconds, null);
    }

    public Task<string?> DescribeSegmentAsync(string segmentPath, CancellationToken cancellationToken) =>
        SegmentProbe.ProbeAsync(segmentPath, logger, cancellationToken);
}
