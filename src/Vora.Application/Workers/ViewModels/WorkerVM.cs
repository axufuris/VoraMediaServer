using Vora.Application.Settings;
using Vora.Domain.Enums;

namespace Vora.Application.Workers.ViewModels;

public class WorkerVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public List<WorkerGpuVM> Gpus { get; set; } = new();
    public List<WorkerAcceleratorVM> Accelerators { get; set; } = new();
    public int MaxGpuTranscodes { get; set; }
    public int MaxCpuTranscodes { get; set; }
    public bool ListensToBooks { get; set; }
    public int RunningJobs { get; set; }
    public List<string> PathMappings { get; set; } = new();
    public DateTime ConnectedAt { get; set; }
    public DateTime LastHeartbeatAt { get; set; }
}

public class WorkerGpuVM
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public GpuVendor Vendor { get; set; }
}

public class WorkerAcceleratorVM
{
    public HardwareAccelerationType Type { get; set; }
    public string? Device { get; set; }
    public GpuVendor Vendor { get; set; }
    public bool EncodesHdr { get; set; }
    public bool HasVulkanInterop { get; set; }
}
