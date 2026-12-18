using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Vora.Application.Streaming;
using Vora.Infrastructure.Processes;
using Vora.Transcoding;

namespace Vora.Infrastructure.Analysis;

public sealed record DolbyVisionRecord(int? BaseLayerCompatibility, int? Profile = null);

public sealed record HdrProbeResult(string? HdrType, DolbyVisionConfiguration? DolbyVision = null);

public static class HdrClassifier
{
    private const string DolbyVisionRecordType = "DOVI configuration record";
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromMinutes(2);

    private static readonly HashSet<string> StandardDynamicRangeTransfers = new(StringComparer.OrdinalIgnoreCase)
    {
        "bt709", "bt470m", "bt470bg", "smpte170m", "smpte240m", "iec61966-2-1", "iec61966-2-4", "bt1361e", "bt2020-10", "bt2020-12",
    };

    public static string? Classify(JsonElement stream)
    {
        var transfer = stream.TryGetProperty("color_transfer", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        return Classify(transfer, ReadDolbyVision(stream));
    }

    public static int? DolbyVisionProfile(JsonElement stream) =>
        DynamicRange.IsDolbyVision(Classify(stream)) ? ReadDolbyVision(stream)?.Profile : null;

    public static string? Classify(string? colorTransfer, DolbyVisionRecord? dolbyVision)
    {
        var baseLayer = colorTransfer?.ToLowerInvariant() switch
        {
            "smpte2084" => "HDR10",
            "arib-std-b67" => "HLG",
            _ => null,
        };

        if (dolbyVision is null) return baseLayer;
        if (baseLayer is not null) return $"DoVi/{baseLayer}";
        return HasStandardDynamicRangeBaseLayer(colorTransfer, dolbyVision) ? null : "DoVi";
    }

    public static bool HasNoKnownBaseLayer(string? hdrType) => DynamicRange.HasNoKnownBaseLayer(hdrType);

    public static async Task<HdrProbeResult?> ProbeAsync(string filePath, int? streamIndex, ILogger logger, CancellationToken cancellationToken = default)
    {
        var processInfo = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffprobe,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        processInfo.ArgumentList.Add("-v");
        processInfo.ArgumentList.Add("quiet");
        processInfo.ArgumentList.Add("-print_format");
        processInfo.ArgumentList.Add("json");
        processInfo.ArgumentList.Add("-select_streams");
        processInfo.ArgumentList.Add(streamIndex is { } index ? index.ToString(CultureInfo.InvariantCulture) : "v:0");
        processInfo.ArgumentList.Add("-show_streams");
        processInfo.ArgumentList.Add(filePath);

        try
        {
            using var process = Process.Start(processInfo);
            if (process == null) return null;

            var json = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitWithTimeoutAsync(ProbeTimeout, logger, cancellationToken);
            return ReadProbe(json);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not read the dynamic range of {FilePath}; keeping the scanned value.", filePath);
            return null;
        }
    }

    internal static HdrProbeResult? ReadProbe(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("streams", out var streams) || streams.ValueKind != JsonValueKind.Array) return null;
            if (streams.GetArrayLength() == 0) return null;
            var hdrType = Classify(streams[0]);
            return new HdrProbeResult(hdrType, DynamicRange.IsDolbyVision(hdrType) ? DolbyVisionConfigurationOf(streams[0]) : null);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool HasStandardDynamicRangeBaseLayer(string? colorTransfer, DolbyVisionRecord dolbyVision) =>
        colorTransfer is not null
        && StandardDynamicRangeTransfers.Contains(colorTransfer)
        && dolbyVision.BaseLayerCompatibility > 0;

    public static DolbyVisionConfiguration? DolbyVisionConfigurationOf(JsonElement stream)
    {
        if (!stream.TryGetProperty("side_data_list", out var sideDataList) || sideDataList.ValueKind != JsonValueKind.Array) return null;

        foreach (var sideData in sideDataList.EnumerateArray())
        {
            if (!sideData.TryGetProperty("side_data_type", out var type) || type.GetString() != DolbyVisionRecordType) continue;
            if (Number(sideData, "dv_profile") is not { } profile || Number(sideData, "dv_level") is not { } level) return null;
            return new DolbyVisionConfiguration(
                profile,
                level,
                Number(sideData, "dv_bl_signal_compatibility_id") ?? 0,
                Number(sideData, "rpu_present_flag") != 0,
                Number(sideData, "el_present_flag") == 1,
                Number(sideData, "bl_present_flag") != 0);
        }

        return null;
    }

    private static DolbyVisionRecord? ReadDolbyVision(JsonElement stream)
    {
        if (!stream.TryGetProperty("side_data_list", out var sideDataList) || sideDataList.ValueKind != JsonValueKind.Array) return null;

        foreach (var sideData in sideDataList.EnumerateArray())
        {
            if (!sideData.TryGetProperty("side_data_type", out var type) || type.GetString() != DolbyVisionRecordType) continue;
            return new DolbyVisionRecord(
                Number(sideData, "dv_bl_signal_compatibility_id"),
                Number(sideData, "dv_profile"));
        }

        return null;
    }

    private static int? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;
}
