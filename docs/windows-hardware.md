# Windows hardware transcoding

**Status: NVIDIA built (step 5, 2026-12-16); Intel and AMD planned (step 10).** Part of [`windows-installer.md`](windows-installer.md); reviewed against the code on 2026-12-15. Goal: a Windows install, server or [transcode worker](windows-worker.md), does what Docker does today (see [`hardware-acceleration.md`](hardware-acceleration.md)): GPU decode, scale, tone map and encode on NVIDIA, Intel and AMD, with the CPU as the fallback.

**One piece of work for both.** GPU discovery, the hardware tests and the ffmpeg arguments moved into `Vora.Transcoding` (shared by the server and `Vora.Worker`) when transcode workers were built. Every Windows branch below lands once and serves both; the worker's `self-test` is the quickest way to prove it on a machine.

## Rules

- `HardwareArguments` stays the **only** place flags are built, and the resolved accelerator picks them (`CLAUDE.md`: never hard-code `-hwaccel cuda`). The Linux branches are not edited.
- **The OS is passed in, not read in the argument code.** The argument builders take the host the way they already take `TranscodeHost` (`TranscodeArgumentScenarios`), so the Windows argument lists are pinned by tests that run on Linux CI beside `TranscodeArgumentTests`, `HdrKeepingArgumentTests` and `RockchipArgumentTests` (all in `tests/Vora.Infrastructure.Tests/Transcoding/`). Only discovery and the host detector ask `OperatingSystem.IsWindows()`.
- The failure path stays: a GPU transcode that exits with an error restarts on the CPU (`RetryOnCpuAsync`), or on a worker moves off it (`MoveOffWorkerAsync`).
- Filter and flag names below come from ffmpeg's documented Windows options and are **not yet proven** on the bundled build. The spike confirms each one.

## Done in step 5 (NVIDIA)

