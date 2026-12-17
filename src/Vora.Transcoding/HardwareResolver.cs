using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Vora.Application.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Settings;
using Vora.Infrastructure.Transcoding;

namespace Vora.Transcoding;

internal sealed class HardwareResolver
{
    private readonly ILogger _logger;
    private readonly Lazy<IReadOnlyList<GpuDevice>> _devices;
    private readonly Func<IReadOnlyList<string>, CancellationToken, Task<ProbeOutcome>> _runFfmpeg;
    private readonly ConcurrentDictionary<HardwareProbe, Lazy<Task<ProbeOutcome>>> _probes = new();
    private readonly ConcurrentDictionary<string, Lazy<Task<HardwareAccelerator?>>> _detections = new(StringComparer.Ordinal);

    public HardwareResolver(
        ILogger logger,
        Func<IReadOnlyList<GpuDevice>> discover,
        Func<IReadOnlyList<string>, CancellationToken, Task<ProbeOutcome>> runFfmpeg,
        HardwareHost host)
    {
        _logger = logger;
        _devices = new Lazy<IReadOnlyList<GpuDevice>>(discover);
        _runFfmpeg = runFfmpeg;
        Host = host;
    }

    public HardwareHost Host { get; }

    public IReadOnlyList<GpuDevice> Devices => _devices.Value;

    public async Task<HardwareAccelerator?> ResolveAsync(HardwareAccelerationType type, string device, CancellationToken cancellationToken)
    {
        device = Normalize(device);
        type = Host.Drivable(type);
        if (type == HardwareAccelerationType.Auto) return await DetectAsync(device, cancellationToken);

        var target = Target(type, device);
        return target is null ? null : await WithExtrasAsync(target, fresh: false).WaitAsync(cancellationToken);
    }

    public Task<HardwareAccelerator?> DetectAsync(string device, CancellationToken cancellationToken) =>
        _detections.GetOrAdd(device, d => new Lazy<Task<HardwareAccelerator?>>(() => RunDetectionAsync(d, fresh: false))).Value.WaitAsync(cancellationToken);

    public Task<HardwareAccelerator?> DetectAgainAsync(string device, CancellationToken cancellationToken)
    {
        var detection = new Lazy<Task<HardwareAccelerator?>>(() => RunDetectionAsync(device, fresh: true));
        _detections[device] = detection;
        return detection.Value.WaitAsync(cancellationToken);
    }

    private async Task<HardwareAccelerator?> RunDetectionAsync(string device, bool fresh)
    {
        foreach (var candidate in DetectionCandidates(device))
        {
            var outcome = await ProbeAsync(new HardwareProbe(candidate.Type, candidate.Device), fresh);
            if (outcome.Success) return await WithExtrasAsync(candidate, fresh);
        }
        return null;
    }

    public IReadOnlyList<HardwareAccelerator> DetectionCandidates(string device)
    {
        if (IsCudaIndex(device)) return [new HardwareAccelerator(HardwareAccelerationType.Nvidia, device, GpuVendor.Nvidia)];
        if (IsRockchip(device)) return Devices.Where(d => d.Vendor == GpuVendor.Rockchip).Select(Rockchip).ToList();
        if (IsRenderNode(device)) return NodeCandidates(Node(device));
        if (DxgiAdapter.Is(device)) return [Direct3D(Adapter(device))];

        var candidates = new List<HardwareAccelerator>();
        if (Devices.Any(d => d.Vendor == GpuVendor.Nvidia))
        {
            candidates.Add(new HardwareAccelerator(HardwareAccelerationType.Nvidia, null, GpuVendor.Nvidia));
        }
        candidates.AddRange(Devices.Where(d => d.Vendor == GpuVendor.Rockchip).Select(Rockchip));
        candidates.AddRange(Devices.Where(d => d.IsRenderNode && d.Vendor == GpuVendor.Intel)
            .Select(node => new HardwareAccelerator(HardwareAccelerationType.QuickSync, node.Id, node.Vendor)));
        candidates.AddRange(Devices.Where(d => d.IsRenderNode)
            .Select(node => new HardwareAccelerator(HardwareAccelerationType.Vaapi, node.Id, node.Vendor)));
        candidates.AddRange(Devices.Where(d => d.IsDxgiAdapter && d.Vendor == GpuVendor.Intel).Select(Direct3D));
        candidates.AddRange(Devices.Where(d => d.IsDxgiAdapter && d.Vendor == GpuVendor.Amd).Select(Direct3D));
        return candidates;
    }

    private static List<HardwareAccelerator> NodeCandidates(GpuDevice node)
    {
        var candidates = new List<HardwareAccelerator>();
        if (node.Vendor == GpuVendor.Intel)
        {
            candidates.Add(new HardwareAccelerator(HardwareAccelerationType.QuickSync, node.Id, node.Vendor));
        }
        candidates.Add(new HardwareAccelerator(HardwareAccelerationType.Vaapi, node.Id, node.Vendor));
        return candidates;
    }

    private static HardwareAccelerator Rockchip(GpuDevice device) => new(HardwareAccelerationType.Rockchip, device.Id, GpuVendor.Rockchip);

    private static HardwareAccelerator Direct3D(GpuDevice adapter) => adapter.Vendor == GpuVendor.Amd
        ? new HardwareAccelerator(HardwareAccelerationType.Amf, adapter.Id, adapter.Vendor)
        : new HardwareAccelerator(HardwareAccelerationType.QuickSync, adapter.Id, adapter.Vendor);

