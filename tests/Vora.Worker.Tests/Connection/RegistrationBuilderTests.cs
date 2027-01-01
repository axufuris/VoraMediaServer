using Microsoft.Extensions.Logging;
using Vora.Application.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Settings;
using Vora.Transcoding.Workers;
using Vora.Worker.Connection;
using Vora.Worker.Tests.SelfTest;

namespace Vora.Worker.Tests.Connection;

public class RegistrationBuilderTests
{
    private const string IntelNode = "/dev/dri/renderD128";

    private static readonly GpuDevice NvidiaGpu = new("0", "NVIDIA GeForce RTX 3060", GpuVendor.Nvidia);
    private static readonly GpuDevice IntelGpu = new(IntelNode, "Intel GPU", GpuVendor.Intel);

    private readonly FakeMachine _machine = new();
    private readonly ListLogger<RegistrationBuilder> _logger = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static RunSettings Settings(int maxGpu = 2, int maxCpu = 0) =>
        new(new Uri("http://vora:8080"), "secret", "node-a", maxGpu, maxCpu, ["/media => /mnt/media"]);

    [Fact]
    public async Task The_registration_carries_the_gpus_what_passed_the_slots_and_the_mappings()
    {
        _machine.Gpus.AddRange([NvidiaGpu, IntelGpu]);
        _machine.ProbeWorks = command => !command.Contains("h264_qsv");

        var registration = await new RegistrationBuilder(_machine, _logger).DetectAsync(Settings(maxGpu: 3, maxCpu: 1), Ct);

        registration.Name.Should().Be("node-a");
        registration.Version.Should().Be(WorkerVersion.Current.Version);
        registration.ProtocolVersion.Should().Be(WorkerProtocol.Version);
        registration.Gpus.Should().Equal(
            new WorkerGpu("0", "NVIDIA GeForce RTX 3060", GpuVendor.Nvidia),
            new WorkerGpu(IntelNode, "Intel GPU", GpuVendor.Intel));
        registration.Accelerators.Should().Equal(
            new WorkerAccelerator(HardwareAccelerationType.Nvidia, null, GpuVendor.Nvidia, EncodesHdr: true, HasVulkanInterop: false),
            new WorkerAccelerator(HardwareAccelerationType.Vaapi, IntelNode, GpuVendor.Intel, EncodesHdr: true, HasVulkanInterop: false));
        registration.MaxGpuTranscodes.Should().Be(3);
        registration.MaxCpuTranscodes.Should().Be(1);
        registration.PathMappings.Should().Equal("/media => /mnt/media");
        _logger.Entries.Should().Contain((LogLevel.Information,
            $"GPUs: NVIDIA GeForce RTX 3060 (0), Intel GPU ({IntelNode}). Passed: NVIDIA (NVENC) on the default GPU (10-bit HEVC); VAAPI on {IntelNode} (10-bit HEVC). Slots: 3 GPU, 1 CPU."));
    }

    [Fact]
    public async Task A_machine_with_no_gpu_and_no_cpu_slots_warns_that_it_will_take_nothing()
    {
        var registration = await new RegistrationBuilder(_machine, _logger).DetectAsync(Settings(), Ct);

        registration.Gpus.Should().BeEmpty();
        registration.Accelerators.Should().BeEmpty();
        _logger.Entries.Should().Contain((LogLevel.Warning, "No GPU passed its tests and Vora__MaxCpuTranscodes is 0, so this worker will take no transcodes."));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task It_offers_to_listen_to_audiobooks_when_it_can_and_may(bool hasTool, bool allowed, bool expected)
    {
        _machine.HasSpeechTool = hasTool;

        var registration = await new RegistrationBuilder(_machine, _logger).DetectAsync(Settings() with { ListenToBooks = allowed }, Ct);

        registration.ListensToBooks.Should().Be(expected);
    }

    [Fact]
    public async Task It_runs_each_hardware_test_once_like_the_self_test()
    {
        _machine.Gpus.AddRange([NvidiaGpu, IntelGpu]);

        await new RegistrationBuilder(_machine, _logger).DetectAsync(Settings(), Ct);

        _machine.ProbesRun.Should().OnlyHaveUniqueItems().And.HaveCount(6);
        _machine.Transcoder.Jobs.Should().BeEmpty();
    }
}
