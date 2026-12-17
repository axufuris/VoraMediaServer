using Vora.Domain.Enums;

namespace Vora.Application.Settings;

public sealed record HardwareAccelerator(HardwareAccelerationType Type, string? Device, GpuVendor Vendor, bool HasVulkanInterop = false, bool EncodesHdr = false)
{
    public bool TonemapsOnGpu => Type == HardwareAccelerationType.Nvidia || Vendor == GpuVendor.Intel || HasVulkanInterop;

    public bool OnDirect3D => DxgiAdapter.Is(Device);

    public bool QuickSyncOnWindows => Type == HardwareAccelerationType.QuickSync && OnDirect3D;
}
