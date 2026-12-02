using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Settings;
using Vora.Worker.SelfTest;

namespace Vora.Worker.Tests.SelfTest;

public sealed class SelfTestRunnerTests : IDisposable
{
    private const string IntelNode = "/dev/dri/renderD128";
    private const string AmdNode = "/dev/dri/renderD129";
    private const string NvencFailure = "[h264_nvenc @ 0x55d0] OpenEncodeSessionEx failed: unsupported device (2): (no details)";

    private static readonly GpuDevice NvidiaGpu = new("0", "NVIDIA GeForce RTX 3060", GpuVendor.Nvidia);
    private static readonly GpuDevice IntelGpu = new(IntelNode, "Intel GPU", GpuVendor.Intel);
    private static readonly GpuDevice AmdGpu = new(AmdNode, "AMD GPU", GpuVendor.Amd);

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "vora-worker-tests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeMachine _machine = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private Task<SelfTestReport> RunAsync(TimeSpan? transcodeTimeout = null) =>
        new SelfTestRunner(
            _machine,
            new WorkerSettings(_temp),
            new SelfTestTimings(transcodeTimeout ?? TimeSpan.FromSeconds(30), TimeSpan.Zero),
            NullLogger<SelfTestRunner>.Instance).RunAsync(Ct);

    [Fact]
    public async Task Without_a_gpu_only_the_cpu_transcode_runs_and_it_passes()
    {
        var report = await RunAsync();

        report.Passed.Should().BeTrue();
        report.Ffmpeg.Should().StartWith("ffmpeg version 7.1.2-Jellyfin");
        report.Gpus.Should().BeEmpty();
        report.HardwareTests.Should().BeEmpty();
        report.AutoPick.Should().BeNull();
        _machine.ProbesRun.Should().BeEmpty();

        report.Transcodes.Problem.Should().BeNull();
        report.Transcodes.SourceSeconds.Should().Be(TestClip.Seconds);
        var cpu = report.Transcodes.Runs.Should().ContainSingle().Subject;
        cpu.Name.Should().Be("CPU");
        cpu.Hardware.Should().BeNull();
        cpu.Passed.Should().BeTrue();
        cpu.Segments.Should().Be(3);
        cpu.PlannedSegments.Should().Be(3);
        cpu.Fps.Should().Be(118.5);
        cpu.Speed.Should().Be(3.94);
        cpu.ExitCode.Should().Be(0);
        cpu.Output.Should().Be(FakeMachine.SegmentDescription);
        cpu.Failure.Should().BeNull();
        cpu.Stderr.Should().BeEmpty();
    }

    [Fact]
    public async Task Every_auto_candidate_is_tested_in_the_servers_order_and_each_that_passes_runs_a_transcode()
    {
        _machine.Gpus.AddRange([NvidiaGpu, IntelGpu]);
        _machine.ProbeWorks = command => !command.Contains("h264_qsv");

        var report = await RunAsync();

        report.Gpus.Should().Equal(NvidiaGpu, IntelGpu);
        report.HardwareTests.Select(test => test.Name).Should().Equal(
            "NVIDIA (NVENC) on the default GPU",
            $"Intel Quick Sync on {IntelNode}",
            $"VAAPI on {IntelNode}");

        var nvidia = report.HardwareTests[0];
        nvidia.Passed.Should().BeTrue();
        nvidia.Hardware.Should().Be(new HardwareAccelerator(HardwareAccelerationType.Nvidia, null, GpuVendor.Nvidia, EncodesHdr: true));
        nvidia.H264.Should().Be(new ProbeReport(true, 0.5, null));
        nvidia.Hevc10Bit.Should().Be(new ProbeReport(true, 0.5, null));
        nvidia.VulkanTonemap.Should().BeNull();

        var quickSync = report.HardwareTests[1];
        quickSync.Passed.Should().BeFalse();
        quickSync.H264.Should().Be(new ProbeReport(false, 0.5, "Device creation failed: -22."));
        quickSync.Hevc10Bit.Should().BeNull();

        report.AutoPick.Should().Be(new HardwareAccelerator(HardwareAccelerationType.Nvidia, null, GpuVendor.Nvidia, EncodesHdr: true));
        report.Transcodes.Runs.Select(run => run.Hardware?.Type).Should().Equal(null, HardwareAccelerationType.Nvidia, HardwareAccelerationType.Vaapi);
        report.Transcodes.Runs.Should().OnlyContain(run => run.Passed);
        report.Passed.Should().BeTrue();
    }

    [Fact]
    public async Task Only_amd_gets_the_vulkan_tone_map_test()
    {
        _machine.Gpus.AddRange([IntelGpu, AmdGpu]);
        _machine.ProbeWorks = command => !command.Contains("libplacebo");

        var report = await RunAsync();

        var amd = report.HardwareTests.Should().ContainSingle(test => test.Hardware.Device == AmdNode).Subject;
        amd.VulkanTonemap.Should().Be(new ProbeReport(false, 0.5, "Device creation failed: -22."));
        amd.Hardware.HasVulkanInterop.Should().BeFalse();
        report.HardwareTests.Where(test => test.Hardware.Device == IntelNode).Should().OnlyContain(test => test.VulkanTonemap == null);
        _machine.ProbesRun.Where(command => command.Contains("libplacebo")).Should().OnlyContain(command => command.Contains(AmdNode));
    }

