using Vora.Application.Media;
using Vora.Domain.Entities.Media;
using Vora.Plugins;

namespace Vora.Application.Posters;

public sealed record OverlayPartFacts(string? Resolution, string? VideoFormat, string? AudioCodec, bool HasMultipleAudio)
{
    public static OverlayPartFacts Of(IEnumerable<MediaPart> parts)
    {
        var all = parts.ToList();
        var bestPart = BestPart(all);
        var bestAudio = BestAudioTrack(all);
        return new OverlayPartFacts(
            bestPart?.Resolution,
            CoverImageTracks.MainVideoTrack(bestPart?.VideoTracks)?.HdrType,
            bestAudio?.Codec,
            OverlayAudioLanguages.HasMultiple(all.SelectMany(p => p.AudioTracks)));
    }

    public static MediaPart? BestPart(IEnumerable<MediaPart> parts) =>
        parts
            .OrderByDescending(p => VideoResolution.Height(p.Resolution))
            .ThenBy(p => p.Id)
            .FirstOrDefault();

    public static MediaAudioTrack? BestAudioTrack(IEnumerable<MediaPart> parts) =>
        parts
            .OrderBy(p => p.Id)
            .SelectMany(p => p.AudioTracks.OrderBy(a => a.StreamIndex))
            .OrderByDescending(AudioQualityTier)
            .ThenByDescending(a => a.Channels ?? 0)
            .FirstOrDefault();

    private static int AudioQualityTier(MediaAudioTrack track)
    {
        var codec = track.Codec?.ToLowerInvariant() ?? string.Empty;
        var title = track.Title?.ToLowerInvariant() ?? string.Empty;
        if (codec.Contains("truehd") || codec.Contains("dts-hd") || title.Contains("atmos")) return 3;
        if (codec.Contains("eac3") || codec.Contains("ac3") || (track.Channels ?? 0) >= 6) return 2;
        return 1;
    }
}
