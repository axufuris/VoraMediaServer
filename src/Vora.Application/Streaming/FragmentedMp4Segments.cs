using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Vora.Application.Streaming.ViewModels;
using Vora.Transcoding;

namespace Vora.Application.Streaming;

public sealed record FragmentedMp4Packaging(DolbyVisionConfiguration? DolbyVision, string? AudioCodec = null, bool ConvertsProfileSeven = false)
{
    public static readonly FragmentedMp4Packaging Plain = new((DolbyVisionConfiguration?)null);

    public static FragmentedMp4Packaging Of(PlaybackDecisionVM decision)
    {
        var audioCodec = PlaybackArguments.CopiesAudio(decision) ? decision.SourceAudioCodec : decision.TargetAudioCodec.ToString();
        if (decision.ConvertsDolbyVisionProfile7 && decision.DolbyVision is { } source && ProfileSevenConversion.Converts(source))
        {
            return new(ProfileSevenConversion.Delivered(source), audioCodec, ConvertsProfileSeven: true);
        }
        return new(decision.DolbyVision, audioCodec);
    }
}

public static class FragmentedMp4Segments
{
    private static readonly TimeSpan RunLimit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan InitPoll = TimeSpan.FromMilliseconds(250);
    private const int InitPolls = 40;

    public static string InitFileName(Guid mediaItemId) => $"{mediaItemId}_init.mp4";

    public static string SegmentFileName(Guid mediaItemId, int segmentIndex) => $"{mediaItemId}_{segmentIndex.ToString(CultureInfo.InvariantCulture)}.m4s";

    public static bool IsInitFileName(string fileName, out Guid mediaItemId)
    {
        mediaItemId = Guid.Empty;
        const string suffix = "_init.mp4";
        return fileName.EndsWith(suffix, StringComparison.Ordinal)
            && Guid.TryParse(fileName.AsSpan(0, fileName.Length - suffix.Length), out mediaItemId);
    }

    public static IReadOnlyList<string> Arguments(string transportStreamPath, string workDirectory, bool audioIsAac, bool videoIsHevc = true)
    {
        var arguments = new List<string>
        {
            "-hide_banner", "-nostats", "-loglevel", "error", "-y", "-copyts",
            "-i", transportStreamPath,
            "-map", "0:v:0", "-map", "0:a:0?",
            "-c", "copy",
        };
        if (audioIsAac) arguments.AddRange(["-bsf:a", "aac_adtstoasc"]);
        if (videoIsHevc) arguments.AddRange(["-tag:v", "hvc1"]);
        arguments.AddRange(
        [
            "-f", "hls", "-hls_time", "3600", "-hls_playlist_type", "vod", "-hls_list_size", "0",
            "-hls_segment_type", "fmp4",
            "-hls_segment_options", "movflags=+frag_discont+skip_sidx:use_editlist=0:avoid_negative_ts=disabled",
            "-hls_fmp4_init_filename", "init.mp4",
            "-hls_segment_filename", MuxerPath.For(Path.Combine(workDirectory, "segment%d.m4s")),
            MuxerPath.For(Path.Combine(workDirectory, "index.m3u8")),
        ]);
        return arguments;
    }

    public static async Task<bool> EnsureInitAsync(string directory, Guid mediaItemId, ITranscodeService transcodeService, ILogger logger, CancellationToken cancellationToken)
    {
        var initPath = Path.Combine(directory, InitFileName(mediaItemId));
        for (var poll = 0; poll < InitPolls; poll++)
        {
            if (File.Exists(initPath)) return true;
            if (FirstWrittenSegment(directory, mediaItemId) is { } first
                && await transcodeService.EnsureSegmentAvailableAsync(mediaItemId, first, cancellationToken) == SegmentAvailability.Ready)
            {
                return await EnsureAsync(directory, mediaItemId, first, transcodeService.PackagingOf(mediaItemId), logger, cancellationToken) && File.Exists(initPath);
            }
            await Task.Delay(InitPoll, cancellationToken);
        }
        return false;
    }

    public static Task<bool> EnsureAsync(string directory, Guid mediaItemId, int segmentIndex, ILogger logger, CancellationToken cancellationToken) =>
        EnsureAsync(directory, mediaItemId, segmentIndex, FragmentedMp4Packaging.Plain, logger, cancellationToken);

