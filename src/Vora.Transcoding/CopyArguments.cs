using System.Globalization;
using Vora.Application.Streaming.ViewModels;
using Vora.Infrastructure.Transcoding;

namespace Vora.Transcoding;

public sealed record CopyAudio(int StreamIndex, string? Language, string? Title);

internal static class CopyArguments
{
    public const int AudioKbps = 160;

    public static List<string> Build(
        string sourceFile,
        string outputFile,
        PlaybackDecisionVM decision,
        IReadOnlyList<CopyAudio> audio,
        TranscodeOptions options,
        TranscodeHardware? hardware,
        TranscodeHost host)
    {
        var args = PlaybackArguments.Video(
            sourceFile,
            decision,
            options with { EnableHdrToneMapping = true },
            hardware,
            SegmentLaunch.Uniform(0),
            host);

        foreach (var track in audio) args.AddRange(["-map", $"0:{track.StreamIndex.ToString(CultureInfo.InvariantCulture)}"]);
        if (audio.Count == 0) args.Add("-an");
        else args.AddRange(["-c:a", "aac", "-ac", "2", "-b:a", $"{AudioKbps}k"]);

        args.AddRange(["-map_metadata", "-1", "-map_chapters", "-1"]);
        for (var index = 0; index < audio.Count; index++)
        {
            var track = audio[index];
            if (!string.IsNullOrWhiteSpace(track.Language)) args.AddRange([$"-metadata:s:a:{index}", $"language={track.Language}"]);
            if (!string.IsNullOrWhiteSpace(track.Title)) args.AddRange([$"-metadata:s:a:{index}", $"handler_name={track.Title}"]);
            args.AddRange([$"-disposition:a:{index}", index == 0 ? "default" : "0"]);
        }

        args.AddRange(["-max_muxing_queue_size", "4096", "-movflags", "+faststart", "-f", "mp4", "-y", outputFile]);
        return args;
    }
}
