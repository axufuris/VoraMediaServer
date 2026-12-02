using System.Text.Json.Serialization;
using Vora.Application.Settings;
using Vora.Infrastructure.Settings;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;

namespace Vora.Worker.SelfTest;

internal sealed record SelfTestReport(
    WorkerVersion Worker,
    string? Ffmpeg,
    HostFacts Host,
    IReadOnlyList<GpuDevice> Gpus,
    IReadOnlyList<HardwareTestReport> HardwareTests,
    HardwareAccelerator? AutoPick,
    TranscodeTestReport Transcodes)
{
    [JsonPropertyOrder(-1)]
    public bool Passed => Transcodes.Runs.Any(run => run.Hardware is null && run.Passed);
}

internal sealed record ProbeReport(bool Passed, double Seconds, string? Detail)
{
    public static ProbeReport From(ProbeOutcome outcome) => new(
        outcome.Success,
        Math.Round(outcome.Elapsed.TotalSeconds, 2),
        outcome.Success ? NullIfBlank(outcome.Detail) : HardwareResolver.DetailOrUnknown(outcome));

    private static string? NullIfBlank(string text) => string.IsNullOrWhiteSpace(text) ? null : text;
}

internal sealed record HardwareTestReport(HardwareAccelerator Hardware, ProbeReport H264, ProbeReport? Hevc10Bit, ProbeReport? VulkanTonemap)
{
    [JsonPropertyOrder(-1)]
    public string Name => HardwareText.Describe(Hardware);

    public bool Passed => H264.Passed;
}

internal sealed record TranscodeTestReport(double? SourceSeconds, string? Problem, IReadOnlyList<TranscodeRunReport> Runs);

internal sealed record TranscodeRunReport(
    HardwareAccelerator? Hardware,
    bool Passed,
    int Segments,
    int PlannedSegments,
    double? Fps,
    double? Speed,
    double Seconds,
    int? ExitCode,
    string? Output,
    string? Failure,
    IReadOnlyList<string> Stderr)
{
    [JsonPropertyOrder(-1)]
    public string Name => HardwareText.Describe(Hardware);
}

internal static class HardwareText
{
    public static string Describe(HardwareAccelerator? hardware) =>
        hardware is null ? "CPU" : $"{HardwareArguments.Label(hardware.Type)} on {HardwareResolver.DeviceText(hardware.Device)}";
}
