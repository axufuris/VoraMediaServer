# Windows hardware transcoding (planned)

**Status: planned, not built.** Part of [`windows-installer.md`](windows-installer.md). Goal: a Windows install does what Docker does today (see [`hardware-acceleration.md`](hardware-acceleration.md)): GPU decode, scale, tone map and encode on NVIDIA, Intel and AMD, with the CPU as the fallback.

## Rules

- `HardwareArguments` stays the **only** place flags are built, and the resolved accelerator picks them (`CLAUDE.md`: never hard-code `-hwaccel cuda`). Windows adds branches chosen by `OperatingSystem.IsWindows()`; the Linux branches are not edited.
- `TranscodeArgumentTests` and `HdrKeepingArgumentTests` already pin the Linux argument lists. Add the Windows lists as new cases, so Linux CI can run them.
- The failure path stays: a GPU transcode that exits with an error restarts on the CPU (`RetryOnCpuAsync`).
- Filter and flag names below come from ffmpeg's documented Windows options and are **not yet proven** on the bundled build. The spike confirms each one.

## What carries over

NVIDIA is platform-neutral already: `-hwaccel cuda`, `scale_cuda`, `tonemap_cuda` (jellyfin-ffmpeg), `h264_nvenc` / `hevc_nvenc`, `-gpu N`. The Jellyfin Windows ffmpeg build lists D3D11VA, AMF, oneVPL and NVENC in its configure flags ([Jellyfin forum](https://forum.jellyfin.org/t-windows-11-with-amd-amf)); confirm against the exact build we bundle.

Linux-only pieces to give a Windows branch:

| Where | Today | Windows |
|---|---|---|
| `GpuDeviceDiscovery.Discover` | `nvidia-smi`, `/dev/nvidia*`, `libcuda.so.1`, `/dev/dri/renderD*`, `/sys/class/drm` | `nvidia-smi` by name, then `System32\nvidia-smi.exe` and `C:\Program Files\NVIDIA Corporation\NVSMI`; `nvcuda.dll` as the driver check; Intel and AMD adapters from WMI `Win32_VideoController` (`PNPDeviceID` `VEN_8086` / `VEN_1002`, name, index) |
| `GpuDevice.IsRenderNode` | id starts with `/dev/` | stays Linux-only; add an adapter kind so Windows ids (`"0"`, `"1"`) are not mistaken for CUDA indexes |
| `HostEnvironmentDetector.DetectJellyfinFfmpeg` | `/usr/lib/jellyfin-ffmpeg/ffmpeg` | the bundled `tools\ffmpeg.exe`. Missing it silently turns GPU tone mapping off even on NVIDIA. |
| `HostEnvironmentDetector.DetectNvidiaVulkanIcd`, `IsWsl2` | `/usr/lib/...`, `/proc/version` | Vulkan ships with the Windows driver; see HDR |
| `HardwareCapabilityService` messages | "Check that /dev/dri is passed into the container", "No GPU is visible inside the container" | wording per OS |
| `HardwareProbe`, `HardwareArguments.InitDevices` / `Decode` / `DownloadScaled` / `VulkanTonemap` | all Intel and AMD plumbing is a VAAPI device (`-init_hw_device vaapi=va:/dev/dri/...`, `scale_vaapi`) | new Windows pipelines below |

## Intel (Quick Sync)

Linux decodes and scales through VAAPI and maps to QSV only for the encoder. VAAPI does not exist on Windows, so this is a **new pipeline**, not a port.
- Device: `-init_hw_device qsv=qs` (oneVPL), or `d3d11va` with `qsv=qs@d3d`; adapter index when there is more than one.
- Decode `-hwaccel qsv` (or `d3d11va`) keeping frames on the GPU; scale with `vpp_qsv` / `scale_qsv`; encode `h264_qsv` / `hevc_qsv` with the same `-forced_idr 1`, `-b:v` / `-maxrate` / `-rc_init_occupancy` rules as Linux (`RateArguments`).
- Tone mapping: `vpp_qsv` tone mapping or OpenCL; confirm on hardware, else CPU.
- Probe: the usual 2-second `testsrc2` clip, `format=nv12,hwupload` into `h264_qsv`; a second probe for 10-bit HEVC (`EncodesHdr`).
- Gotcha: many desktops disable the Intel iGPU in firmware when a discrete GPU is fitted, so QSV is simply absent. The Test hardware message should say so.

## AMD (AMF)

- Encoders `h264_amf` / `hevc_amf` with their own rate-control flags (`-rc`, `-quality`, `-usage`); a new `RateArguments` case.
- Decode `-hwaccel d3d11va`. Scale on the GPU only if the bundled ffmpeg has a D3D11 or AMF scaler; otherwise download, scale on the CPU and upload. Decode and encode still run on the GPU, which is where the cost is.
- Probe: `testsrc2` into `h264_amf`, then 10-bit `hevc_amf`.

## NVIDIA

Mostly as is. Verify on Windows: `-hwaccel cuda -hwaccel_output_format cuda`, `scale_cuda`, `tonemap_cuda`, `-gpu N`, `-forced-idr 1`, 10-bit HEVC. Fix `DetectJellyfinFfmpeg` (above). GeForce session limits are the same as on Linux (`MaxGpuTranscodes`).

## HDR

| | Target | Fallback |
|---|---|---|
| NVIDIA | `tonemap_cuda` on the GPU | CPU `zscale` chain (exists) |
| Intel | GPU tone mapping if `vpp_qsv` or OpenCL works | CPU tone map, GPU decode and encode |
| AMD | Vulkan `libplacebo` if frames can be mapped from D3D11 to Vulkan on Windows | CPU tone map, GPU decode and encode |

The CPU fallback already exists (it is what WSL2 uses) and `HdrTonemapQuality` / `HdrTranscodeDownscale` Auto follow it. **Keep HDR** needs a 10-bit HEVC encoder per vendor, probed by `Hdr10Bit`. A first beta may ship Intel and AMD tone mapping on the CPU.

## Settings and clients

- Add `Amf = 5` to `HardwareAccelerationType` (stored as an integer; `Vaapi = 3` and `Off = 4` stay). Windows Intel reuses `QuickSync`: the type says which encoder, the OS decides the plumbing. `Vaapi` is not offered on Windows.
- `HardwareTranscodingDevice` is a string, so an adapter index fits; the device list comes from `GET /api/settings/hardware`. Check that `HardwareAccelerationPicker` hides types the host cannot drive.
- A new enum value reaches the OpenAPI spec. These settings are admin-only, but run the sync in [`clients/openapi-codegen.md`](clients/openapi-codegen.md) and check that no client decodes `HardwareAccelerationType` strictly.
- Update [`hardware-acceleration.md`](hardware-acceleration.md) and the `CLAUDE.md` line "Quick Sync and VAAPI can only be proven on real Intel/AMD hardware".

## Running as a service

A service has no desktop session. NVENC from a service is common; **QSV, AMF and D3D11 from session 0 must be proven on each vendor**, under Local System and under a named user. Remote Desktop sessions can hide the real GPU; do not test through RDP.

## Process hygiene

An orphaned `ffmpeg.exe` keeps a GPU encode session (and a NVENC slot) and holds its files. Put every child in a job object with `KILL_ON_JOB_CLOSE`, and at startup end any `ffmpeg.exe` that runs from our `tools\` folder. Linux does not need either, because the container's process tree dies with it.

## Testing

Argument pins run on Linux CI. The rest needs hardware, as in *Testing on real hardware* in [`hardware-acceleration.md`](hardware-acceleration.md): **Test hardware**, an HDR file, and the `Hardware test:` and `FFmpeg transcode launched` log lines.

| Vendor | Machine | Status |
|---|---|---|
| NVIDIA | Andy's PC (assumed: the Dockerfile is written around WSL2 NVIDIA passthrough; confirm the card) | |
| Intel | iGPU, 7th generation or newer for HEVC 10-bit | needed |
| AMD | a recent Radeon and an AMD iGPU | needed |

Exit criteria for dropping the beta label: each vendor passes Test hardware as a service, plays an SDR and an HDR file with direct play, transcode and burned-in subtitles, and recovers from a killed ffmpeg.