    public static async Task<bool> EnsureAsync(string directory, Guid mediaItemId, int segmentIndex, FragmentedMp4Packaging packaging, ILogger logger, CancellationToken cancellationToken)
    {
        var segmentPath = Path.Combine(directory, SegmentFileName(mediaItemId, segmentIndex));
        var initPath = Path.Combine(directory, InitFileName(mediaItemId));
        if (File.Exists(segmentPath) && File.Exists(initPath)) return true;

        var transportStream = Path.Combine(directory, $"{mediaItemId}_{segmentIndex.ToString(CultureInfo.InvariantCulture)}.ts");
        if (!File.Exists(transportStream)) return false;

        var workDirectory = Path.Combine(directory, $"_fmp4_{mediaItemId}_{segmentIndex.ToString(CultureInfo.InvariantCulture)}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(workDirectory);
        try
        {
            var codecs = await SegmentCodecsAsync(transportStream, logger, cancellationToken);
            var audioIsAac = string.Equals(codecs.Audio, "aac", StringComparison.OrdinalIgnoreCase);
            var videoIsHevc = codecs.Video is null || string.Equals(codecs.Video, "hevc", StringComparison.OrdinalIgnoreCase);
            if (!await RunAsync(ToolPaths.Ffmpeg, Arguments(transportStream, workDirectory, audioIsAac, videoIsHevc), logger, cancellationToken)) return false;

            var producedSegment = Path.Combine(workDirectory, "segment0.m4s");
            var producedInit = Path.Combine(workDirectory, "init.mp4");
            if (!File.Exists(producedSegment) || !File.Exists(producedInit)) return false;
            if (packaging.ConvertsProfileSeven && !await ConvertProfileSevenAsync(producedInit, producedSegment, workDirectory, mediaItemId, segmentIndex, logger, cancellationToken)) return false;

            if (!File.Exists(initPath))
            {
                if (packaging.DolbyVision is { } dolbyVision) await AddDolbyVisionAsync(producedInit, dolbyVision, logger, cancellationToken);
                Publish(producedInit, initPath);
            }
            Publish(producedSegment, segmentPath);
            return true;
        }
        finally
        {
            try
            {
                Directory.Delete(workDirectory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogDebug("Could not remove the fragmented MP4 work folder {Folder}.", workDirectory);
            }
        }
    }

    private static async Task<bool> ConvertProfileSevenAsync(string initPath, string segmentPath, string workDirectory, Guid mediaItemId, int segmentIndex, ILogger logger, CancellationToken cancellationToken)
    {
        var init = await File.ReadAllBytesAsync(initPath, cancellationToken);
        var segment = await File.ReadAllBytesAsync(segmentPath, cancellationToken);
        var converted = await ProfileSevenConversion.ConvertAsync(init, segment, workDirectory, logger, cancellationToken);
        if (converted is null)
        {
            converted = ProfileSevenConversion.WithoutDolbyVision(init, segment);
            if (converted is null)
            {
                logger.LogWarning("Segment {Segment} of {MediaItemId} could not be read to rewrite its Dolby Vision profile 7 as 8.1.", segmentIndex, mediaItemId);
                return false;
            }
            logger.LogWarning("Segment {Segment} of {MediaItemId} could not have its Dolby Vision profile 7 rewritten as 8.1; it goes out with its HDR10 picture only.", segmentIndex, mediaItemId);
        }
        await File.WriteAllBytesAsync(segmentPath, converted, cancellationToken);
        return true;
    }

    private static async Task AddDolbyVisionAsync(string initPath, DolbyVisionConfiguration dolbyVision, ILogger logger, CancellationToken cancellationToken)
    {
        var init = await File.ReadAllBytesAsync(initPath, cancellationToken);
        if (FragmentedMp4Init.WithDolbyVision(init, dolbyVision) is { } patched)
        {
            await File.WriteAllBytesAsync(initPath, patched, cancellationToken);
            return;
        }
        logger.LogWarning("The init segment has no HEVC sample entry to mark as Dolby Vision profile {Profile}; it is served without it.", dolbyVision.Profile);
    }

    internal static int? FirstWrittenSegment(string directory, Guid mediaItemId) =>
        Directory.EnumerateFiles(directory, $"{mediaItemId}_*.ts")
            .Select(Path.GetFileNameWithoutExtension)
            .Select(name => name is not null && int.TryParse(name.AsSpan(name.LastIndexOf('_') + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var index) ? index : (int?)null)
            .Min();

    private static void Publish(string produced, string destination)
    {
        try
        {
            File.Move(produced, destination, overwrite: true);
        }
        catch (IOException) when (File.Exists(destination))
        {
        }
    }

    internal static SegmentCodecs ReadCodecs(string output)
    {
        string? video = null, audio = null;
        foreach (var line in output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var name = fields.FirstOrDefault(field => field is not ("video" or "audio"));
            if (name is null) continue;
            if (fields.Contains("video")) video ??= name;
            else if (fields.Contains("audio")) audio ??= name;
        }
        return new SegmentCodecs(video, audio);
    }

    internal sealed record SegmentCodecs(string? Video, string? Audio);

    private static async Task<SegmentCodecs> SegmentCodecsAsync(string transportStreamPath, ILogger logger, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo { FileName = ToolPaths.Ffprobe, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in new[] { "-v", "error", "-show_entries", "stream=codec_name,codec_type", "-of", "csv=p=0", transportStreamPath })
        {
            info.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(info);
            if (process is null) return new SegmentCodecs(null, null);
            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            return ReadCodecs(output);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not read the codecs of {Segment}.", Path.GetFileName(transportStreamPath));
            return new SegmentCodecs(null, null);
        }
    }

    private static async Task<bool> RunAsync(string fileName, IReadOnlyList<string> arguments, ILogger logger, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo { FileName = fileName, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(info);
            if (process is null) return false;
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(RunLimit);
            try
            {
                await process.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                cancellationToken.ThrowIfCancellationRequested();
                logger.LogWarning("Packaging a segment as fragmented MP4 took longer than {Seconds}s.", RunLimit.TotalSeconds);
                return false;
            }

            if (process.ExitCode == 0) return true;
            logger.LogWarning("Packaging a segment as fragmented MP4 failed (exit {Code}): {Error}", process.ExitCode, (await error).Trim());
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not run ffmpeg to package a segment as fragmented MP4.");
            return false;
        }
    }
}
