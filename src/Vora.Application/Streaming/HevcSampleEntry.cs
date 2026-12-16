using Vora.Application.Streaming.Dtos;

namespace Vora.Application.Streaming;

public static class HevcSampleEntry
{
    private static readonly HashSet<string> RefusedByApple = new(["hev1", "dvhe"], StringComparer.OrdinalIgnoreCase);

    public static bool IsHevcInMp4(string? container, string? codec) =>
        ContainerFamily.Of(container) == "mp4" && string.Equals(codec?.Trim(), "hevc", StringComparison.OrdinalIgnoreCase);

    public static bool NeedsProbe(MediaPartStreamInfoDto part, TrackStreamInfoDto track) =>
        track.CodecTag is null && IsHevcInMp4(part.Container, track.Codec);

    public static bool AppleRefuses(string? deviceType, string? container, string? codec, string? codecTag) =>
        HlsSegmentFormat.IsApple(deviceType)
        && IsHevcInMp4(container, codec)
        && codecTag is not null
        && RefusedByApple.Contains(codecTag.Trim());
}