    [Fact]
    public async Task Every_test_the_resolver_runs_is_in_the_report_and_none_runs_twice()
    {
        _machine.Gpus.AddRange([NvidiaGpu, IntelGpu, AmdGpu]);

        var report = await RunAsync();

        var reported = report.HardwareTests.Sum(test => 1 + (test.Hevc10Bit is null ? 0 : 1) + (test.VulkanTonemap is null ? 0 : 1));
        reported.Should().Be(9);
        _machine.ProbesRun.Should().HaveCount(reported).And.OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task A_failed_gpu_transcode_is_reported_with_ffmpegs_last_lines_while_the_cpu_still_passes()
    {
        _machine.Gpus.Add(NvidiaGpu);
        _machine.Transcoder.Outcome = job => job.Hardware is null
            ? FakeOutcome.Finishes
            : FakeOutcome.Fails($"Stream mapping:\r\n  Stream #0:0 -> #0:0 (h264 (native) -> h264 (h264_nvenc))\r\n{NvencFailure}\r\nConversion failed!\r\n");

        var report = await RunAsync();

        report.Passed.Should().BeTrue();
        var nvidia = report.Transcodes.Runs.Should().ContainSingle(run => run.Hardware != null).Subject;
        nvidia.Name.Should().Be("NVIDIA (NVENC) on the default GPU");
        nvidia.Passed.Should().BeFalse();
        nvidia.ExitCode.Should().Be(1);
        nvidia.Segments.Should().Be(0);
        nvidia.Output.Should().BeNull();
        nvidia.Failure.Should().Be("FFmpeg exited with code 1.");
        nvidia.Stderr.Should().EndWith(new[] { NvencFailure, "Conversion failed!" });
    }

    [Fact]
    public async Task A_failed_cpu_transcode_fails_the_self_test()
    {
        _machine.Transcoder.Outcome = _ => FakeOutcome.Fails("[libx264 @ 0x1] broken\nConversion failed!");

        var report = await RunAsync();

        report.Passed.Should().BeFalse();
        report.Transcodes.Runs.Should().ContainSingle().Which.Stderr.Should().Equal("[libx264 @ 0x1] broken", "Conversion failed!");
    }

    [Fact]
    public async Task A_transcode_that_writes_fewer_segments_than_planned_fails()
    {
        _machine.Transcoder.Outcome = _ => new FakeOutcome(0, 2, "Output #0, hls");

        var report = await RunAsync();

        report.Passed.Should().BeFalse();
        report.Transcodes.Runs.Should().ContainSingle().Which.Failure.Should().Be("FFmpeg wrote 2 of the 3 planned segments.");
    }

    [Fact]
    public async Task A_transcode_that_never_finishes_is_stopped_and_fails()
    {
        _machine.Transcoder.Outcome = _ => FakeOutcome.Hangs;

        var report = await RunAsync(transcodeTimeout: TimeSpan.FromMilliseconds(200));

        report.Passed.Should().BeFalse();
        var run = report.Transcodes.Runs.Should().ContainSingle().Subject;
        run.Failure.Should().Be("FFmpeg didn't finish within 0.2 s and was stopped.");
        run.ExitCode.Should().Be(255);
        _machine.Transcoder.Jobs.Should().ContainSingle();
    }

    [Fact]
    public async Task A_self_test_stopped_midway_stops_ffmpeg_and_still_cleans_up()
    {
        _machine.Transcoder.Outcome = _ => FakeOutcome.Hangs;
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        stopping.CancelAfter(TimeSpan.FromMilliseconds(200));
        var runner = new SelfTestRunner(_machine, new WorkerSettings(_temp), new SelfTestTimings(TimeSpan.FromSeconds(30), TimeSpan.Zero), NullLogger<SelfTestRunner>.Instance);

        var run = () => runner.RunAsync(stopping.Token);

        await run.Should().ThrowAsync<OperationCanceledException>();
        _machine.Transcoder.Runs.Should().ContainSingle().Which.Stopped.Should().BeTrue();
        Directory.Exists(_temp).Should().BeFalse();
    }

    [Fact]
    public async Task Without_a_test_clip_nothing_is_transcoded_and_the_self_test_fails()
    {
        _machine.Gpus.Add(NvidiaGpu);
        _machine.ClipFailure = "FFmpeg isn't installed.";

        var report = await RunAsync();

        report.Passed.Should().BeFalse();
        report.Transcodes.Problem.Should().Be("The test clip could not be made: FFmpeg isn't installed.");
        report.Transcodes.Runs.Should().BeEmpty();
        _machine.Transcoder.Jobs.Should().BeEmpty();
    }

    [Fact]
    public async Task The_self_test_removes_what_it_wrote_and_a_temp_folder_it_made()
    {
        _machine.Gpus.Add(NvidiaGpu);

        await RunAsync();

        Directory.Exists(_temp).Should().BeFalse();
    }

    [Fact]
    public async Task The_self_test_leaves_an_existing_temp_folder_and_its_files_alone()
    {
        Directory.CreateDirectory(_temp);
        var kept = Path.Combine(_temp, "keep.txt");
        await File.WriteAllTextAsync(kept, "mine", Ct);

        await RunAsync();

        Directory.EnumerateFileSystemEntries(_temp).Should().Equal(kept);
    }
}
