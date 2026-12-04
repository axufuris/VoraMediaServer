using Vora.Application.Iptv;
using Vora.Domain.Enums;

namespace Vora.Application.Streaming;

public static class HlsSegmentFormat
{
    private static readonly HashSet<string> AppleDevices = new(["iPhone", "iPad", "Mac", "Apple TV"], StringComparer.OrdinalIgnoreCase);

    public static bool IsApple(string? deviceType) => deviceType is not null && AppleDevices.Contains(deviceType);

    public static LiveVideoLimits LiveLimits(LiveVideoLimits? sent, string? deviceType)
    {
        if (!IsApple(deviceType)) return sent ?? new LiveVideoLimits(null, null, null);
        var limits = LiveVideoLimits.Effective(sent);
        var codecs = limits.VideoCodecs ?? LiveVideoLimits.Default.VideoCodecs ?? [];
        return limits with { VideoCodecs = [.. codecs.Where(codec => !string.Equals(codec, "hevc", StringComparison.OrdinalIgnoreCase))] };
    }

    public static bool UsesFragmentedMp4(string? deviceType, VideoCodec outputVideo) =>
        outputVideo == VideoCodec.Hevc && IsApple(deviceType);
}