- `GpuDeviceDiscovery.Discover` branches on the OS: on Windows, `nvidia-smi.exe` from `System32` (else `PATH`), failing that one GPU `0` when `nvcuda.dll` is in `System32` (`FindNvidiaGpusOnWindows`). No render nodes or Rockchip are looked for.
- `HostEnvironmentDetector.DetectJellyfinFfmpeg` on Windows runs `ToolPaths.Ffmpeg -version` and looks for `-Jellyfin` in the version (`IsJellyfinBuild`), so GPU tone mapping and the pause/resume throttle stay on.
- `HardwareHost` (Linux, Windows) and `HardwareHosts.SupportedTypes`: Windows offers **Auto, NVIDIA, Off**. `GET /api/settings/hardware` returns `types`, the picker shows only those (a saved type outside them stays listed as not available), and `HardwareResolver` resolves a saved type the host can't drive as Auto (`Drivable`). Test hardware says so, and the Windows messages point at the NVIDIA driver instead of the container.
- **Proved natively on Andy's RTX 5080** with jellyfin-ffmpeg 7.1.4-3 (`portable_win64-clang-gpl`, the 7.x line the Docker image uses) in the worker's `tools\`: `Vora.Worker.exe self-test` found the GPU through `nvidia-smi`, saw jellyfin-ffmpeg, passed the H.264 and 10-bit HEVC probes (0.3 s, 0.2 s) and an NVENC test transcode at 25.6x. Vora's CUDA HDR chain (`scale_cuda=…:format=p010le,tonemap_cuda=tonemap=hable:format=nv12:peak=1000`, `h264_nvenc`) turned a 4K HDR10 (PQ, BT.2020) clip into 1080p BT.709 at 2.15x. Writing `p` and `u` to ffmpeg's piped stdin paused (no frames in 3 s) and resumed the encode, so `TranscodeThrottle` works on Windows.

**Moved to step 10, with the pipelines that use them:** `Amf = 6` and the adapter kind on `GpuDevice` (`Dxgi`), and DXGI discovery. Adding them now would offer a type, and list adapters, that nothing can drive yet. Windows NVIDIA ids are CUDA indexes, so `IsCudaIndex` is still right until DXGI adapters appear.

## What carries over

NVIDIA is platform-neutral already: `-hwaccel cuda`, `scale_cuda`, `tonemap_cuda` (jellyfin-ffmpeg), `h264_nvenc` / `hevc_nvenc`, `-gpu N`. The jellyfin-ffmpeg Windows build lists D3D11VA, AMF, oneVPL and NVENC in its configure flags; confirm against the exact build we bundle (`ffmpeg -hide_banner -hwaccels` and `-encoders` in the dependency workflow, so a bump that drops one fails CI).

Linux-only pieces that need a Windows branch (all under `src/Vora.Transcoding/` unless noted):

| Where | Today | Windows |
|---|---|---|
| `Infrastructure/Settings/GpuDeviceDiscovery.Discover` | `nvidia-smi`, `/dev/nvidia*`, `libcuda.so.1`, `/dev/dri/renderD*` + `/sys/class/drm` vendor files, `/dev/mpp_service` (Rockchip) | NVIDIA: `nvidia-smi` from `System32` or `PATH`, `nvcuda.dll` as the driver check. Intel and AMD: **DXGI** adapter enumeration (`IDXGIFactory1::EnumAdapters1` through P/Invoke: vendor id `0x8086` / `0x1002`, name, LUID). DXGI, not WMI, because ffmpeg's `d3d11va`, `qsv` and `amf` device index **is** the DXGI adapter index; WMI's order is not, and `System.Management` would add a package. Skip the *Microsoft Basic Render Driver*. Rockchip: none. |
| `GpuDevice.IsRenderNode` (`/dev/dri/` prefix) and `HardwareResolver.IsRenderNode` / `IsCudaIndex` | an all-digit id is taken for a CUDA index | add an adapter kind to `GpuDevice` (`Cuda`, `RenderNode`, `Rockchip`, `Dxgi`) and decide by kind, not by the id's shape. `IsCudaIndex` is the one that would send Windows adapter `"1"` to `-hwaccel cuda`. The web's `deviceLabel` (`hardwareAccelerationText.ts`, `startsWith('/dev/')`) shows the adapter name instead. |
| `Infrastructure/Transcoding/HostEnvironmentDetector.DetectJellyfinFfmpeg` | `/usr/lib/jellyfin-ffmpeg/ffmpeg` exists | the bundled `tools\ffmpeg.exe` exists and `-version` says jellyfin. Missing it turns off GPU tone mapping **and** the stdin pause/resume throttle (`FFmpegTranscodeService`: `pausable = host.HasJellyfinFfmpeg`), so a Windows server would transcode flat out. |
| `HostEnvironmentDetector.DetectNvidiaVulkanIcd`, `IsWsl2` | `libGLX_nvidia.so.0`, `/proc/version` | false on Windows; see HDR |
| `src/Vora.Infrastructure/Settings/HardwareCapabilityService` messages | "Check that /dev/dri is passed into the container", the Rockchip `/dev/mpp_service, /dev/rga, /dev/dri and /dev/dma_heap` hint, "No GPU is visible inside the container", "No {vendor} GPU is visible inside the container" | wording per OS: "No Intel GPU was found. Many PCs turn the Intel graphics off when a graphics card is fitted; check the firmware settings." and so on |
| `Infrastructure/Settings/HardwareProbe`, `Infrastructure/Transcoding/HardwareArguments` (`InitDevices`, `Decode`, `DownloadScaled`, `VulkanTonemap`) | Intel and AMD are a VAAPI device (`-init_hw_device vaapi=va:/dev/dri/...`, `scale_vaapi`); Rockchip has `rkmpp` branches | new Windows pipelines below |
| `PlaybackArguments.RateArguments` | NVENC, QSV, VAAPI (Rockchip shares it) | an AMF case |
| ffmpeg by bare name (`LocalTranscodeExecutor`, `HardwareProbe`, `SegmentProbe`, `SourceDuration`, the worker's `FfmpegCommand`) | `"ffmpeg"` / `"ffprobe"` from `PATH` | one `ToolPaths` helper, bare names on Linux, `tools\*.exe` on Windows (see [`windows-installer.md`](windows-installer.md)) |
| `LocalTranscodeRun.Stop` | `Process.Kill(entireProcessTree: true)` | unchanged, plus the job object below for when the service itself dies |

## Intel (Quick Sync)

Linux decodes and scales through VAAPI and maps to QSV only for the encoder. VAAPI does not exist on Windows, so this is a **new pipeline**, not a port.
- Device: `-init_hw_device d3d11va=dx:<DXGI index> -init_hw_device qsv=qs@dx`, so the adapter is the one discovery found.
- Decode `-hwaccel qsv` keeping frames on the GPU; scale with `vpp_qsv` (or `scale_qsv`); encode `h264_qsv` / `hevc_qsv` with the same `-forced_idr 1`, `-b:v` / `-maxrate` / `-rc_init_occupancy` rules as Linux (`RateArguments`'s QSV case already exists).
- Tone mapping: `vpp_qsv` tone mapping or OpenCL; confirm on hardware, else CPU.
- Probe: the usual 2-second `testsrc2` clip, `format=nv12,hwupload` into `h264_qsv`; a second probe for 10-bit HEVC (`HardwareProbe.Hdr10Bit` → `EncodesHdr`).
- Gotcha: many desktops disable the Intel iGPU in firmware when a discrete GPU is fitted, so QSV is simply absent. The Test hardware message says so.

## AMD (AMF)

- Encoders `h264_amf` / `hevc_amf` with their own rate-control flags (`-rc`, `-quality`, `-usage`); a new `RateArguments` case.
- Decode `-hwaccel d3d11va -hwaccel_device <DXGI index>`. Scale on the GPU only if the bundled ffmpeg has a D3D11 or AMF scaler (`scale_d3d11` is newer than most builds; check); otherwise download, scale on the CPU and upload. Decode and encode still run on the GPU, which is where the cost is.
- Probe: `testsrc2` into `h264_amf`, then 10-bit `hevc_amf` (`-profile:v main10` from `p010`).

## NVIDIA

Mostly as is. Verify on Windows: `-hwaccel cuda -hwaccel_output_format cuda`, `scale_cuda`, `tonemap_cuda`, `-gpu N`, `-forced-idr 1`, 10-bit HEVC. Fix `DetectJellyfinFfmpeg` (above). GeForce session limits are the same as on Linux (`MaxGpuTranscodes`). On a PC with two NVIDIA cards, check that `nvidia-smi`'s index and CUDA's agree (CUDA orders fastest first unless `CUDA_DEVICE_ORDER=PCI_BUS_ID`); Linux has the same question.

## HDR

| | Target | Fallback |
|---|---|---|
| NVIDIA | `tonemap_cuda` on the GPU | CPU `zscale` chain (exists) |
| Intel | GPU tone mapping if `vpp_qsv` or OpenCL works | CPU tone map, GPU decode and encode |
| AMD | none planned: mapping D3D11 frames into Vulkan for `libplacebo` is not something ffmpeg does on Windows today | CPU tone map, GPU decode and encode |

The CPU fallback already exists (it is what WSL2 uses) and `HdrTonemapQuality` / `HdrTranscodeDownscale` Auto follow it. **Keep HDR** needs a 10-bit HEVC encoder per vendor, probed by `Hdr10Bit`. The first beta may ship Intel and AMD tone mapping on the CPU.

## Settings and clients

- Add `Amf = 6` to `HardwareAccelerationType`. **Not 5: `Rockchip = 5` took it.** The column is an integer, so existing values never move; at the HTTP boundary it is a string (`JsonStringEnumConverter`). Windows Intel reuses `QuickSync`: the type says which encoder, the OS decides the plumbing.
- **Offer only what the host can drive.** Today `HardwareAccelerationPicker` shows a fixed list (`HARDWARE_ACCELERATION_TYPES`) on every host, and a type with no device only fails at Test. Add the types this host supports to `GET /api/settings/hardware` (Linux: today's list, so nothing changes in Docker; Windows: Auto, NVIDIA, Quick Sync, AMF, Off) and show those. `Vaapi` and `Rockchip` are never offered on Windows, `Amf` never on Linux. A stored value the host cannot drive (a restored Linux backup) resolves as Auto, as `SystemSettingsManager` already does for unknown values.
- The web's type is a closed string union (`systemSettingsAdminService.ts`) used as `Record` keys in `hardwareAccelerationText.ts`, the picker, `CoreSettingsTab` and the Setup Guide's `BasicsSteps`; add `Amf` to each. No committed OpenAPI spec or native client model uses the type; run the sync in [`clients/openapi-codegen.md`](clients/openapi-codegen.md) anyway.
- **The worker hub.** `WorkerAccelerator.Type` crosses the worker hub with a strict string-enum converter, so a registration carrying `Amf` cannot be read by a server that lacks it. Versions must match anyway; [`windows-worker.md`](windows-worker.md) moves the version check to the connection so that refusal still arrives.
- Update [`hardware-acceleration.md`](hardware-acceleration.md) and the `CLAUDE.md` line "Quick Sync and VAAPI can only be proven on real Intel/AMD hardware".

## Running as a service

A service has no desktop session. NVENC from a service is common; **QSV, AMF and D3D11 from session 0 must be proven on each vendor**, under the built-in service account and under a named user. Remote Desktop sessions can hide the real GPU; do not test through RDP.

## Process hygiene

An orphaned `ffmpeg.exe` keeps a GPU encode session (and an NVENC slot) and holds its files. `LocalTranscodeRun.Stop` already kills the process tree when Vora stops it; what it cannot cover is the service process dying. So every ffmpeg child, on the server and on a worker, goes into one Windows job object with `KILL_ON_JOB_CLOSE`, and at startup Vora ends any `ffmpeg.exe` that runs from its own `tools\` folder. Linux needs neither, because the container's process tree dies with it.

## Testing

Argument pins run on Linux CI. The rest needs hardware, as in *Testing on real hardware* in [`hardware-acceleration.md`](hardware-acceleration.md): **Test hardware** (or the worker's `self-test`), an HDR file, and the `Hardware test:` and `FFmpeg transcode launched` log lines.

| Vendor | Machine | Status |
|---|---|---|
| NVIDIA | Andy's PC, RTX 5080 (already runs the worker image through WSL2) | |
| Intel | iGPU, 7th generation or newer for HEVC 10-bit | needed |
| AMD | a recent Radeon and an AMD iGPU | needed |

Exit criteria for dropping the beta label: each vendor passes Test hardware as a service, plays an SDR and an HDR file with direct play, transcode and burned-in subtitles, and recovers from a killed ffmpeg.
