using Vora.Application.Streaming;
using Vora.Domain.Entities.Media;
using Vora.Plugins.Providers.Local;
using Vora.Transcoding;

namespace Vora.Application.Media;

public static class PartResolution
{
    private static readonly (int MinHeight, string Label)[] Labels =
    [
        (1800, "2160p"),
        (1300, "1440p"),
        (900, "1080p"),
        (650, "720p"),
        (560, "576p"),
        (400, "480p"),
    ];

    public static string? Of(string filePath, IEnumerable<MediaVideoTrack> videoTracks) =>
        HomeVideoNames.Resolution(filePath) ?? Measured(CoverImageTracks.MainVideoTrack(videoTracks));

    public static bool AwaitsMeasuring(IEnumerable<MediaVideoTrack> videoTracks) =>
        CoverImageTracks.MainVideoTrack(videoTracks) is { } video
        && !CoverImageTracks.IsStillImageCodec(video.Codec)
        && (video.Width is null || video.Height is null);

    public static int Rank(string? resolution)
    {
        if (string.IsNullOrWhiteSpace(resolution)) return 0;
        if (resolution.Contains("4k", StringComparison.OrdinalIgnoreCase)) return 2160;
        var digits = new string(resolution.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var height) ? height : 0;
    }

    private static string? Measured(MediaVideoTrack? video)
    {
        if (video is not { Width: > 0 and var width, Height: > 0 and var height } || CoverImageTracks.IsStillImageCodec(video.Codec)) return null;

        var heightClass = OutputSize.HeightClass(new FrameSize(width, height));
        return Labels.FirstOrDefault(label => heightClass >= label.MinHeight).Label;
    }
}
