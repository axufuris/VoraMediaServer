using System.Text.Json;
using Vora.Application.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Settings;
using Vora.Worker.SelfTest;

namespace Vora.Worker.Tests.SelfTest;

public class SelfTestReportTests
{
    private static readonly HardwareAccelerator Nvidia = new(HardwareAccelerationType.Nvidia, null, GpuVendor.Nvidia, EncodesHdr: true);
    private static readonly HardwareAccelerator IntelVaapi = new(HardwareAccelerationType.Vaapi, "/dev/dri/renderD128", GpuVendor.Intel);

    private static SelfTestReport Report(bool cpuPasses = true, IReadOnlyList<GpuDevice>? gpus = null) => new(
        new WorkerVersion("1.4.0", "abc1234"),
        "ffmpeg version 7.1.2-Jellyfin",
        new HostFacts(JellyfinFfmpeg: true, Wsl2: false, NvidiaVulkanIcd: false),
        gpus ?? [new GpuDevice("0", "NVIDIA GeForce RTX 3060", GpuVendor.Nvidia), new GpuDevice("/dev/dri/renderD128", "Intel GPU", GpuVendor.Intel)],
        [
            new HardwareTestReport(Nvidia, new ProbeReport(true, 0.62, null), new ProbeReport(true, 0.71, null), null),
            new HardwareTestReport(IntelVaapi, new ProbeReport(false, 0.1, "Device creation failed: -22."), null, null),
        ],
        Nvidia,
        new TranscodeTestReport(10.02, null,
        [
            new TranscodeRunReport(null, cpuPasses, cpuPasses ? 3 : 0, 3, 142.4, 4.7, 2.31, cpuPasses ? 0 : 1, cpuPasses ? "video h264 High 1280x720" : null,
                cpuPasses ? null : "FFmpeg exited with code 1.", cpuPasses ? [] : ["Conversion failed!"]),
            new TranscodeRunReport(Nvidia, false, 0, 3, null, null, 0.4, 1, null, "FFmpeg exited with code 1.",
                ["[h264_nvenc @ 0x55d0] OpenEncodeSessionEx failed: unsupported device (2)", "Conversion failed!"]),
        ]));

    [Fact]
    public void The_self_test_passes_on_the_cpu_transcode_alone()
    {
        Report().Passed.Should().BeTrue();
        Report(cpuPasses: false).Passed.Should().BeFalse();
    }

    [Fact]
    public void The_text_report_lists_the_gpus_the_tests_and_each_transcode()
    {
        var text = SelfTestText.Write(Report());

        text.Should().StartWith("Vora transcode worker 1.4.0 (commit abc1234)");
        text.Should().Contain("FFmpeg: ffmpeg version 7.1.2-Jellyfin");
        text.Should().Contain("Host: jellyfin-ffmpeg yes, WSL2 no, NVIDIA Vulkan ICD no");
        text.Should().Contain("  0: NVIDIA GeForce RTX 3060 (NVIDIA)");
        text.Should().Contain("  /dev/dri/renderD128: Intel GPU (Intel)");
        text.Should().Contain("  NVIDIA (NVENC) on the default GPU");
        text.Should().MatchRegex(@"H\.264 encode +passed  0\.6 s");
        text.Should().MatchRegex(@"10-bit HEVC encode +passed  0\.7 s");
        text.Should().MatchRegex(@"H\.264 encode +FAILED  0\.1 s  Device creation failed: -22\.");
        text.Should().Contain("Auto picks: NVIDIA (NVENC) on the default GPU, keeps HDR (10-bit HEVC): yes");
        text.Should().MatchRegex(@"  CPU +passed  3/3 segments  142 fps  4\.7x  2\.3 s");
        text.Should().Contain("    video h264 High 1280x720");
        text.Should().MatchRegex(@"  NVIDIA \(NVENC\) on the default GPU +FAILED  0/3 segments  0\.4 s");
        text.Should().Contain("    | [h264_nvenc @ 0x55d0] OpenEncodeSessionEx failed: unsupported device (2)");
        text.Should().Contain("Result: passed. The CPU transcode works. 0 of 1 GPU transcodes worked.");
    }

    [Fact]
    public void The_text_report_says_none_when_there_is_no_gpu_and_failed_when_the_cpu_fails()
    {
        var report = Report(cpuPasses: false, gpus: []) with { HardwareTests = [], AutoPick = null };

        var text = SelfTestText.Write(report);

        text.Should().Contain("GPUs:" + Environment.NewLine + "  none");
        text.Should().Contain("none: no GPU to test");
        text.Should().Contain("Auto picks: the CPU");
        text.Should().Contain("    | Conversion failed!");
        text.Should().Contain("Result: failed.");
    }

    [Fact]
    public void The_text_report_says_why_no_transcode_ran()
    {
        var report = Report() with { Transcodes = new TranscodeTestReport(null, "The test clip could not be made: FFmpeg isn't installed.", []) };

        var text = SelfTestText.Write(report);

        text.Should().Contain("  not run: The test clip could not be made: FFmpeg isn't installed.");
        text.Should().Contain("Result: failed.");
    }

    [Fact]
    public void The_json_report_is_machine_readable()
    {
        using var json = JsonDocument.Parse(SelfTestJson.Write(Report()));
        var root = json.RootElement;

        root.GetProperty("passed").GetBoolean().Should().BeTrue();
        root.GetProperty("worker").GetProperty("version").GetString().Should().Be("1.4.0");
        root.GetProperty("ffmpeg").GetString().Should().Be("ffmpeg version 7.1.2-Jellyfin");
        root.GetProperty("host").GetProperty("jellyfinFfmpeg").GetBoolean().Should().BeTrue();
        root.GetProperty("gpus")[1].GetProperty("vendor").GetString().Should().Be("Intel");

        var vaapi = root.GetProperty("hardwareTests")[1];
        vaapi.GetProperty("name").GetString().Should().Be("VAAPI on /dev/dri/renderD128");
        vaapi.GetProperty("hardware").GetProperty("type").GetString().Should().Be("Vaapi");
        vaapi.GetProperty("h264").GetProperty("passed").GetBoolean().Should().BeFalse();
        vaapi.GetProperty("h264").GetProperty("detail").GetString().Should().Be("Device creation failed: -22.");
        vaapi.GetProperty("hevc10Bit").ValueKind.Should().Be(JsonValueKind.Null);

        root.GetProperty("autoPick").GetProperty("encodesHdr").GetBoolean().Should().BeTrue();

        var runs = root.GetProperty("transcodes").GetProperty("runs");
        runs[0].GetProperty("name").GetString().Should().Be("CPU");
        runs[0].GetProperty("hardware").ValueKind.Should().Be(JsonValueKind.Null);
        runs[0].GetProperty("segments").GetInt32().Should().Be(3);
        runs[0].GetProperty("fps").GetDouble().Should().Be(142.4);
        runs[1].GetProperty("stderr")[1].GetString().Should().Be("Conversion failed!");
    }
}
