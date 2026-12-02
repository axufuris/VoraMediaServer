using Microsoft.Extensions.Logging;
using Vora.Application.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Settings;
using Vora.Transcoding;

namespace Vora.Worker.SelfTest;

internal sealed class SelfTestRunner(IMachine machine, WorkerSettings settings, SelfTestTimings timings, ILogger<SelfTestRunner> logger)
{
    private const string AutoDevice = "Auto";

    public async Task<SelfTestReport> RunAsync(CancellationToken cancellationToken)
    {
        var ffmpeg = await machine.FfmpegVersionAsync(cancellationToken);
        var resolver = new HardwareResolver(logger, machine.DiscoverGpus, machine.RunProbeAsync);

        var hardwareTests = new List<HardwareTestReport>();
        foreach (var candidate in resolver.DetectionCandidates(AutoDevice))
        {
            hardwareTests.Add(await TestAsync(resolver, candidate, cancellationToken));
        }
        var autoPick = await resolver.ResolveAsync(HardwareAccelerationType.Auto, AutoDevice, cancellationToken);

        List<HardwareAccelerator?> encoders = [null, .. hardwareTests.Where(test => test.Passed).Select(test => test.Hardware)];
        var transcodes = await new TranscodeTest(machine, timings).RunAsync(settings.TempDirectory, encoders, cancellationToken);

        return new SelfTestReport(WorkerVersion.Current, ffmpeg, machine.DetectHost(), resolver.Devices, hardwareTests, autoPick, transcodes);
    }

    private static async Task<HardwareTestReport> TestAsync(HardwareResolver resolver, HardwareAccelerator candidate, CancellationToken cancellationToken)
    {
        Task<ProbeOutcome> ProbeAsync(HardwareProbe probe) => resolver.ProbeAsync(probe, fresh: false).WaitAsync(cancellationToken);

        var h264 = await ProbeAsync(new HardwareProbe(candidate.Type, candidate.Device));
        if (!h264.Success) return new HardwareTestReport(candidate, ProbeReport.From(h264), null, null);

        var hevc = await ProbeAsync(new HardwareProbe(candidate.Type, candidate.Device, Hdr10Bit: true));
        var vulkan = candidate is { Type: HardwareAccelerationType.Vaapi, Vendor: GpuVendor.Amd }
            ? await ProbeAsync(new HardwareProbe(candidate.Type, candidate.Device, VulkanTonemap: true))
            : null;
        var hardware = await resolver.WithExtrasAsync(candidate, fresh: false).WaitAsync(cancellationToken);
        return new HardwareTestReport(hardware, ProbeReport.From(h264), ProbeReport.From(hevc), vulkan is null ? null : ProbeReport.From(vulkan));
    }
}
