using Vora.Infrastructure.Settings;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;

namespace Vora.Worker.SelfTest;

internal interface IMachine
{
    ITranscodeExecutor Executor { get; }

    Task<bool> SpeechToolRunsAsync(CancellationToken cancellationToken);

    HostFacts DetectHost();

    IReadOnlyList<GpuDevice> DiscoverGpus();

    Task<string?> FfmpegVersionAsync(CancellationToken cancellationToken);

    Task<ProbeOutcome> RunProbeAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken);

    Task<TestClip> MakeClipAsync(string directory, CancellationToken cancellationToken);

    Task<string?> DescribeSegmentAsync(string segmentPath, CancellationToken cancellationToken);
}

internal sealed record HostFacts(bool JellyfinFfmpeg, bool Wsl2, bool NvidiaVulkanIcd)
{
    public static HostFacts Detect() =>
        new(HostEnvironmentDetector.HasJellyfinFfmpeg, HostEnvironmentDetector.IsWsl2, HostEnvironmentDetector.HasNvidiaVulkanIcd);
}
