using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Vora.Application.Streaming.ViewModels;
using Vora.Transcoding;

namespace Vora.Application.Streaming;

public static class HlsMasterPlaylist
{
    public static string FileName(Guid mediaItemId) => $"{mediaItemId}_master.m3u8";

    public static string? AudioCodecString(string? codec) => codec?.ToLowerInvariant() switch
    {
        "aac" => "mp4a.40.2",
        "ac3" => "ac-3",
        "eac3" => "ec-3",
        "mp3" => "mp4a.40.34",
        "flac" => "fLaC",
        _ => null
    };

    public static async Task<string?> WriteForDolbyVisionAsync(string directory, PlaybackDecisionVM decision, ITranscodeService transcodeService, ILogger logger, CancellationToken cancellationToken)
    {
        if (!decision.FragmentedMp4 || !HlsSegmentFormat.KeepsDolbyVision(decision)) return null;
        if (transcodeService.PackagingOf(decision.MediaItemId).DolbyVision is not { } dolbyVision) return null;

        var audio = AudioCodecString(PlaybackArguments.CopiesAudio(decision) ? decision.SourceAudioCodec : decision.TargetAudioCodec.ToString());
        if (decision.SelectedAudioStreamIndex is not null && audio is null)
        {
            logger.LogWarning("No HLS codec name for the audio of {MediaItemId}; its Dolby Vision stream is sent without a master playlist.", decision.MediaItemId);
            return null;
        }

        if (!await FragmentedMp4Segments.EnsureInitAsync(directory, decision.MediaItemId, transcodeService, logger, cancellationToken)) return null;
        var init = await File.ReadAllBytesAsync(Path.Combine(directory, FragmentedMp4Segments.InitFileName(decision.MediaItemId)), cancellationToken);
        if (FragmentedMp4Init.HevcCodecString(init) is not { } hevc)
        {
            logger.LogWarning("The init segment of {MediaItemId} has no HEVC configuration; its Dolby Vision stream is sent without a master playlist.", decision.MediaItemId);
            return null;
        }

        var fileName = FileName(decision.MediaItemId);
        var playlist = DolbyVision($"{decision.MediaItemId}.m3u8", hevc, dolbyVision, audio, decision.BandwidthKbps, decision.SourceWidth, decision.SourceHeight);
        await File.WriteAllTextAsync(Path.Combine(directory, fileName), playlist, cancellationToken);
        return fileName;
    }

    public static string DolbyVision(string mediaPlaylist, string hevcCodec, DolbyVisionConfiguration dolbyVision, string? audioCodec, int bandwidthKbps, int width, int height)
    {
        var video = dolbyVision.HasCompatibleBaseLayer ? hevcCodec : dolbyVision.CodecString;
        var codecs = audioCodec is null ? video : $"{video},{audioCodec}";
        long bandwidth = Math.Max(1, bandwidthKbps) * 1000L;

        var stream = new StringBuilder("#EXT-X-STREAM-INF:")
            .Append("BANDWIDTH=").Append(bandwidth.ToString(CultureInfo.InvariantCulture))
            .Append(",CODECS=\"").Append(codecs).Append('"');
        if (dolbyVision.HasCompatibleBaseLayer && dolbyVision.CompatibilityBrand is { } brand)
        {
            stream.Append(",SUPPLEMENTAL-CODECS=\"").Append(dolbyVision.CodecString).Append('/').Append(brand).Append('"');
        }
        if (width > 0 && height > 0)
        {
            stream.Append(",RESOLUTION=").Append(width.ToString(CultureInfo.InvariantCulture)).Append('x').Append(height.ToString(CultureInfo.InvariantCulture));
        }
        stream.Append(",VIDEO-RANGE=").Append(dolbyVision.VideoRange);

        var playlist = new StringBuilder();
        playlist.Append("#EXTM3U\n");
        playlist.Append("#EXT-X-VERSION:7\n");
        playlist.Append("#EXT-X-INDEPENDENT-SEGMENTS\n");
        playlist.Append(stream).Append('\n');
        playlist.Append(mediaPlaylist).Append('\n');
        return playlist.ToString();
    }
}
