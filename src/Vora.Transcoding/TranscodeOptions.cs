using Vora.Domain.Entities.Settings;

namespace Vora.Transcoding;

internal sealed record TranscodeOptions(
    int TranscodeQuality = 0,
    bool EnableHevcOptimization = true,
    bool EnableHdrToneMapping = true,
    string TonemappingAlgorithm = "hable",
    string HdrTonemapQuality = "Auto",
    string HdrTranscodeDownscale = "Auto")
{
    public static TranscodeOptions From(ServerSetting settings) => new(
        settings.TranscodeQuality,
        settings.EnableHevcOptimization,
        settings.EnableHdrToneMapping,
        settings.TonemappingAlgorithm,
        settings.HdrTonemapQuality,
        settings.HdrTranscodeDownscale);
}
