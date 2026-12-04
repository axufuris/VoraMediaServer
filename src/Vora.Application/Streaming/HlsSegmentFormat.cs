using Vora.Application.Iptv;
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

    public static bool IsApple(string? deviceType) => deviceType is not null && AppleDevices.Contains(deviceType);

    /// <summary>
    /// What an Apple player may be handed in live TV, which is MPEG-TS only: its HEVC is left out, so an HEVC channel is
    /// encoded to H.264 and shows a picture instead of being copied into a stream the player draws nothing from.
    /// Other players' limits pass through unchanged.
    /// </summary>
    public static LiveVideoLimits LiveLimits(LiveVideoLimits? sent, string? deviceType)
    {
        if (!IsApple(deviceType)) return sent ?? new LiveVideoLimits(null, null, null);
        var limits = LiveVideoLimits.Effective(sent);
        var codecs = limits.VideoCodecs ?? LiveVideoLimits.Default.VideoCodecs!;
        return limits with { VideoCodecs = [.. codecs.Where(codec => !string.Equals(codec, "hevc", StringComparison.OrdinalIgnoreCase))] };
    }

    public static bool UsesFragmentedMp4(string? deviceType, VideoCodec outputVideo) =>
        outputVideo == VideoCodec.Hevc && IsApple(deviceType);
}
