using Microsoft.Extensions.Logging;
using Vora.Application.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Settings;
using Vora.Transcoding;

namespace Vora.Worker.SelfTest;

internal sealed record HardwareSurvey(IReadOnlyList<GpuDevice> Gpus, IReadOnlyList<HardwareTestReport> Tests, HardwareAccelerator? AutoPick)
{
    private const string AutoDevice = "Auto";

    public IReadOnlyList<HardwareAccelerator> Passed => Tests.Where(test => test.Passed).Select(test => test.Hardware).ToList();

    public static async Task<HardwareSurvey> RunAsync(IMachine machine, ILogger logger, CancellationToken cancellationToken)
    {
        var resolver = new HardwareResolver(logger, machine.DiscoverGpus, machine.RunProbeAsync, HardwareHosts.Current);

        var tests = new List<HardwareTestReport>();
        foreach (var candidate in resolver.DetectionCandidates(AutoDevice))
        {
            tests.Add(await TestAsync(resolver, candidate, cancellationToken));
        }
        var autoPick = await resolver.ResolveAsync(HardwareAccelerationType.Auto, AutoDevice, cancellationToken);

        return new HardwareSurvey(resolver.Devices, tests, autoPick);
    }

    private static async Task<HardwareTestReport> TestAsync(HardwareResolver resolver, HardwareAccelerator candidate, CancellationToken cancellationToken)
    {
        Task<ProbeOutcome> ProbeAsync(HardwareProbe probe) => resolver.ProbeAsync(probe, fresh: false).WaitAsync(cancellationToken);

        var h264 = await ProbeAsync(new HardwareProbe(candidate.Type, candidate.Device));
        if (!h264.Success) return new HardwareTestReport(candidate, ProbeReport.From(h264), null, null);

        var hevc = candidate.Type == HardwareAccelerationType.Rockchip
            ? null
            : await ProbeAsync(new HardwareProbe(candidate.Type, candidate.Device, Hdr10Bit: true));
        var vulkan = candidate is { Type: HardwareAccelerationType.Vaapi, Vendor: GpuVendor.Amd }
            ? await ProbeAsync(new HardwareProbe(candidate.Type, candidate.Device, VulkanTonemap: true))
            : null;
        var hardware = await resolver.WithExtrasAsync(candidate, fresh: false).WaitAsync(cancellationToken);
        return new HardwareTestReport(hardware, ProbeReport.From(h264), hevc is null ? null : ProbeReport.From(hevc), vulkan is null ? null : ProbeReport.From(vulkan));
    }
}
