using System.Globalization;
using Vora.Application.Books.Details;
using Vora.Application.Media;
using Vora.Application.Streaming;
using Vora.Application.Streaming.ViewModels;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins;
using Vora.Transcoding;

namespace Vora.Application.Downloads.Copies;

public static class OfflineCopyRules
{
    public const double WorthShrinking = 1.5;
    private const double EdgeTolerance = 1.02;
    private const int UnknownSourceKbps = 20_000;

    public static bool IsSmaller(OfflineQuality quality) => quality != OfflineQuality.Original;

    public static FrameSize Box(OfflineQuality quality) => quality == OfflineQuality.P720 ? new FrameSize(1280, 720) : new FrameSize(1920, 1080);

    public static int TargetKbps(OfflineQuality quality) => quality == OfflineQuality.P720 ? 4_000 : 8_000;

    public static bool FitsPicture(MediaPart part, OfflineQuality quality)
    {
        if (!IsSmaller(quality) || SizeOf(part) is not { } size) return true;
        var box = Box(quality);
        return Math.Max(size.Width, size.Height) <= box.Width * EdgeTolerance && Math.Min(size.Width, size.Height) <= box.Height * EdgeTolerance;
    }

    public static bool IsLight(MediaPart part, OfflineQuality quality) =>
        !IsSmaller(quality) || SourceKbps(part) is not { } kbps || kbps <= TargetKbps(quality) * WorthShrinking;

    public static MediaPart? PickSource(IEnumerable<MediaPart> parts, OfflineQuality quality) =>
        parts.Where(part => CoverImageTracks.MainVideoTrack(part.VideoTracks) != null)
            .OrderBy(part => IsAtLeast(part, quality) ? 0 : 1)
            .ThenBy(part => IsHdr(part) ? 1 : 0)
            .ThenBy(part => IsAtLeast(part, quality) ? Pixels(part) : -Pixels(part))
            .ThenByDescending(part => part.OverallBitrate)
            .ThenBy(part => part.Id)
            .FirstOrDefault();

    public static long EstimateBytes(MediaPart part, OfflineQuality quality)
    {
        var seconds = part.Duration?.TotalSeconds ?? 0;
        var kbps = Rate(part, quality).TargetKbps + Audio(part).Count * CopyArguments.AudioKbps;
        return (long)(seconds * kbps * 1000 / 8);
    }

    public static PlaybackDecisionVM Decision(MediaPart part, OfflineQuality quality)
    {
        var video = CoverImageTracks.MainVideoTrack(part.VideoTracks);
        var source = SizeOf(part);
        var output = source is { } size ? Fit(size, quality) : (FrameSize?)null;
        return new PlaybackDecisionVM
        {
            Decision = StreamingState.Transcode,
            VideoStrategy = "Transcode",
            AudioStrategy = "Transcode",
            TargetVideoCodec = VideoCodec.H264,
            TargetAudioCodec = AudioCodec.Aac,
            TargetAudioChannels = 2,
            TargetContainer = "mp4",
            BandwidthKbps = Rate(part, quality).MaxKbps,
            SourceHdrType = video?.HdrType,
            OutputHdrType = "SDR",
            SourceVideoCodec = video?.Codec,
            SourceWidth = source?.Width ?? 0,
            SourceHeight = source?.Height ?? 0,
            SourceIsTurned = PictureTurn.IsTurned(video?.Rotation),
            OutputWidth = output?.Width ?? 0,
            OutputHeight = output?.Height ?? Box(quality).Height,
            SelectedVideoStreamIndex = video?.StreamIndex,
            SourceDurationSeconds = part.Duration?.TotalSeconds ?? 0
        };
    }

    public static List<CopyAudio> Audio(MediaPart part)
    {
        var inOrder = part.AudioTracks.OrderByDescending(track => track.IsDefault).ThenBy(track => track.StreamIndex).ToList();
        var main = inOrder.Where(track => !PlaybackWish.IsCommentary(track.Title)).ToList();
        return (main.Count > 0 ? main : inOrder)
            .DistinctBy(track => LanguageCode(track.Language) ?? track.Language?.Trim().ToLowerInvariant() ?? string.Empty)
            .Select(track => new CopyAudio(track.StreamIndex, LanguageCode(track.Language), track.Title))
            .ToList();
    }

    internal static string? LanguageCode(string? language)
    {
        if (BookLanguages.CodeFor(language) is { } code) return CultureInfo.GetCultureInfo(code).ThreeLetterISOLanguageName;
        return MetadataLanguageCodes.Normalize(language) is { Length: 3 } other && other.All(char.IsAsciiLetter) ? other : null;
    }

    public static List<MediaSubtitleTrack> EmbeddedText(MediaPart part) =>
        part.SubtitleTracks
            .Where(track => !track.IsExternal && !BestPathDecisionManager.IsImageSubtitleCodec(track.Codec))
            .OrderBy(track => track.StreamIndex)
            .ToList();

    public static SubtitleSource SourceOf(MediaPart part, MediaSubtitleTrack track) =>
        track.ExternalFilePath is { } path
            ? SubtitleSource.External(part.FilePath, path)
            : SubtitleSource.Embedded(part.FilePath, track.StreamIndex, part.SubtitleTracks.Count(other => !other.IsExternal && other.StreamIndex < track.StreamIndex));

    internal static FrameSize Fit(FrameSize source, OfflineQuality quality)
    {
        var box = Box(quality);
        return OutputSize.Fit(source, source.Height > source.Width ? new FrameSize(box.Height, box.Width) : box);
    }

    private static VideoRate Rate(MediaPart part, OfflineQuality quality)
    {
        var video = CoverImageTracks.MainVideoTrack(part.VideoTracks);
        var source = SizeOf(part);
        return VideoBitrate.For(
            VideoKbps(part) ?? UnknownSourceKbps,
            video?.Codec,
            video?.BitDepth,
            source,
            source is { } size ? Fit(size, quality) : null,
            VideoCodec.H264,
            ceilingKbps: 0,
            TargetKbps(quality));
    }

    private static int? VideoKbps(MediaPart part) =>
        CoverImageTracks.MainVideoTrack(part.VideoTracks)?.Bitrate is > 0 and var bits ? (int)(bits / 1000) : SourceKbps(part);

    private static int? SourceKbps(MediaPart part)
    {
        if (part is { FileSizeBytes: > 0 and var bytes, Duration.TotalSeconds: > 0 and var seconds }) return (int)Math.Min(int.MaxValue, bytes * 8 / seconds / 1000);
        return part.OverallBitrate is > 0 and var bits ? (int)(bits / 1000) : null;
    }

    private static bool IsAtLeast(MediaPart part, OfflineQuality quality)
    {
        if (SizeOf(part) is not { } size) return true;
        var box = Box(quality);
        return Math.Max(size.Width, size.Height) >= box.Width || Math.Min(size.Width, size.Height) >= box.Height;
    }

    private static bool IsHdr(MediaPart part) => PlaybackArguments.KeepsDynamicRange(CoverImageTracks.MainVideoTrack(part.VideoTracks)?.HdrType);

    private static long Pixels(MediaPart part) => SizeOf(part)?.Pixels ?? 0;

    private static FrameSize? SizeOf(MediaPart part) =>
        CoverImageTracks.MainVideoTrack(part.VideoTracks) is { } video
            ? PictureTurn.Displayed(video.Width, video.Height, video.Rotation) ?? OutputSize.Source(null, null, part.Resolution)
            : null;
}
