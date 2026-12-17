using System.Globalization;
using Microsoft.Extensions.Logging;
using Vora.Application.Settings;
using Vora.Application.Settings.ViewModels;
using Vora.Domain.Enums;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;

namespace Vora.Infrastructure.Settings;

public sealed class HardwareCapabilityService : IHardwareCapabilityService
{
    private const string RenderNodeHint = " Check that /dev/dri is passed into the container.";
    private const string RockchipHint = " Check that /dev/mpp_service, /dev/rga, /dev/dri and /dev/dma_heap are passed into the container.";
    private const string NvidiaDriverHint = " Check that the NVIDIA graphics driver is installed.";
    private const string IntelDriverHint = " Check that the Intel graphics driver is installed and the Intel graphics is turned on in the PC's firmware settings.";
    private const string AmdDriverHint = " Check that the AMD Software (Adrenalin) graphics driver is installed.";

    private readonly HardwareResolver _resolver;

    public HardwareCapabilityService(ILogger<HardwareCapabilityService> logger)
        : this(logger, GpuDeviceDiscovery.Discover, ProbeOutcome.RunFfmpegAsync, HardwareHosts.Current)
    {
    }

    internal HardwareCapabilityService(
        ILogger<HardwareCapabilityService> logger,
        Func<IReadOnlyList<GpuDevice>> discover,
        Func<IReadOnlyList<string>, CancellationToken, Task<ProbeOutcome>> runFfmpeg,
        HardwareHost host)
    {
        _resolver = new HardwareResolver(logger, discover, runFfmpeg, host);
    }

    private HardwareHost Host => _resolver.Host;

    public async Task<HardwareCapabilitiesVM> GetCapabilitiesAsync(CancellationToken cancellationToken = default)
    {
        var detected = await _resolver.DetectAsync("Auto", cancellationToken);
        return new HardwareCapabilitiesVM
        {
            Devices = _resolver.Devices.Select(d => new HardwareDeviceVM { Id = d.Id, Name = d.Name, Vendor = d.Vendor }).ToList(),
            Detected = detected?.Type,
            DetectedDevice = detected?.Device,
            Types = Host.SupportedTypes().ToList()
        };
    }

    public Task<HardwareAccelerator?> ResolveAsync(HardwareAccelerationType type, string device, CancellationToken cancellationToken = default) =>
        _resolver.ResolveAsync(type, device, cancellationToken);

    public async Task<HardwareTestResultVM> TestAsync(HardwareAccelerationType type, string device, CancellationToken cancellationToken = default)
    {
        device = HardwareResolver.Normalize(device);
        if (type == HardwareAccelerationType.Off)
        {
            return new HardwareTestResultVM { Message = "Hardware acceleration is off, so Vora transcodes on the CPU." };
        }

        if (!Host.Supports(type))
        {
            return new HardwareTestResultVM { Type = type, Message = $"{HardwareArguments.Label(type)} isn't available when Vora runs on {HostName}, so Vora uses Auto instead. Pick Auto or another type." };
        }

        if (type == HardwareAccelerationType.Auto)
        {
            var found = await _resolver.DetectAgainAsync(device, cancellationToken);
            if (found is null)
            {
                var hint = _resolver.Devices.Count == 0 ? NoGpuHint : string.Empty;
                return new HardwareTestResultVM { Message = $"Vora didn't find a GPU it can use, so it transcodes on the CPU.{hint}" };
            }
            var picked = await _resolver.ProbeAsync(new HardwareProbe(found.Type, found.Device), fresh: false);
            return Passed(found, picked, prefix: "Auto picked ");
        }

        var target = _resolver.Target(type, device);
        if (target is null)
        {
            var where = Host == HardwareHost.Windows ? "was found on this PC" : "is visible inside the container";
            return new HardwareTestResultVM { Type = type, Message = $"No {VendorFor(type)} GPU {where}.{HintFor(type)}" };
        }

        var outcome = await _resolver.ProbeAsync(new HardwareProbe(target.Type, target.Device), fresh: true).WaitAsync(cancellationToken);
        if (!outcome.Success)
        {
            var hint = HintFor(target.Type);
            return new HardwareTestResultVM
            {
                Type = target.Type,
                Device = target.Device,
                Message = $"{HardwareArguments.Label(target.Type)} failed: {HardwareResolver.DetailOrUnknown(outcome)}{hint}"
            };
        }

        var resolved = await _resolver.WithExtrasAsync(target, fresh: true).WaitAsync(cancellationToken);
        return Passed(resolved, outcome, prefix: string.Empty);
    }

    private string HostName => Host == HardwareHost.Windows ? "Windows" : "Linux";

    private string NoGpuHint => Host == HardwareHost.Windows
        ? " On Windows, Vora uses NVIDIA, Intel or AMD graphics, and none was found. Check that the graphics driver is installed."
        : " No GPU is visible inside the container.";

    private static HardwareTestResultVM Passed(HardwareAccelerator hardware, ProbeOutcome outcome, string prefix)
    {
        var seconds = outcome.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture);
        var tonemap = hardware is { Type: HardwareAccelerationType.Vaapi, Vendor: GpuVendor.Amd }
            ? hardware.HasVulkanInterop
                ? " HDR tone mapping runs on the GPU through Vulkan."
                : " HDR tone mapping runs on the CPU because Vulkan isn't available for this GPU."
            : string.Empty;
        var hdr = hardware.EncodesHdr
            ? " It encodes 10-bit HEVC, so a transcode can keep HDR for a player that shows it."
            : " It didn't encode 10-bit HEVC, so a transcode tone-maps HDR to SDR.";
        return new HardwareTestResultVM
        {
            Success = true,
            Type = hardware.Type,
            Device = hardware.Device,
            Message = $"{prefix}{HardwareArguments.Label(hardware.Type)} on {HardwareResolver.DeviceText(hardware.Device)}. It encoded a 2-second test clip in {seconds} s.{tonemap}{hdr}"
        };
    }

    private string HintFor(HardwareAccelerationType type) => type switch
    {
        HardwareAccelerationType.Nvidia => Host == HardwareHost.Windows ? NvidiaDriverHint : string.Empty,
        HardwareAccelerationType.Rockchip => RockchipHint,
        HardwareAccelerationType.QuickSync when Host == HardwareHost.Windows => IntelDriverHint,
        HardwareAccelerationType.Amf => AmdDriverHint,
        _ => RenderNodeHint
    };

    private static string VendorFor(HardwareAccelerationType type) => type switch
    {
        HardwareAccelerationType.Rockchip => "Rockchip",
        HardwareAccelerationType.Nvidia => "NVIDIA",
        HardwareAccelerationType.QuickSync => "Intel",
        HardwareAccelerationType.Amf => "AMD",
        _ => "Intel or AMD"
    };
}
