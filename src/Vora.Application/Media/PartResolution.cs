using Vora.Application.Streaming;
using Vora.Domain.Entities.Media;
using Vora.Plugins;
using Vora.Transcoding;

namespace Vora.Application.Media;

public static class PartResolution
{
    public static readonly DateTime SizesStoredSince = new(2026, 10, 21, 0, 0, 0, DateTimeKind.Utc);

    public static string? Of(string filePath, IEnumerable<MediaVideoTrack> videoTracks) =>
        VideoResolution.InFileName(filePath) ?? Measured(CoverImageTracks.MainVideoTrack(videoTracks));

    public static bool AwaitsMeasuring(DateTime? lastAnalyzedAt, IEnumerable<MediaVideoTrack> videoTracks) =>
        lastAnalyzedAt < SizesStoredSince
        && CoverImageTracks.MainVideoTrack(videoTracks) is { } video
        && !CoverImageTracks.IsStillImageCodec(video.Codec)
        && (video.Width is null || video.Height is null);

    private static string? Measured(MediaVideoTrack? video)
    {
        if (video is not { Width: > 0 and var width, Height: > 0 and var height } || CoverImageTracks.IsStillImageCodec(video.Codec)) return null;
        return VideoResolution.OfPicture(OutputSize.HeightClass(new FrameSize(width, height)));
    }
}
