using Vora.Application.Streaming;
using Vora.Domain.Entities.Media;
using Vora.Plugins;
using Vora.Transcoding;

namespace Vora.Application.Media;

public static class PartResolution
{
    public static readonly DateTime SizesStoredSince = new(2026, 10, 21, 0, 0, 0, DateTimeKind.Utc);

    private const int SmallestHdHeight = 720;

    public static string? Of(string filePath, IEnumerable<MediaVideoTrack> videoTracks)
    {
        var named = VideoResolution.InFileName(filePath);
        var measured = Measured(CoverImageTracks.MainVideoTrack(videoTracks));
        if (named == null || measured == null) return measured ?? named;
        return BothBelowHd(named, measured) || VideoResolution.NamesA3DPicture(filePath) ? named : measured;
    }

    public static bool Contradicts(string? label, string? resolution) =>
        resolution != null
        && VideoResolution.Height(label) != VideoResolution.Height(resolution)
        && (string.IsNullOrWhiteSpace(label) || !BothBelowHd(label, resolution));

    public static bool ContradictsPicture(string? label, int width, int height) =>
        Contradicts(label, VideoResolution.OfPicture(OutputSize.HeightClass(new FrameSize(width, height))));

    public static bool AwaitsMeasuring(DateTime? lastAnalyzedAt, IEnumerable<MediaVideoTrack> videoTracks) =>
        lastAnalyzedAt < SizesStoredSince
        && CoverImageTracks.MainVideoTrack(videoTracks) is { } video
        && !CoverImageTracks.IsStillImageCodec(video.Codec)
        && (video.Width is null || video.Height is null);

    private static bool BothBelowHd(string label, string other) =>
        VideoResolution.Height(label) is > 0 and < SmallestHdHeight && VideoResolution.Height(other) is > 0 and < SmallestHdHeight;

    private static string? Measured(MediaVideoTrack? video)
    {
        if (video is not { Width: > 0 and var width, Height: > 0 and var height } || CoverImageTracks.IsStillImageCodec(video.Codec)) return null;
        return VideoResolution.OfPicture(OutputSize.HeightClass(new FrameSize(width, height)));
    }
}
