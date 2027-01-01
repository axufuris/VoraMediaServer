using Vora.Application.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Settings;
using Vora.Infrastructure.Transcoding;

namespace Vora.Transcoding.Workers;

public sealed record WorkerGpu(string Id, string Name, GpuVendor Vendor)
{
    internal static WorkerGpu From(GpuDevice gpu) => new(gpu.Id, gpu.Name, gpu.Vendor);
}

public sealed record WorkerAccelerator(HardwareAccelerationType Type, string? Device, GpuVendor Vendor, bool EncodesHdr, bool HasVulkanInterop)
{
    public static WorkerAccelerator From(HardwareAccelerator hardware) =>
        new(hardware.Type, hardware.Device, hardware.Vendor, hardware.EncodesHdr, hardware.HasVulkanInterop);

    public HardwareAccelerator ToHardware() => new(Type, Device, Vendor, HasVulkanInterop, EncodesHdr);

    public string Describe()
    {
        var name = $"{HardwareArguments.Label(Type)} on {HardwareResolver.DeviceText(Device)}";
        List<string> extras = [];
        if (EncodesHdr) extras.Add("10-bit HEVC");
        if (HasVulkanInterop) extras.Add("Vulkan tone mapping");
        return extras.Count == 0 ? name : $"{name} ({string.Join(", ", extras)})";
    }

    public static string Describe(IReadOnlyList<WorkerAccelerator> accelerators) =>
        accelerators.Count == 0 ? "no GPU passed its tests" : string.Join("; ", accelerators.Select(accelerator => accelerator.Describe()));
}

public sealed record WorkerRegistration(
    string Name,
    string Version,
    int ProtocolVersion,
    IReadOnlyList<WorkerGpu> Gpus,
    IReadOnlyList<WorkerAccelerator> Accelerators,
    int MaxGpuTranscodes,
    int MaxCpuTranscodes,
    IReadOnlyList<string> PathMappings,
    bool ListensToBooks = false);

public sealed record WorkerRegistrationResult(bool Accepted, Guid? WorkerId, string? Reason, string? ServerVersion = null)
{
    public static WorkerRegistrationResult Accept(Guid workerId) => new(true, workerId, null);

    public static WorkerRegistrationResult Refuse(string reason) => new(false, null, reason);

    public static WorkerRegistrationResult RefuseVersion(string reason, string serverVersion) => new(false, null, reason, serverVersion);
}

public sealed record WorkerHeartbeat(int RunningJobs);
