using Vora.Infrastructure.Transcoding;

namespace Vora.Transcoding;

internal record TranscodeHost(bool HasJellyfinFfmpeg, bool CanUseGpuHdrTonemap)
{
    public static TranscodeHost Detect() => new(HostEnvironmentDetector.HasJellyfinFfmpeg, HostEnvironmentDetector.CanUseGpuHdrTonemap);
}
