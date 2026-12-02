using System.Text;
using Vora.Infrastructure.Settings;

namespace Vora.Worker.SelfTest;

internal static class SelfTestText
{
    private const int NameWidth = 36;

    public static string Write(SelfTestReport report)
    {
        var text = new StringBuilder();
        void Line(FormattableString line) => text.AppendLine(FormattableString.Invariant(line));

        Line($"{report.Worker.Describe()}");
        Line($"FFmpeg: {report.Ffmpeg ?? "not found"}");
        Line($"Host: jellyfin-ffmpeg {YesNo(report.Host.JellyfinFfmpeg)}, WSL2 {YesNo(report.Host.Wsl2)}, NVIDIA Vulkan ICD {YesNo(report.Host.NvidiaVulkanIcd)}");

        text.AppendLine();
        Line($"GPUs:");
        if (report.Gpus.Count == 0) Line($"  none");
        foreach (var gpu in report.Gpus)
        {
            Line($"  {gpu.Id}: {gpu.Name} ({GpuDeviceDiscovery.VendorName(gpu.Vendor)})");
        }

        text.AppendLine();
        Line($"Hardware tests (Auto, as the server runs them):");
        if (report.HardwareTests.Count == 0) Line($"  none: no GPU to test");
        foreach (var test in report.HardwareTests)
        {
            Line($"  {test.Name}");
            Probe(Line, "H.264 encode", test.H264);
            if (test.Hevc10Bit is { } hevc) Probe(Line, "10-bit HEVC encode", hevc);
            if (test.VulkanTonemap is { } vulkan) Probe(Line, "Vulkan tone mapping", vulkan);
        }
        Line($"  Auto picks: {AutoPick(report)}");

        text.AppendLine();
        Line($"Test transcode: {TestClip.Width}x{TestClip.Height} {TestClip.FrameRate} fps H.264 + AAC to H.264 {TranscodeTest.OutputWidth}x{TranscodeTest.OutputHeight} + AAC, 4-second HLS segments, {TranscodeTest.BandwidthKbps} kbps cap");
        if (report.Transcodes.Problem is { } problem) Line($"  not run: {problem}");
        foreach (var run in report.Transcodes.Runs)
        {
            Line($"  {run.Name,-NameWidth} {PassedOrFailed(run.Passed)}  {run.Segments}/{run.PlannedSegments} segments{Rate(run)}  {run.Seconds:0.0} s");
            if (run.Output is { } output) Line($"    {output}");
            if (run.Failure is { } failure) Line($"    {failure}");
            foreach (var stderr in run.Stderr)
            {
                Line($"    | {stderr}");
            }
        }

        text.AppendLine();
        Line($"Result: {Result(report)}");
        return text.ToString();
    }

    private static void Probe(Action<FormattableString> line, string name, ProbeReport probe)
    {
        var detail = probe.Passed || probe.Detail is null ? string.Empty : $"  {probe.Detail}";
        line($"    {name,-20} {PassedOrFailed(probe.Passed)}  {probe.Seconds:0.0} s{detail}");
    }

    private static string AutoPick(SelfTestReport report) => report.AutoPick switch
    {
        { } pick => FormattableString.Invariant($"{HardwareText.Describe(pick)}, keeps HDR (10-bit HEVC): {YesNo(pick.EncodesHdr)}"),
        null when report.HardwareTests.Count == 0 => "the CPU",
        null => "the CPU, because no GPU passed"
    };

    private static string Rate(TranscodeRunReport run)
    {
        var rate = new StringBuilder();
        if (run.Fps is { } fps) rate.Append(FormattableString.Invariant($"  {fps:0} fps"));
        if (run.Speed is { } speed) rate.Append(FormattableString.Invariant($"  {speed:0.0}x"));
        return rate.ToString();
    }

    private static string Result(SelfTestReport report)
    {
        var gpuRuns = report.Transcodes.Runs.Where(run => run.Hardware is not null).ToList();
        var gpus = gpuRuns.Count == 0
            ? string.Empty
            : FormattableString.Invariant($" {gpuRuns.Count(run => run.Passed)} of {gpuRuns.Count} GPU transcodes worked.");
        return report.Passed
            ? $"passed. The CPU transcode works.{gpus}"
            : $"failed. The CPU transcode did not work, so this machine can't run transcodes yet.{gpus}";
    }

    private static string PassedOrFailed(bool passed) => passed ? "passed" : "FAILED";

    private static string YesNo(bool value) => value ? "yes" : "no";
}
