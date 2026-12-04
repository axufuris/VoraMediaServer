using Vora.Domain.Enums;

namespace Vora.Application.Streaming;

/// <summary>
/// Which segment container an HLS stream carries. Apple's players decode HEVC from HLS only inside
/// fragmented MP4 (HLS Authoring Specification, rule 1.5): given HEVC in MPEG-TS they report ready, play the
/// audio and show no picture. Every other player and codec keeps MPEG-TS.
/// </summary>
public static class HlsSegmentFormat
{
    private static readonly HashSet<string> AppleDevices = new(["iPhone", "iPad", "Mac", "Apple TV"], StringComparer.OrdinalIgnoreCase);

    public static bool UsesFragmentedMp4(string? deviceType, VideoCodec outputVideo) =>
        outputVideo == VideoCodec.Hevc && deviceType is not null && AppleDevices.Contains(deviceType);
}