    public HardwareAccelerator? Target(HardwareAccelerationType type, string device) => type switch
    {
        HardwareAccelerationType.Rockchip => Devices.FirstOrDefault(d => d.Vendor == GpuVendor.Rockchip) is { } rockchip
            ? Rockchip(rockchip)
            : null,
        HardwareAccelerationType.Nvidia => new HardwareAccelerator(HardwareAccelerationType.Nvidia, IsCudaIndex(device) ? device : null, GpuVendor.Nvidia),
        HardwareAccelerationType.QuickSync => (PickAdapter(device, GpuVendor.Intel) ?? PickRenderNode(device, GpuVendor.Intel)) is { } intel
            ? new HardwareAccelerator(HardwareAccelerationType.QuickSync, intel.Id, intel.Vendor)
            : null,
        HardwareAccelerationType.Amf => PickAdapter(device, GpuVendor.Amd) is { } amd
            ? new HardwareAccelerator(HardwareAccelerationType.Amf, amd.Id, amd.Vendor)
            : null,
        HardwareAccelerationType.Vaapi => PickRenderNode(device, GpuVendor.Intel, GpuVendor.Amd) is { } node
            ? new HardwareAccelerator(HardwareAccelerationType.Vaapi, node.Id, node.Vendor)
            : null,
        _ => null
    };

    private GpuDevice? PickRenderNode(string device, params GpuVendor[] vendors)
    {
        if (IsRenderNode(device)) return Node(device);
        return Devices.FirstOrDefault(d => d.IsRenderNode && vendors.Contains(d.Vendor))
            ?? Devices.FirstOrDefault(d => d.IsRenderNode && d.Vendor == GpuVendor.Unknown);
    }

    private GpuDevice? PickAdapter(string device, GpuVendor vendor)
    {
        if (DxgiAdapter.Is(device)) return Adapter(device);
        return Devices.FirstOrDefault(d => d.IsDxgiAdapter && d.Vendor == vendor);
    }

    private GpuDevice Adapter(string id) =>
        Devices.FirstOrDefault(d => d.Id == id) ?? new GpuDevice(id, "GPU", GpuVendor.Unknown);

    private GpuDevice Node(string path) =>
        Devices.FirstOrDefault(d => d.Id == path) ?? new GpuDevice(path, "GPU", GpuVendor.Unknown);

    public async Task<HardwareAccelerator> WithExtrasAsync(HardwareAccelerator hardware, bool fresh)
    {
        if (hardware.Type == HardwareAccelerationType.Rockchip) return hardware;

        var hdr = await ProbeAsync(new HardwareProbe(hardware.Type, hardware.Device, Hdr10Bit: true), fresh);
        hardware = hardware with { EncodesHdr = hdr.Success };
        if (hardware is not { Type: HardwareAccelerationType.Vaapi, Vendor: GpuVendor.Amd }) return hardware;
        var outcome = await ProbeAsync(new HardwareProbe(hardware.Type, hardware.Device, VulkanTonemap: true), fresh);
        return hardware with { HasVulkanInterop = outcome.Success };
    }

    public Task<ProbeOutcome> ProbeAsync(HardwareProbe probe, bool fresh)
    {
        var run = new Lazy<Task<ProbeOutcome>>(() => RunProbeAsync(probe));
        if (fresh)
        {
            _probes[probe] = run;
            return run.Value;
        }
        return _probes.GetOrAdd(probe, run).Value;
    }

    private async Task<ProbeOutcome> RunProbeAsync(HardwareProbe probe)
    {
        ProbeOutcome outcome;
        try
        {
            outcome = await _runFfmpeg(probe.Arguments(), CancellationToken.None);
        }
        catch (Exception ex)
        {
            outcome = new ProbeOutcome(false, ex.Message, TimeSpan.Zero);
        }
        var what = probe.VulkanTonemap ? "Vulkan tone mapping" : probe.Hdr10Bit ? $"{HardwareArguments.Label(probe.Type)} 10-bit HEVC" : HardwareArguments.Label(probe.Type);
        if (outcome.Success)
        {
            _logger.LogInformation("Hardware test: {Hardware} on {Device} encoded a test clip in {Elapsed:0.0}s.", what, DeviceText(probe.Device), outcome.Elapsed.TotalSeconds);
        }
        else
        {
            _logger.LogInformation("Hardware test: {Hardware} on {Device} is not usable: {Detail}", what, DeviceText(probe.Device), DetailOrUnknown(outcome));
        }
        return outcome;
    }

    public static string DetailOrUnknown(ProbeOutcome outcome) =>
        string.IsNullOrWhiteSpace(outcome.Detail) ? "FFmpeg exited with an error." : outcome.Detail;

    public static string Normalize(string device) => string.IsNullOrWhiteSpace(device) ? "Auto" : device.Trim();

    private static bool IsCudaIndex(string device) => device.Length > 0 && device.All(char.IsAsciiDigit);

    private static bool IsRockchip(string device) => string.Equals(device, GpuDeviceDiscovery.RockchipDevice, StringComparison.Ordinal);

    private static bool IsRenderNode(string device) => device.StartsWith("/dev/dri/", StringComparison.Ordinal);

    public static string DeviceText(string? device) => device ?? "the default GPU";
}
