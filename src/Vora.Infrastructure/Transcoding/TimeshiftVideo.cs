using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Vora.Application.Iptv;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Infrastructure.Analysis;
using Vora.Infrastructure.Processes;
using Vora.Transcoding;

namespace Vora.Infrastructure.Transcoding;

public sealed class TimeshiftVideo : ITimeshiftVideo
{
    // As long as the other segment probes get. A probe that is given up on costs the channel its captions, and a busy server can need more than 5 seconds.
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(20);
    private const int CaptionProbeFrames = 30;
    private const string ClosedCaptionSideData = "ATSC A53 Part 4 Closed Captions";
    private static readonly HashSet<string> InterlacedFieldOrders = new(StringComparer.OrdinalIgnoreCase) { "tt", "bb", "tb", "bt" };

    private readonly ISystemSettingsRepository _settings;
    private readonly IHardwareCapabilityService _hardware;
    private readonly IEncodeSlots _slots;
    private readonly ILogger<TimeshiftVideo> _logger;

    public TimeshiftVideo(ISystemSettingsRepository settings, IHardwareCapabilityService hardware, IEncodeSlots slots, ILogger<TimeshiftVideo> logger)
    {
        _settings = settings;
        _hardware = hardware;
        _slots = slots;
        _logger = logger;
    }

    public Task<LiveVideoFormat?> ReadFormatAsync(string segmentPath, CancellationToken cancellationToken = default) =>
        ProbeAsync(ProbeArguments(segmentPath), ParseFormat, segmentPath, cancellationToken);

    public Task<LiveStreamTracks?> ReadStreamTracksAsync(string segmentPath, CancellationToken cancellationToken = default) =>
        ProbeAsync(TrackProbeArguments(segmentPath), ParseStreamTracks, segmentPath, cancellationToken);

    private async Task<T?> ProbeAsync<T>(IReadOnlyList<string> arguments, Func<string, T?> parse, string segmentPath, CancellationToken cancellationToken) where T : class
    {
        var processInfo = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffprobe,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments) processInfo.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(processInfo);
            if (process == null) return null;

            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            if (!await process.WaitForExitWithTimeoutAsync(ProbeTimeout, _logger, cancellationToken) || process.ExitCode != 0) return null;
            return parse(await output);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not probe the live segment {Segment}.", segmentPath);
            return null;
        }
    }

    public async Task<TimeshiftVideoArguments> EncodeArgumentsAsync(LiveVideoEncode encode, Guid viewerKey, bool onCpu, CancellationToken cancellationToken = default)
    {
        var settings = await _settings.GetSettingsAsync();
        if (settings.DisableVideoTranscoding)
        {
            _logger.LogWarning("Video transcoding is turned off, so timeshift copies the channel's video although the player can't play it.");
            return TimeshiftVideoArguments.Copy;
        }

        var encoder = onCpu ? null : await HardwareEncoderChoice.ResolveAsync(settings, _hardware, cancellationToken);
        var slot = _slots.Assign(viewerKey, gpuReady: encoder is not null, settings.MaxGpuTranscodes, settings.MaxCpuTranscodes);
        if (slot.Refusal is { } refusal) throw new EncodeLimitReachedException($"{refusal} This channel has to be transcoded for this device, so it can't start until another stream ends.");

        return TimeshiftVideoArgumentsBuilder.Build(encode, slot.OnGpu ? encoder : null, Math.Clamp(settings.LiveTvX264Preset, 0, 4));
    }

    internal static IReadOnlyList<string> ProbeArguments(string segmentPath) =>
    [
        "-v", "error",
        "-select_streams", "v:0",
        "-show_entries", "stream=codec_name,profile,level,height,field_order,avg_frame_rate,r_frame_rate",
        "-of", "json",
        segmentPath,
    ];

    internal static IReadOnlyList<string> TrackProbeArguments(string segmentPath) =>
    [
        "-v", "error",
        "-select_streams", "v:0",
        "-read_intervals", $"%+#{CaptionProbeFrames}",
        "-show_entries", "frame=media_type:frame_side_data=side_data_type",
        "-of", "json",
        segmentPath,
    ];

    internal static LiveStreamTracks? ParseStreamTracks(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("frames", out var frames) || frames.ValueKind != JsonValueKind.Array) return null;

        var hasVideo = false;
        var hasClosedCaptions = false;
        foreach (var frame in frames.EnumerateArray())
        {
            if (Text(frame, "media_type") != "video") continue;
            hasVideo = true;
            if (frame.TryGetProperty("side_data_list", out var sideData)
                && sideData.ValueKind == JsonValueKind.Array
                && sideData.EnumerateArray().Any(entry => Text(entry, "side_data_type") == ClosedCaptionSideData))
            {
                hasClosedCaptions = true;
            }
        }
        return new LiveStreamTracks(hasVideo, hasClosedCaptions);
    }

    internal static LiveVideoFormat? ParseFormat(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("streams", out var streams)
            || streams.ValueKind != JsonValueKind.Array
            || streams.GetArrayLength() == 0)
        {
            return null;
        }

        var stream = streams[0];
        if (Text(stream, "codec_name") is not { } codec) return null;

        var geometry = VideoGeometry.Read(stream);
        var interlaced = Text(stream, "field_order") is { } fieldOrder && InterlacedFieldOrders.Contains(fieldOrder);
        return new LiveVideoFormat(codec, Text(stream, "profile"), Level(stream), geometry.Height, geometry.FrameRate, interlaced);
    }

    private static string? Text(JsonElement stream, string name) =>
        stream.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text
            : null;

    private static int? Level(JsonElement stream) =>
        stream.TryGetProperty("level", out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var level) && level > 0
            ? level
            : null;
}
