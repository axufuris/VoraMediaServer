using Vora.Application.Streaming.Dtos;
using Vora.Transcoding;

namespace Vora.Application.Streaming;

public static class PictureTurn
{
    public static bool NeedsProbe(MediaPartStreamInfoDto part, TrackStreamInfoDto track) =>
        track.Rotation is null && ContainerFamily.Of(part.Container) == "mp4";

    public static bool IsTurned(int? rotation) => rotation is not (null or 0);

    public static FrameSize? Displayed(int? width, int? height, int? rotation) =>
        width is > 0 && height is > 0
            ? rotation is 90 or 270 ? new FrameSize(height.Value, width.Value) : new FrameSize(width.Value, height.Value)
            : null;
}
