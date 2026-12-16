using System.Globalization;
using Vora.Application.Settings;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Transcoding;

internal static class HardwareArguments
{
    public const string Direct3DDevice = "dx";
    public const string QuickSyncDevice = "qs";

    public static List<string> InitDevices(HardwareAccelerator hardware, bool withVulkan = false)
    {
        if (hardware.Type == HardwareAccelerationType.Rockchip) return ["-init_hw_device", "rkmpp=rk", "-filter_hw_device", "rk"];
        if (hardware.Type == HardwareAccelerationType.Nvidia || string.IsNullOrEmpty(hardware.Device)) return [];
        if (DxgiAdapter.IndexOf(hardware.Device) is { } adapter) return Direct3DDevices(hardware.Type, adapter);

        var args = new List<string> { "-init_hw_device", $"vaapi=va:{hardware.Device}" };
        if (hardware.Type == HardwareAccelerationType.QuickSync) args.AddRange(["-init_hw_device", "qsv=qs@va"]);
        if (withVulkan) args.AddRange(["-init_hw_device", "vulkan=vk@va"]);
        args.AddRange(["-filter_hw_device", "va"]);
        return args;
    }

    private static List<string> Direct3DDevices(HardwareAccelerationType type, int adapter)
    {
        var args = new List<string> { "-init_hw_device", $"d3d11va={Direct3DDevice}:{adapter.ToString(CultureInfo.InvariantCulture)}" };
        if (type == HardwareAccelerationType.QuickSync)
        {
            args.AddRange(["-init_hw_device", $"qsv={QuickSyncDevice}@{Direct3DDevice}", "-filter_hw_device", QuickSyncDevice]);
        }
        else
        {
            args.AddRange(["-filter_hw_device", Direct3DDevice]);
        }
        return args;
    }

    public static List<string> Decode(HardwareAccelerator hardware, bool keepFramesOnGpu)
    {
        if (hardware.Type == HardwareAccelerationType.Nvidia)
        {
            var cuda = new List<string> { "-hwaccel", "cuda" };
            if (keepFramesOnGpu) cuda.AddRange(["-hwaccel_output_format", "cuda"]);
            if (hardware.Device is { } device) cuda.AddRange(["-hwaccel_device", device]);
            return cuda;
        }

        if (hardware.Type == HardwareAccelerationType.Rockchip)
        {
            var rkmpp = new List<string> { "-hwaccel", "rkmpp" };
            if (keepFramesOnGpu) rkmpp.AddRange(["-hwaccel_output_format", "drm_prime"]);
            return rkmpp;
        }

        if (hardware.OnDirect3D)
        {
            return keepFramesOnGpu && KeepsFramesOnGpu(hardware)
                ? ["-hwaccel", "qsv", "-hwaccel_output_format", "qsv", "-hwaccel_device", QuickSyncDevice]
                : ["-hwaccel", "d3d11va", "-hwaccel_device", Direct3DDevice];
        }

        var vaapi = new List<string> { "-hwaccel", "vaapi" };
        if (keepFramesOnGpu) vaapi.AddRange(["-hwaccel_output_format", "vaapi"]);
        return vaapi;
    }

    public static bool KeepsFramesOnGpu(HardwareAccelerator hardware) => hardware.Type != HardwareAccelerationType.Amf;

    public static List<string> InitAndDecode(HardwareAccelerator hardware, bool keepFramesOnGpu) =>
        [.. InitDevices(hardware), .. Decode(hardware, keepFramesOnGpu)];

    public static string DownloadScaled(HardwareAccelerator hardware, int height) => hardware.Type switch
    {
        HardwareAccelerationType.Nvidia => $"scale_cuda=-2:{height}:format=nv12,hwdownload,format=nv12",
        HardwareAccelerationType.Rockchip => $"scale_rkrga=w=-2:h={height}:format=nv12,hwdownload,format=nv12",
        HardwareAccelerationType.Amf => $"scale=-2:{height},format=nv12",
        HardwareAccelerationType.QuickSync when hardware.OnDirect3D => $"vpp_qsv=w=-1:h={height}:format=nv12,hwdownload,format=nv12",
        _ => $"scale_vaapi=w=-2:h={height}:format=nv12,hwdownload,format=nv12"
    };

    public static string VulkanTonemap(string algorithm, string? size = null)
    {
        var sized = string.IsNullOrEmpty(size) ? string.Empty : $"{size}:";
        return "hwmap=derive_device=vulkan,format=vulkan," +
            $"libplacebo={sized}format=nv12:tonemapping={algorithm}:colorspace=bt709:color_primaries=bt709:color_trc=bt709:range=tv," +
            "hwmap=derive_device=vaapi,format=vaapi,scale_vaapi=format=nv12";
    }

    public static string Label(HardwareAccelerationType type) => type switch
    {
        HardwareAccelerationType.Nvidia => "NVIDIA (NVENC)",
        HardwareAccelerationType.QuickSync => "Intel Quick Sync",
        HardwareAccelerationType.Vaapi => "VAAPI",
        HardwareAccelerationType.Rockchip => "Rockchip (RKMPP)",
        HardwareAccelerationType.Amf => "AMD AMF",
        HardwareAccelerationType.Off => "Off",
        _ => "Auto"
    };
}
