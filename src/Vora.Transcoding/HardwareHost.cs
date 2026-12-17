using Vora.Domain.Enums;

namespace Vora.Transcoding;

public enum HardwareHost
{
    Linux,
    Windows
}

public static class HardwareHosts
{
    private static readonly IReadOnlyList<HardwareAccelerationType> LinuxTypes =
    [
        HardwareAccelerationType.Auto,
        HardwareAccelerationType.Nvidia,
        HardwareAccelerationType.QuickSync,
        HardwareAccelerationType.Vaapi,
        HardwareAccelerationType.Rockchip,
        HardwareAccelerationType.Off,
    ];

    private static readonly IReadOnlyList<HardwareAccelerationType> WindowsTypes =
    [
        HardwareAccelerationType.Auto,
        HardwareAccelerationType.Nvidia,
        HardwareAccelerationType.QuickSync,
        HardwareAccelerationType.Amf,
        HardwareAccelerationType.Off,
    ];

    public static HardwareHost Current => OperatingSystem.IsWindows() ? HardwareHost.Windows : HardwareHost.Linux;

    public static IReadOnlyList<HardwareAccelerationType> SupportedTypes(this HardwareHost host) =>
        host == HardwareHost.Windows ? WindowsTypes : LinuxTypes;

    public static bool Supports(this HardwareHost host, HardwareAccelerationType type) => host.SupportedTypes().Contains(type);

    public static HardwareAccelerationType Drivable(this HardwareHost host, HardwareAccelerationType type) =>
        host.Supports(type) ? type : HardwareAccelerationType.Auto;
}
